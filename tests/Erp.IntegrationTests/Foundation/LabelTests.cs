using System.Globalization;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Resources;
using Npgsql;

namespace Erp.IntegrationTests.Foundation;

/// <summary>Every reference code in the database has a label in English and in Turkish (Erp.Shared/Resources/Labels).</summary>
public sealed class LabelTests(ErpApi api) : IClassFixture<ErpApi>
{
    public static TheoryData<string, string> CodeLists() => new()
    {
        { "unit", "SELECT unit_code FROM core.unit_of_measure" },
        { "category", "SELECT category_code FROM core.item_category" },
        { "movement_type", "SELECT movement_type FROM inventory.movement_type" },
        { "location_type", "SELECT unnest(ARRAY['STORE', 'WAREHOUSE'])" }, // the check constraint's values
        { "customer_type", "SELECT unnest(ARRAY['INDIVIDUAL', 'CORPORATE'])" },
        { "engineering_status", "SELECT unnest(ARRAY['DRAFT', 'APPROVED', 'OBSOLETE'])" }, // BOMs and routings
        { "plan_status", "SELECT unnest(ARRAY['DRAFT', 'APPROVED', 'CLOSED'])" },
        { "production_order_status", "SELECT unnest(ARRAY['PLANNED', 'RELEASED', 'IN_PROGRESS', 'COMPLETED', 'CANCELLED'])" },
        { "operation_status", "SELECT unnest(ARRAY['WAITING', 'IN_PROGRESS', 'COMPLETED'])" }, // production order operations
        { "item_unit_status", "SELECT unnest(ARRAY['IN_STOCK', 'SHIPPED', 'SCRAPPED'])" }, // serialized units
    };

    [Theory]
    [MemberData(nameof(CodeLists))]
    public async Task Every_code_has_an_English_and_a_Turkish_label(string kind, string sql)
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        var codes = new List<string>();
        await using (var rows = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken))
        {
            while (await rows.ReadAsync(TestContext.Current.CancellationToken))
            {
                codes.Add(rows.GetString(0));
            }
        }

        Assert.NotEmpty(codes);
        var culture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en-US", "tr-TR" })
            {
                CultureInfo.CurrentUICulture = new CultureInfo(language);
                Assert.All(codes, code => Assert.NotEqual(code, Labels.Get(kind, code)));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
        }
        CultureInfo.CurrentUICulture = new CultureInfo("tr-TR");
        Assert.Equal("Sayım fazlası", Labels.MovementType("ADJUSTMENT_IN"));
        CultureInfo.CurrentUICulture = culture;
    }
}
