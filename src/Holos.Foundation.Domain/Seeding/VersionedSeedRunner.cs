namespace Holos.Foundation.Domain.Seeding;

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
    private readonly Data.Seeding.VersionedSeedRunner<TScope, TSession> _runner;

    public VersionedSeedRunner(IVersionedSeedStore<TScope, TSession> store,
        IEnumerable<VersionedSeed<TSession>> steps)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(steps);
        _runner = new(new Adapter(store), steps.Select(step => step is null
            ? throw new ArgumentException("A seed cannot be null.", nameof(steps))
            : new Data.Seeding.VersionedSeed<TSession>(step.Id, step.Apply)));
    }

    public Task RunAsync(TScope scope, CancellationToken cancellationToken = default)
        => _runner.RunAsync(scope, cancellationToken);

    private sealed class Adapter(IVersionedSeedStore<TScope, TSession> store)
        : Data.Seeding.IVersionedSeedStore<TScope, TSession>
    {
        public Task ExecuteAtomicallyAsync(TScope scope, string seedId,
            Func<TSession, CancellationToken, Task> apply, CancellationToken cancellationToken)
            => store.ExecuteAtomicallyAsync(scope, seedId, apply, cancellationToken);
    }
}
