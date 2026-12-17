using Holos.Foundation.Data.PostgreSql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

public class SchemaBootstrapperTests
{
    private sealed class ProbeDb(string connection) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder builder) => builder.UseNpgsql(connection);
    }

    private sealed class UnsafeDb : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder builder) => builder.UseNpgsql();
    }

    private sealed class FailingDb(string connection) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder builder) => builder.UseNpgsql(connection);
    }

    [DbContext(typeof(FailingDb))]
    [Migration("20261217000002_Failure")]
    public sealed class Failure : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE TABLE probe (id integer PRIMARY KEY)");
            migrationBuilder.Sql("INSERT INTO probe VALUES (1), (1)");
        }
    }

    [DbContext(typeof(ProbeDb))]
    [Migration("20261217000000_Probe")]
    public sealed class Probe : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE TABLE probe (id integer PRIMARY KEY)");
            migrationBuilder.Sql("INSERT INTO probe VALUES (7) -- trailing comment");
        }
    }

    [DbContext(typeof(UnsafeDb))]
    [Migration("20261217000001_NoTransaction")]
    public sealed class NoTransaction : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("SELECT 1", suppressTransaction: true);
    }

    [Fact]
    public void Rejects_non_transactional_migrations_during_preparation()
    {
        using var context = new UnsafeDb();
        Assert.Throws<NotSupportedException>(() => SchemaBootstrapper.Prepare(context));
    }

    [Fact]
    public async Task Failed_script_rolls_back_schema_and_history_without_dropping_database()
    {
        string connection = Environment.GetEnvironmentVariable("HOLOS_TEST_POSTGRES")
            ?? throw new InvalidOperationException("Set HOLOS_TEST_POSTGRES");
        string name = $"schema_test_{Guid.NewGuid():N}";
        var target = new NpgsqlConnectionStringBuilder(connection) { Database = name, Pooling = false };
        await using var control = new NpgsqlConnection(connection);
        await control.OpenAsync();
        try
        {
            await using var db = new FailingDb(target.ConnectionString);
            var plan = SchemaBootstrapper.Prepare(db);
            var error = await Assert.ThrowsAsync<PostgresException>(() => plan.CreateAsync(db));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
            await using var fresh = new NpgsqlConnection(target.ConnectionString);
            await fresh.OpenAsync();
            await using var check = new NpgsqlCommand("""
                SELECT to_regclass('probe') IS NULL AND to_regclass('"__EFMigrationsHistory"') IS NULL
                """, fresh);
            Assert.Equal(true, await check.ExecuteScalarAsync());
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS {name}", control);
            await drop.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Creates_once_and_refuses_reuse_of_existing_database()
    {
        string connection = Environment.GetEnvironmentVariable("HOLOS_TEST_POSTGRES")
            ?? throw new InvalidOperationException("Set HOLOS_TEST_POSTGRES");
        string name = $"schema_test_{Guid.NewGuid():N}";
        var target = new NpgsqlConnectionStringBuilder(connection) { Database = name, Pooling = false };
        await using var control = new NpgsqlConnection(connection);
        await control.OpenAsync();
        await using var generator = new ProbeDb(connection);
        var artifact = SchemaBootstrapper.Prepare(generator).Export();
        using var incompatible = new UnsafeDb();
        Assert.Throws<InvalidDataException>(() => SchemaBootstrapper.LoadTrusted(incompatible, artifact));
        var plan = SchemaBootstrapper.LoadTrusted(generator, artifact);
        artifact[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => SchemaBootstrapper.LoadTrusted(generator, artifact));
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.CreateAsync(generator));
        try
        {
            await using var db = new ProbeDb(target.ConnectionString);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => plan.CreateAsync(db, new CancellationToken(true)));
            await plan.CreateAsync(db);
            await Assert.ThrowsAsync<InvalidOperationException>(() => plan.CreateAsync(db));
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Equal(7, await db.Database.SqlQueryRaw<int>("SELECT id AS \"Value\" FROM probe").SingleAsync());
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS {name}", control);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
