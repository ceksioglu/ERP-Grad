using System.Reflection;
using DbUp;
using DbUp.Engine;
using DbUp.Engine.Output;
using Npgsql;

namespace Erp.Migrator;

/// <summary>
/// Builds or updates a database from the SQL files in database/: the schema files, then the migrations,
/// then (only when asked) the sample data. Each file runs once, in its own transaction, and is recorded
/// in public.schema_versions. Used by the migrator program and the integration tests.
/// </summary>
public static class MigrationRunner
{
    public const string SeedScript = "seed/sample-data.sql";
    public const string JournalSchema = "public";
    public const string JournalTable = "schema_versions";

    // Groups run in this order; files within a group run in name order.
    private static readonly string[] Groups = ["schema/", "migrations/"];

    private static readonly Assembly Scripts = typeof(MigrationRunner).Assembly;

    /// <summary>Script names in the order they run, the same names database/install.sql uses.</summary>
    public static IReadOnlyList<string> ScriptNames(bool seed)
    {
        var resources = Scripts.GetManifestResourceNames();
        var names = Groups
            .SelectMany(group => resources.Where(name => name.StartsWith(group, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            .ToList();
        if (seed)
        {
            names.Add(SeedScript);
        }
        return names;
    }

    /// <summary>
    /// Creates the database if it's missing, then runs every script it hasn't run yet.
    /// Throws if the server can't be reached; a failed script is reported in the result.
    /// </summary>
    public static DatabaseUpgradeResult Run(string connectionString, bool seed, IUpgradeLog? log = null)
    {
        log ??= new NoOpUpgradeLog();
        using var _ = LockDatabase(connectionString);
        EnsureDatabase.For.PostgresqlDatabase(connectionString, log);

        var scripts = ScriptNames(seed).Select((name, index) =>
            new SqlScript(name, Read(name), new SqlScriptOptions { RunGroupOrder = index }));

        return DeployChanges.To
            .PostgresqlDatabase(connectionString)
            .WithScripts(scripts)
            .WithTransactionPerScript()
            .WithVariablesDisabled() // the SQL is run as written; $...$ is PL/pgSQL quoting, not a DbUp variable
            .JournalToPostgresqlTable(JournalSchema, JournalTable)
            .LogTo(log)
            .Build()
            .PerformUpgrade();
    }

    /// <summary>
    /// Makes migrators that target the same database wait for each other, for example a test run and the API
    /// starting together. The lock is held in the "postgres" database because the target may not exist yet;
    /// closing the returned connection releases it, even if the program dies.
    /// </summary>
    private static NpgsqlConnection LockDatabase(string connectionString)
    {
        var target = new NpgsqlConnectionStringBuilder(connectionString);
        var maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false };
        var connection = new NpgsqlConnection(maintenance.ConnectionString);
        try
        {
            connection.Open();
            using var command = new NpgsqlCommand("SELECT pg_advisory_lock(hashtext($1))", connection) { CommandTimeout = 600 };
            command.Parameters.Add(new NpgsqlParameter { Value = $"erp-migrator/{target.Database ?? target.Username}" });
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static string Read(string name)
    {
        using var stream = Scripts.GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"Script {name} is not built into the migrator.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
