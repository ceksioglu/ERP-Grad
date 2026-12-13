using Erp.IntegrationTests.Infrastructure;
using Erp.Migrator;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresServer))]

namespace Erp.IntegrationTests.Infrastructure;

/// <summary>
/// One PostgreSQL 18 container for the whole test run. The migrator builds erp_template once, with the
/// sample data; each test class then gets its own copy, so classes can run at the same time.
/// </summary>
public sealed class PostgresServer : IAsyncLifetime
{
    private const string Template = "erp_template";

    // Faster, and safe for a throwaway database: nothing waits for the disk. Every test class shares this server, and
    // as many run at once as the machine has cores; the default 100 connections ran out on 16 cores, when the tests that
    // send many requests at once ran together ("53300: sorry, too many clients already").
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:18")
        .WithCommand("-c", "fsync=off", "-c", "synchronous_commit=off", "-c", "full_page_writes=off", "-c", "max_connections=500")
        .Build();

    // CREATE DATABASE ... TEMPLATE fails while another copy of the template is being made.
    private readonly SemaphoreSlim copying = new(1, 1);

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        var result = MigrationRunner.Run(ConnectionString(Template, pooling: false), seed: true);
        if (!result.Successful)
        {
            throw new InvalidOperationException($"The migrator failed on {result.ErrorScript?.Name}.", result.Error);
        }
    }

    /// <summary>Copies the template into a new database and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var name = $"erp_test_{Guid.NewGuid():N}";
        await copying.WaitAsync();
        try
        {
            await ExecuteAsync($"CREATE DATABASE {name} TEMPLATE {Template} STRATEGY FILE_COPY");
        }
        finally
        {
            copying.Release();
        }
        return ConnectionString(name);
    }

    public Task DropDatabaseAsync(string connectionString) =>
        ExecuteAsync($"DROP DATABASE IF EXISTS {new NpgsqlConnectionStringBuilder(connectionString).Database} WITH (FORCE)");

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString("postgres", pooling: false));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private string ConnectionString(string database, bool pooling = true) =>
        new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = database, Pooling = pooling }.ConnectionString;

    public async ValueTask DisposeAsync()
    {
        await container.DisposeAsync();
        copying.Dispose();
    }
}
