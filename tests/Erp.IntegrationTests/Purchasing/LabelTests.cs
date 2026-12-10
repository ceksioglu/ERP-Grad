using System.Globalization;
using System.Text.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Resources;
using static Erp.IntegrationTests.Purchasing.PurchasingData;

namespace Erp.IntegrationTests.Purchasing;

/// <summary>Purchasing's codes go out with a label in the caller's language (backend-guide.md, section 6).</summary>
public sealed class PurchasingLabelTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly PurchasingData data = new(api);

    // Each list is the check constraint's values in database/schema/06-purchasing.sql.
    public static TheoryData<string, string[]> Codes() => new()
    {
        { "purchase_requisition_status", ["DRAFT", "SUBMITTED", "APPROVED", "REJECTED", "CLOSED", "CANCELLED"] },
        { "requisition_priority", ["LOW", "MEDIUM", "HIGH", "URGENT"] },
        { "purchase_order_status", ["DRAFT", "APPROVED", "SENT", "CLOSED", "CANCELLED"] },
        { "supplier_invoice_status", ["RECEIVED", "APPROVED", "DISPUTED", "CANCELLED"] },
        { "supplier_payment_type", ["PAYMENT", "REFUND"] },
        { "payment_method", ["BANK_TRANSFER", "EFT", "CHECK", "CREDIT_CARD", "CASH"] },
    };

    [Theory]
    [MemberData(nameof(Codes))]
    public void Every_purchasing_code_has_an_English_and_a_Turkish_label(string kind, string[] codes)
    {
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
    }

    [Fact]
    public async Task An_order_status_goes_out_with_its_label()
    {
        var order = await data.ApprovedOrderAsync();

        var english = await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/send", new { }, language: "en-US");
        var turkish = await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/close", new { }, language: "tr-TR");

        Assert.Equal(("SENT", "Sent to supplier"), await StatusAsync(english));
        Assert.Equal(("CLOSED", "Kapatıldı"), await StatusAsync(turkish));
    }

    private static async Task<(string, string)> StatusAsync(HttpResponseMessage response)
    {
        var body = await response.ReadAsync<JsonElement>();
        return (body.GetProperty("status").GetString()!, body.GetProperty("statusLabel").GetString()!);
    }
}
