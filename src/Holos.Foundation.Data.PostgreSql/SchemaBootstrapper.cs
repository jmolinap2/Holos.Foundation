using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using System.Security.Cryptography;
using System.Text;

namespace Holos.Foundation.Data.PostgreSql;

/// <summary>
/// Experimental plan for new, isolated PostgreSQL databases with identical model and configuration.
/// Only for trusted migrations that support a single transaction and require no EF seed callbacks.
/// </summary>
public sealed class SchemaBootstrapper
{
    private readonly string _script;
    private readonly Type _context;
    private readonly Guid _module;
    private readonly string[] _migrations;
    private readonly string _identity;

    private SchemaBootstrapper(string script, Type context, IMigrationsAssembly assembly)
    {
        _script = script;
        _context = context;
        _module = assembly.Assembly.ManifestModule.ModuleVersionId;
        _migrations = assembly.Migrations.Keys.Order(StringComparer.Ordinal).ToArray();
        _identity = Identity(context, assembly);
    }

    public int ScriptLength => _script.Length;

    // Bind the artifact to the exact build of the context, migrations, provider and generator.
    private static string Identity(Type context, IMigrationsAssembly assembly) =>
        string.Join("|", "HF1", context.FullName, context.Module.ModuleVersionId,
            assembly.Assembly.ManifestModule.ModuleVersionId, typeof(DbContext).Module.ModuleVersionId,
            typeof(NpgsqlDbContextOptionsBuilderExtensions).Module.ModuleVersionId,
            typeof(SchemaBootstrapper).Module.ModuleVersionId);

    public byte[] Export()
    {
        byte[] payload = Encoding.UTF8.GetBytes(_identity + "\n" + _script);
        return [.. SHA256.HashData(payload), .. payload];
    }

    /// <summary>Only read artifacts from a trusted build. The checksum detects corruption, not forgery.</summary>
    public static SchemaBootstrapper LoadTrusted(DbContext db, ReadOnlySpan<byte> artifact)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (!db.Database.IsNpgsql()) throw new NotSupportedException("This plan requires PostgreSQL.");
        const int size = SHA256.HashSizeInBytes;
        if (artifact.Length <= size || !SHA256.HashData(artifact[size..]).AsSpan().SequenceEqual(artifact[..size]))
            throw new InvalidDataException("Invalid schema artifact checksum.");
        var payload = artifact[size..];
        var assembly = db.GetService<IMigrationsAssembly>();
        var header = Encoding.UTF8.GetBytes(Identity(db.GetType(), assembly) + "\n");
        if (!payload.StartsWith(header) || payload.Length == header.Length || assembly.Migrations.Count == 0)
            throw new InvalidDataException("Incompatible schema artifact.");
        return new SchemaBootstrapper(Encoding.UTF8.GetString(payload[header.Length..]), db.GetType(), assembly);
    }

    /// <summary>
    /// Genera un único script con el historial y las migraciones ordenadas; rechaza cambios de modelo
    /// pendientes y operaciones que exigen salir de la transacción para que el despliegue pueda ser atómico.
    /// </summary>
    public static SchemaBootstrapper Prepare(DbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (!db.Database.IsNpgsql()) throw new NotSupportedException("This plan requires PostgreSQL.");
        var assembly = db.GetService<IMigrationsAssembly>();
        if (assembly.Migrations.Count == 0) throw new InvalidOperationException("No migrations found.");
        if (assembly.ModelSnapshot != null && db.Database.HasPendingModelChanges())
            throw new InvalidOperationException("The model has pending changes.");
        var history = db.GetService<IHistoryRepository>();
        var generator = db.GetService<IMigrationsSqlGenerator>();
        var initializer = db.GetService<IModelRuntimeInitializer>();
        var sql = new StringBuilder(history.GetCreateScript());
        foreach (var (id, type) in assembly.Migrations.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var migration = assembly.CreateMigration(type, db.Database.ProviderName!);
            var model = initializer.Initialize(migration.TargetModel, designTime: true);
            foreach (var command in generator.Generate(migration.UpOperations, model))
            {
                if (command.TransactionSuppressed)
                    throw new NotSupportedException($"Migration {id} requires execution outside a transaction.");
                // Raw SQL operations can omit the final delimiter or end with a line comment.
                sql.AppendLine().AppendLine(command.CommandText).AppendLine(";");
            }
            sql.AppendLine(history.GetInsertScript(new HistoryRow(id, ProductInfo.GetVersion())));
        }
        return new(sql.ToString(), db.GetType(), assembly);
    }

    /// <summary>Creates a database. A failed deployment can leave an empty database for operator inspection.</summary>
    public async Task CreateAsync(DbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        cancellationToken.ThrowIfCancellationRequested();
        if (db.GetType() != _context || !db.Database.IsNpgsql() ||
            db.GetService<IMigrationsAssembly>().Assembly.ManifestModule.ModuleVersionId != _module)
            throw new InvalidOperationException("Incompatible context or migrations assembly.");
        if (System.Transactions.Transaction.Current != null || db.Database.CurrentTransaction != null ||
            db.Database.GetDbConnection().State != System.Data.ConnectionState.Closed)
            throw new InvalidOperationException("Use a dedicated, closed context outside a transaction.");
        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (await creator.ExistsAsync(cancellationToken)) throw new InvalidOperationException("Database already exists");
        await creator.CreateAsync(cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
            await using var command = new NpgsqlCommand(_script, (NpgsqlConnection)db.Database.GetDbConnection(),
                (NpgsqlTransaction)tx.GetDbTransaction());
            if (db.Database.GetCommandTimeout() is int timeout) command.CommandTimeout = timeout;
            await command.ExecuteNonQueryAsync(cancellationToken);
            var applied = await db.Database.GetAppliedMigrationsAsync(cancellationToken);
            if (!_migrations.SequenceEqual(applied))
                throw new InvalidOperationException("Unexpected migration history.");
            await tx.CommitAsync(cancellationToken);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
