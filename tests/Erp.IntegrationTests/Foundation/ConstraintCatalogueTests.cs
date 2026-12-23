using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Errors;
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
        .. FoundationSchemas, // always: the foundation's constraints were all mapped in F3
        .. CompleteModules.Read().SelectMany(module => ModuleSchemas.GetValueOrDefault(module, [])),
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

    [Theory]
    [InlineData("planned_within_ordered", "planned_within_ordered", 409)]
    [InlineData("shipped_within_ordered", "shipment_over_order", 409)]
    [InlineData("invoiced_within_shipped", "sales_invoice_over_shipped", 409)]
    [InlineData("returned_within_shipped", "sales_return_over_quantity", 409)]
    [InlineData("paid_within_total", "sales_payment_over_balance", 409)]
    [InlineData("credited_within_total", "sales_credit_over_invoice", 409)]
    [InlineData("refunded_within_overpaid", "sales_refund_overpaid", 409)]
    [InlineData("due_after_issue", "sales_invoice_date", 400)]
    [InlineData("cancelled_invoice_is_credited", "sales_invoice_cancel_requires_full_credit", 409)]
    [InlineData("credit_note_reverses_credit_note_id_key", "sales_credit_reversal_unavailable", 409)]
    [InlineData("customer_payment_reverses_payment_id_key", "sales_payment_reversal_unavailable", 409)]
    [InlineData("credit_note_subtotal_amount_check", "sales_adjustment_invalid", 400)]
    [InlineData("credit_note_tax_amount_check", "sales_adjustment_invalid", 400)]
    [InlineData("customer_invoice_line_quantity_check", "sales_invoice_invalid_lines", 400)]
    [InlineData("customer_payment_amount_check", "sales_payment_invalid", 400)]
    [InlineData("sales_order_currency_code_check", "sales_order_currency_invalid", 400)]
    [InlineData("sales_order_order_no_key", "sales_order_no_taken", 409)]
    [InlineData("sales_order_line_quantity_check", "sales_order_line_invalid_range", 400)]
    [InlineData("sales_order_line_tax_rate_check", "sales_order_line_invalid_range", 400)]
    [InlineData("sales_order_line_unit_price_check", "sales_order_line_invalid_range", 400)]
    [InlineData("shipment_document_prepared_quantity_check", "sales_shipment_prepared_quantity_invalid", 400)]
    public void Sales_constraints_find_the_registered_domain_error(string constraint, string code, int status)
    {
        var sqlState = constraint is "customer_payment_reverses_payment_id_key" or "credit_note_reverses_credit_note_id_key" or "sales_order_order_no_key"
            ? PostgresErrorCodes.UniqueViolation
            : PostgresErrorCodes.CheckViolation;
        var violation = new PostgresException("constraint failed", "ERROR", "ERROR", sqlState,
            schemaName: "sales", constraintName: constraint);

        var error = Assert.IsType<ErpError>(Catalogue.Find(violation));
        Assert.Equal(code, error.Code);
        Assert.Equal(status, error.Status);
    }

    [Fact]
    public async Task Sales_catalogue_has_no_deferred_constraint_guards()
    {
        var mapped = Catalogue.Constraints.Where(name => name.StartsWith("sales.")).ToHashSet();
        var internalOnly = Catalogue.Unmapped.Where(name => name.StartsWith("sales.")).ToArray();
        Assert.Empty(mapped.Intersect(internalOnly));
        Assert.Equal(internalOnly.Length, internalOnly.Distinct().Count());

        var deferred = (await ConstraintsAsync("sales"))
            .Where(c => c.Type is 'c' or 'u' or 'x' && !mapped.Contains(c.Name) && !internalOnly.Contains(c.Name))
            .Select(c => c.Name)
            .Order();
        Assert.Empty(deferred);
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
