using System.Text.RegularExpressions;
using Erp.Migrator;
using Erp.Tests;

namespace Erp.UnitTests.Foundation;

/// <summary>
/// The two ways to install the database, psql with database/install.sql and the migrator,
/// run the same SQL files in the same order.
/// </summary>
public sealed partial class MigrationScriptTests
{
    [Fact]
    public void Install_sql_and_the_migrator_run_the_same_files_in_the_same_order()
    {
        Assert.Equal(InstallSqlScripts(), MigrationRunner.ScriptNames(seed: true));
    }

    [Fact]
    public void Every_sql_file_in_schema_and_migrations_is_installed()
    {
        var onDisk = new[] { "schema", "migrations" }
            .SelectMany(folder => Directory.EnumerateFiles(Repository.PathTo("database", folder), "*.sql")
                .Select(file => $"{folder}/{Path.GetFileName(file)}"));

        Assert.Equal(onDisk.Order(StringComparer.Ordinal), MigrationRunner.ScriptNames(seed: false).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Migration_files_are_numbered_once_each()
    {
        var migrations = MigrationRunner.ScriptNames(seed: false).Where(name => name.StartsWith("migrations/", StringComparison.Ordinal)).ToList();

        Assert.All(migrations, name => Assert.Matches(MigrationName(), name));
        var numbers = migrations.Select(name => name["migrations/".Length..][..4]).ToList();
        Assert.Equal(numbers.Distinct(), numbers);
    }

    [Fact]
    public void Sample_data_runs_only_with_seed()
    {
        Assert.DoesNotContain(MigrationRunner.SeedScript, MigrationRunner.ScriptNames(seed: false));
        Assert.Equal(MigrationRunner.SeedScript, MigrationRunner.ScriptNames(seed: true)[^1]);
    }

    private static List<string> InstallSqlScripts() =>
        File.ReadLines(Repository.PathTo("database", "install.sql"))
            .Select(line => IncludeLine().Match(line))
            .Where(match => match.Success)
            .Select(match => match.Groups["file"].Value)
            .ToList();

    [GeneratedRegex(@"^\s*\\ir\s+(?<file>\S+)\s*$")]
    private static partial Regex IncludeLine();

    [GeneratedRegex(@"^migrations/\d{4}-[a-z0-9-]+\.sql$")]
    private static partial Regex MigrationName();
}
