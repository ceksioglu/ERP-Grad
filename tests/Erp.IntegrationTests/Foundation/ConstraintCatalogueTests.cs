using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Errors;
using Erp.Tests;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Foundation;

/// <summary>
/// Every check, unique and exclusion constraint has an error in the catalogue, or is listed as one a request
/// can't break (backend-rules.md rule 6). Foundation schemas are checked now; a module's schemas are checked
/// once the module is listed in tests/complete-modules.txt. Foreign keys without an entry get invalid_reference.
/// </summary>
public sealed class ConstraintCatalogueTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static readonly string[] FoundationSchemas = ["core", "inventory", "api", "auth"];

    private static readonly Dictionary<string, string[]> ModuleSchemas = new()
    {
        ["Manufacturing"] = ["engineering", "planning", "production"],
        ["Sales"] = ["sales"],
        ["Purchasing"] = ["purchasing"],
        ["HR"] = ["hr"],
    };

    private ErrorCatalogue Catalogue => api.Services.GetRequiredService<ErrorCatalogue>();

    private static string[] CheckedSchemas() =>
    [
        .. FoundationSchemas,
        .. File.ReadLines(Repository.PathTo("tests", "complete-modules.txt"))
            .Select(line => line.Split('#')[0].Trim())
            .Where(line => line.Length > 0)
            .SelectMany(module => ModuleSchemas.TryGetValue(module, out var schemas) ? schemas : throw new InvalidOperationException($"Unknown module {module} in complete-modules.txt")),
    ];

    private async Task<List<(string Name, char Type)>> ConstraintsAsync(params string[] schemas)
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT n.nspname || '.' || c.conname, c.contype FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace WHERE n.nspname = ANY($1)",
            connection);
        command.Parameters.Add(new NpgsqlParameter { Value = schemas });
        await using var rows = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var list = new List<(string, char)>();
        while (await rows.ReadAsync(TestContext.Current.CancellationToken))
        {
            list.Add((rows.GetString(0), rows.GetChar(1)));
        }
        return list;
    }

    [Fact]
    public async Task Every_check_unique_and_exclusion_constraint_has_an_error_or_is_listed_as_unbreakable()
    {
        var known = Catalogue.Constraints.Concat(Catalogue.Unmapped).ToHashSet();

        var missing = (await ConstraintsAsync(CheckedSchemas()))
            .Where(constraint => constraint.Type is 'c' or 'u' or 'x' && !known.Contains(constraint.Name))
            .Select(constraint => constraint.Name)
            .Order();

        Assert.Empty(missing);
    }

    [Fact]
    public async Task Every_catalogue_entry_names_a_constraint_that_exists()
    {
        var all = (await ConstraintsAsync([.. FoundationSchemas, .. ModuleSchemas.Values.SelectMany(schemas => schemas)]))
            .Select(constraint => constraint.Name).ToHashSet();
        var raisedByFunctions = new[] { "posted_records_are_final" };

        var unknown = Catalogue.Constraints.Concat(Catalogue.Unmapped)
            .Where(name => !all.Contains(name) && !raisedByFunctions.Contains(name))
            .Order();

        Assert.Empty(unknown);
    }
}
