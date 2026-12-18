namespace Holos.Foundation.Data.Seeding;

/// <summary>Procesa un lote a la vez. El llamador controla la transacción y la persistencia.</summary>
public static class BulkSeedRunner
{
    /// <summary>Lee una fuente asíncrona con un solo lote activo y espera al consumidor antes de continuar.</summary>
    public static async Task<long> RunStreamAsync<T>(IAsyncEnumerable<T> rows, int batchSize,
        Func<IReadOnlyList<T>, CancellationToken, Task> writeBatch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        ArgumentNullException.ThrowIfNull(writeBatch);
        cancellationToken.ThrowIfCancellationRequested();
        long total = 0;
        List<T>? batch = null;
        await using var iterator = rows.GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool hasRow = await iterator.MoveNextAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (hasRow)
            {
                batch ??= new List<T>(Math.Min(batchSize, 1024));
                batch.Add(iterator.Current);
                total++;
                if (batch.Count < batchSize) continue;
            }
            if (batch != null) await writeBatch(batch, cancellationToken).ConfigureAwait(false);
            if (!hasRow) return total;
            batch = null;
        }
    }

    /// <summary>
    /// Consume una secuencia síncrona sin cargarla completa. Para arreglos crea una copia independiente
    /// de cada lote; para otras secuencias mantiene un solo lote y espera su escritura antes de avanzar.
    /// </summary>
    public static async Task<long> RunAsync<T>(IEnumerable<T> rows, int batchSize,
        Func<IReadOnlyList<T>, CancellationToken, Task> writeBatch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        ArgumentNullException.ThrowIfNull(writeBatch);
        long total = 0;
        cancellationToken.ThrowIfCancellationRequested();
        // Cada lote conserva su propia copia aunque el receptor lo guarde después del callback.
        if (rows is T[] array && array.GetType() == typeof(T[]))
        {
            for (int offset = 0; offset < array.Length;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(batchSize, array.Length - offset);
                var batch = new List<T>(count);
                batch.AddRange(array.AsSpan(offset, count));
                await writeBatch(batch, cancellationToken).ConfigureAwait(false);
                offset += count;
            }
            return array.Length;
        }

        using var iterator = rows.GetEnumerator();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!iterator.MoveNext()) return total;
            var batch = new List<T>(Math.Min(batchSize, 1024)) { iterator.Current };
            while (batch.Count < batchSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!iterator.MoveNext()) break;
                batch.Add(iterator.Current);
            }
            cancellationToken.ThrowIfCancellationRequested();
            await writeBatch(batch, cancellationToken).ConfigureAwait(false);
            total += batch.Count;
            if (batch.Count < batchSize) return total;
        }
    }
}
