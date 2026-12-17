using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Holos.Foundation.PostgreSql;

/// <summary>Ejecuta COPY binario sobre la conexión del DbContext.</summary>
public static class PostgresCopy
{
    /// <summary>
    /// Inserta filas con las columnas indicadas. El delegado escribe exactamente una fila por invocación.
    /// El llamador valida autorización, ámbito, auditoría y reglas de dominio.
    /// </summary>
    public static Task<ulong> ImportAsync<T>(
        DbContext context,
        string schema,
        string table,
        IReadOnlyList<string> columns,
        IEnumerable<T> rows,
        Func<NpgsqlBinaryImporter, T, CancellationToken, ValueTask> writeRow,
        CancellationToken cancellationToken = default)
        => Data.PostgreSql.PostgresCopy.ImportAsync(context, schema, table, columns, rows, writeRow, cancellationToken);
}
