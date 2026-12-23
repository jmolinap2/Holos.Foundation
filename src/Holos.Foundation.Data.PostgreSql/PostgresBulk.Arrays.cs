using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using static Holos.Foundation.Data.PostgreSql.PostgresCopy;

namespace Holos.Foundation.Data.PostgreSql;

public static partial class PostgresBulk
{
    /// <summary>Una columna variable por fila o un valor compartido. El tipo es el del elemento.</summary>
    public sealed class Column
    {
        internal string Name { get; }
        internal NpgsqlDbType Type { get; }
        internal object Value { get; }
        internal int? Count { get; }

        private Column(string name, NpgsqlDbType type, object? value, int? count)
        {
            Name = name;
            Type = type;
            Value = value ?? DBNull.Value;
            Count = count;
        }

        public static Column Values<T>(string name, NpgsqlDbType type, T[] items)
        {
            ArgumentNullException.ThrowIfNull(items);
            return new(name, type | NpgsqlDbType.Array, items, items.Length);
        }

        public static Column Constant(string name, NpgsqlDbType type, object? value)
            => new(name, type, value, null);
    }

    /// <summary>Inserta sin sustituir filas. Un esquema nulo usa el search_path de la sesión de EF.</summary>
    public static Task<int> InsertArraysAsync(DbContext context, string? schema, string table,
        IReadOnlyList<Column> columns, CancellationToken cancellationToken = default)
        => WriteArraysAsync(context, schema, table, [], columns, cancellationToken);

    /// <summary>Las primeras columnas son la clave primaria completa. ON CONFLICT arbitra inserciones concurrentes.</summary>
    public static Task<int> UpsertArraysAsync(DbContext context, string schema, string table,
        IReadOnlyList<Column> keys, IReadOnlyList<Column> values, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0) throw new ArgumentException("Provide the complete primary key.", nameof(keys));
        return WriteArraysAsync(context, schema, table, keys, values, cancellationToken);
    }

    private static async Task<int> WriteArraysAsync(DbContext context, string? schema, string table,
        IReadOnlyList<Column> keys, IReadOnlyList<Column> values, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(values);
        ct.ThrowIfCancellationRequested();
        if (context.Database.CurrentTransaction?.GetDbTransaction() is not NpgsqlTransaction transaction
            || transaction.Connection is not { } connection)
            throw new InvalidOperationException("Begin an Npgsql transaction on the DbContext first.");

        var target = schema is null ? QuoteIdentifier(table) : $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";
        var columns = keys.Concat(values).ToArray();
        var names = columns.Select(c => QuoteIdentifier(c.Name)).ToArray();
        if (values.Count == 0 || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
            throw new ArgumentException("Provide value columns with distinct names.");
        // PostgreSQL rellena con NULL los arrays cortos. Rechazarlos evita desalinear las filas.
        var lengths = columns.Where(c => c.Count.HasValue).Select(c => c.Count).Distinct().ToArray();
        if (lengths.Length != 1) throw new ArgumentException("Provide arrays of equal length.");

        await using var command = new NpgsqlCommand("", connection, transaction);
        var conflict = "";
        if (keys.Count > 0)
        {
            await ValidateKeysAsync(command, target, keys.Select(k => k.Name).ToArray(), ct).ConfigureAwait(false);
            var assignments = names.Skip(keys.Count).Select(n => $"{n} = excluded.{n}");
            conflict = $" ON CONFLICT ({string.Join(", ", names.Take(keys.Count))}) DO UPDATE SET {string.Join(", ", assignments)}";
        }
        if (lengths[0] == 0) return 0;

        // Los parámetros escalares se repiten en el servidor, sin construir arrays de constantes.
        var expressions = new string[columns.Length];
        for (int i = 0; i < columns.Length; i++)
        {
            var column = columns[i];
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = column.Type, Value = column.Value });
            expressions[i] = column.Count.HasValue ? $"pg_catalog.unnest(${i + 1})" : $"${i + 1}";
        }
        command.CommandText = $"INSERT INTO {target} ({string.Join(", ", names)}) SELECT {string.Join(", ", expressions)}{conflict}";
        return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task ValidateKeysAsync(NpgsqlCommand command, string target, string[] keys, CancellationToken ct)
    {
        command.CommandText = """
            -- Read the database constraint, not EF metadata: the physical key may include scope columns.
            SELECT ARRAY(
                SELECT a.attname::text
                FROM pg_catalog.pg_constraint c
                JOIN pg_catalog.pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = ANY(c.conkey)
                WHERE c.conrelid = $1::regclass AND c.contype = 'p')
            """;
        command.Parameters.AddWithValue(target);
        var primaryKey = (string[])(await command.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        command.Parameters.Clear();
        if (primaryKey.Length != keys.Length || !new HashSet<string>(primaryKey, StringComparer.Ordinal).SetEquals(keys))
            throw new ArgumentException("Keys must match the complete primary key.", nameof(keys));
    }
}
