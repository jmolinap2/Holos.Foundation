using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using static Holos.Foundation.Data.PostgreSql.PostgresCopy;

namespace Holos.Foundation.Data.PostgreSql;

/// <summary>
/// Escritura directa por clave primaria completa. Requiere una transacción explícita de EF.
/// El llamador autoriza y valida cada fila. No se aplican filtros ni auditoría de EF.
/// </summary>
public static class PostgresBulk
{
    private enum Operation { Update, Upsert, Synchronize, Delete }

    public static Task<int> UpdateAsync<T>(DbContext context, string schema, string table,
        IReadOnlyList<string> keys, IReadOnlyList<string> values, IEnumerable<T> rows,
        Func<NpgsqlBinaryImporter, T, CancellationToken, ValueTask> writeRow, CancellationToken cancellationToken = default)
        => ExecuteAsync(context, schema, table, keys, values, rows, writeRow, Operation.Update, cancellationToken);

    public static Task<int> UpsertAsync<T>(DbContext context, string schema, string table,
        IReadOnlyList<string> keys, IReadOnlyList<string> values, IEnumerable<T> rows,
        Func<NpgsqlBinaryImporter, T, CancellationToken, ValueTask> writeRow, CancellationToken cancellationToken = default)
        => ExecuteAsync(context, schema, table, keys, values, rows, writeRow, Operation.Upsert, cancellationToken);

    /// <summary>Inserta o actualiza únicamente valores distintos. Preserva las claves ausentes.</summary>
    public static Task<int> SynchronizeAsync<T>(DbContext context, string schema, string table,
        IReadOnlyList<string> keys, IReadOnlyList<string> values, IEnumerable<T> rows,
        Func<NpgsqlBinaryImporter, T, CancellationToken, ValueTask> writeRow, CancellationToken cancellationToken = default)
        => ExecuteAsync(context, schema, table, keys, values, rows, writeRow, Operation.Synchronize, cancellationToken);

    /// <summary>Eliminación física únicamente para las claves proporcionadas explícitamente.</summary>
    public static Task<int> DeleteAsync<T>(DbContext context, string schema, string table,
        IReadOnlyList<string> keys, IEnumerable<T> rows,
        Func<NpgsqlBinaryImporter, T, CancellationToken, ValueTask> writeKey, CancellationToken cancellationToken = default)
        => ExecuteAsync(context, schema, table, keys, [], rows, writeKey, Operation.Delete, cancellationToken);

    /// <summary>
    /// Valida que las columnas cubran la clave primaria completa, carga las filas en una tabla temporal
    /// y ejecuta una única operación SQL contra el destino dentro de la transacción activa.
    /// La tabla temporal evita materializar el lote y la validación previa impide consumir filas
    /// cuando la transacción o las claves no son válidas.
    /// </summary>
    private static async Task<int> ExecuteAsync<T>(DbContext context, string schema, string table,
        IReadOnlyList<string> keys, IReadOnlyList<string> values, IEnumerable<T> rows,
        Func<NpgsqlBinaryImporter, T, CancellationToken, ValueTask> writeRow, Operation operation, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(writeRow);
        ct.ThrowIfCancellationRequested();
        int keyCount = keys.Count;
        if (keyCount == 0 || (operation != Operation.Delete && values.Count == 0))
            throw new ArgumentException("Provide the primary key and at least one value column.");
        var columns = keys.Concat(values).ToArray();
        if (columns.Distinct(StringComparer.Ordinal).Count() != columns.Length)
            throw new ArgumentException("Duplicate columns are not allowed.");
        var target = $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";
        var names = columns.Select(QuoteIdentifier).ToArray();
        if (context.Database.CurrentTransaction?.GetDbTransaction() is not NpgsqlTransaction transaction
            || transaction.Connection is not { } connection)
            throw new InvalidOperationException("Begin an Npgsql transaction on the DbContext first.");

        // Resolve the actual primary key, including all scope columns, before consuming any rows.
        await using var command = new NpgsqlCommand("""
            -- Read the database constraint, not EF metadata: the physical key may include scope columns.
            SELECT ARRAY(
                SELECT a.attname::text
                FROM pg_catalog.pg_constraint c
                JOIN pg_catalog.pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = ANY(c.conkey)
                WHERE c.conrelid = $1::regclass AND c.contype = 'p')
            """, connection, transaction);
        command.Parameters.AddWithValue(target);
        var primaryKey = (string[])(await command.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        if (primaryKey.Length != keyCount || !new HashSet<string>(primaryKey, StringComparer.Ordinal).SetEquals(columns.Take(keyCount)))
            throw new ArgumentException("Keys must match the complete primary key.", nameof(keys));

        var stage = $"bulk_{Guid.NewGuid():N}";
        var source = $"pg_temp.{stage}";
        var fields = string.Join(", ", names);
        var keyNames = names.Take(keyCount);
        var keyList = string.Join(", ", keyNames);
        command.Parameters.Clear();
        command.CommandText = $"""
            -- Stage only the requested columns; a temporary primary key rejects duplicate source keys early.
            CREATE TEMP TABLE {stage} ON COMMIT DROP AS SELECT {fields} FROM {target} WITH NO DATA;
            ALTER TABLE {source} ADD PRIMARY KEY ({keyList})
            """;
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await PostgresCopy.ImportAsync(context, "pg_temp", stage, columns, rows, writeRow, ct).ConfigureAwait(false);

        var alias = operation == Operation.Update ? "s" : "excluded";
        var assignments = string.Join(", ", names.Skip(keyCount).Select(n => $"{n} = {alias}.{n}"));
        var match = string.Join(" AND ", keyNames.Select(n => $"t.{n} = s.{n}"));
        // UPDATE and DELETE join against the staged key set; upsert modes use the same keys as ON CONFLICT.
        command.CommandText = operation switch
        {
            Operation.Delete => $"DELETE FROM {target} AS t USING {source} AS s WHERE {match}",
            Operation.Update => $"UPDATE {target} AS t SET {assignments} FROM {source} AS s WHERE {match}",
            _ => $"INSERT INTO {target} AS t ({fields}) SELECT {fields} FROM {source} ON CONFLICT ({keyList}) DO UPDATE SET {assignments}"
        };
        if (operation == Operation.Synchronize)
            // IS DISTINCT FROM treats NULL as a comparable value, avoiding writes when every field is unchanged.
            command.CommandText += " WHERE " + string.Join(" OR ",
                names.Skip(keyCount).Select(n => $"t.{n} IS DISTINCT FROM excluded.{n}"));
        int affected = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        command.CommandText = $"DROP TABLE {source}";
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return affected;
    }
}
