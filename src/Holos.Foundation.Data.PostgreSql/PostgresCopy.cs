using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Holos.Foundation.Data.PostgreSql;

/// <summary>Ejecuta COPY binario sobre la conexión del DbContext.</summary>
public static class PostgresCopy
{
    /// <summary>
    /// Inserta filas con las columnas indicadas. El delegado escribe exactamente una fila por invocación.
    /// El llamador valida autorización, ámbito, auditoría y reglas de dominio.
    /// </summary>
    public static async Task<ulong> ImportAsync<T>(
        DbContext context,
        string schema,
        string table,
        IReadOnlyList<string> columns,
        IEnumerable<T> rows,
        Func<NpgsqlBinaryImporter, T, CancellationToken, ValueTask> writeRow,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(writeRow);
        if (columns.Count == 0) throw new ArgumentException("At least one column is required.", nameof(columns));
        var columnNames = columns.Select(QuoteIdentifier).ToArray();
        if (columnNames.Distinct(StringComparer.Ordinal).Count() != columnNames.Length)
            throw new ArgumentException("Duplicate columns are not allowed.", nameof(columns));
        var command = $"COPY {QuoteIdentifier(schema)}.{QuoteIdentifier(table)} ({string.Join(", ", columnNames)}) FROM STDIN (FORMAT BINARY)";
        if (context.Database.GetDbConnection() is not NpgsqlConnection connection)
            throw new InvalidOperationException("The DbContext must use Npgsql.");

        var openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere) await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var importer = await connection.BeginBinaryImportAsync(command, cancellationToken).ConfigureAwait(false);
            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await importer.StartRowAsync(cancellationToken).ConfigureAwait(false);
                await writeRow(importer, row, cancellationToken).ConfigureAwait(false);
            }
            return await importer.CompleteAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (openedHere) await context.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Escapa un identificador PostgreSQL como una sola unidad y rechaza el carácter NUL.</summary>
    internal static string QuoteIdentifier(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Contains('\0')) throw new ArgumentException("Identifiers cannot contain NUL.", nameof(value));
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
