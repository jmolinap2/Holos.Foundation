namespace Holos.Foundation.Data.Seeding;

/// <summary>A version's action must use frozen inputs and perform no external side effects.</summary>
public sealed record VersionedSeed<TSession>(string Id, Func<TSession, CancellationToken, Task> Apply);

/// <summary>
/// El almacenamiento es quien controla la concurrencia de todo el ámbito y la transacción. Debe
/// volver a leer el historial después de adquirir el bloqueo y confirmar la acción y el historial
/// en conjunto. Si ocurre una falla, ninguno de los dos puede quedar confirmado. Una implementación
/// no debe reintentar efectos secundarios externos ni confirmar la transacción del llamador.
/// </summary>
public interface IVersionedSeedStore<TScope, TSession>
{
    Task ExecuteAtomicallyAsync(TScope scope, string seedId,
        Func<TSession, CancellationToken, Task> apply, CancellationToken cancellationToken);
}

/// <summary>Provider-independent ordered execution; history and concurrency belong to the storage adapter.</summary>
public sealed class VersionedSeedRunner<TScope, TSession>
{
    private readonly IVersionedSeedStore<TScope, TSession> _store;
    private readonly VersionedSeed<TSession>[] _steps;

    /// <summary>
    /// Valida el grafo completo antes de abrir una transacción. Cada dependencia
    /// se confirma antes de sus consumidores y conserva su propia versión.
    /// </summary>
    public static VersionedSeedRunner<TScope, TSession> WithDependencies(
        IVersionedSeedStore<TScope, TSession> store,
        IEnumerable<VersionedSeed<TSession>> steps,
        IEnumerable<(string Step, string Requires)> dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        var validated = new VersionedSeedRunner<TScope, TSession>(store, steps);
        var catalog = validated._steps.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var remaining = catalog.Keys.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        var following = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (step, requires) in dependencies.Distinct())
        {
            if (!catalog.ContainsKey(step) || !catalog.ContainsKey(requires))
                throw new ArgumentException($"Unknown seed in dependency {step} -> {requires}.", nameof(dependencies));
            if (!following.TryGetValue(requires, out var consumers))
                following.Add(requires, consumers = []);
            consumers.Add(step);
            remaining[step]++;
        }
        var ready = new Queue<string>(validated._steps.Where(s => remaining[s.Id] == 0).Select(s => s.Id));
        int index = 0;
        while (ready.TryDequeue(out var id))
        {
            validated._steps[index++] = catalog[id];
            if (!following.TryGetValue(id, out var consumers)) continue;
            foreach (var consumer in consumers)
                if (--remaining[consumer] == 0) ready.Enqueue(consumer);
        }
        if (index != catalog.Count)
            throw new ArgumentException("Seed dependencies contain a cycle.", nameof(dependencies));
        return validated;
    }

    public VersionedSeedRunner(IVersionedSeedStore<TScope, TSession> store,
        IEnumerable<VersionedSeed<TSession>> steps)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(steps);
        _store = store;
        _steps = steps.ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in _steps)
        {
            if (step is null || string.IsNullOrWhiteSpace(step.Id) || step.Apply is null)
                throw new ArgumentException("Each seed requires an identifier and an action.", nameof(steps));
            if (!ids.Add(step.Id))
                throw new ArgumentException($"Duplicate seed identifier: {step.Id}.", nameof(steps));
        }
    }

    public async Task RunAsync(TScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        foreach (var step in _steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _store.ExecuteAtomicallyAsync(scope, step.Id, step.Apply, cancellationToken);
        }
    }
}
