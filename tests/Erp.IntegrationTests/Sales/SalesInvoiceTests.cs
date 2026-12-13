using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Sales.Features.Invoices;
using Erp.Sales.Features.Orders;
using Erp.Shared.Commands;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

public sealed class SalesInvoiceTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Orders = "/api/sales-orders";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly HttpClient client = api.LoginAs(ErpRoles.Sales);

    [Fact, Trait("Rule", "SAL-9"), Trait("Rule", "SAL-10")]
    public async Task Partial_shipments_can_be_billed_in_stages_and_tax_is_rounded_per_line()
    {
        var scenario = await CreateOrderAsync(2, unitPrice: 0.05m, tax: 10m);
        await ShipAsync(scenario, 0, 2m);
        await ShipAsync(scenario, 1, 1m);
        var first = Input([new(scenario.LineIds[0], 1m), new(scenario.LineIds[1], 1m)]);
        // Client-supplied totals are not part of the command and cannot change settlement.
        using var created = await client.PostWithKeyAsync(Path(scenario), new
        {
            first.InvoiceNo, first.IssuedOn, first.DueOn, first.Lines, SubtotalAmount = 500, TaxAmount = 500, TotalAmount = 1000,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var invoice = await created.ReadAsync<InvoiceView>();
        Assert.NotNull(created.Headers.Location);
        Assert.Equal(0.10m, invoice.SubtotalAmount);
        Assert.Equal(0.02m, invoice.TaxAmount);
        Assert.Equal(0.12m, invoice.TotalAmount);
        Assert.Equal("TRY", invoice.CurrencyCode);
        Assert.Equal("ISSUED", invoice.Status);
        Assert.Equal("Issued", invoice.StatusLabel);
        Assert.Equal(2, invoice.Lines.Length);
        Assert.All(invoice.Lines, line => Assert.Equal(0.01m, line.TaxAmount));
        Assert.Equal(0.12m, await api.QueryAsync<decimal>("SELECT total_amount FROM sales.customer_invoice WHERE invoice_id=$1", invoice.InvoiceId));

        using var detail = await client.GetAsync(created.Headers.Location, Ct);
        var read = await detail.ReadAsync<InvoiceView>();
        Assert.Equal(invoice.InvoiceId, read.InvoiceId);
        Assert.Equal(invoice.Lines, read.Lines);
        Assert.Equal("ISSUED", read.Status);
        Assert.Equal("Issued", read.StatusLabel);
        using var turkishRequest = new HttpRequestMessage(HttpMethod.Get, created.Headers.Location);
        turkishRequest.Headers.AcceptLanguage.ParseAdd("tr-TR");
        using var turkishDetail = await client.SendAsync(turkishRequest, Ct);
        var turkishRead = await turkishDetail.ReadAsync<InvoiceView>();
        Assert.Equal("ISSUED", turkishRead.Status);
        Assert.Equal("Düzenlendi", turkishRead.StatusLabel);
        using var second = await client.PostWithKeyAsync(Path(scenario), Input([new(scenario.LineIds[0], 1m)]));
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        using var over = await client.PostWithKeyAsync(Path(scenario), Input([new(scenario.LineIds[0], 1m)]));
        await over.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_over_shipped");
        await AssertTotalsAsync(scenario, 2, 3m);
    }

    [Fact, Trait("Rule", "SAL-10")]
    public async Task A_fractional_line_rounds_the_subtotal_before_computing_tax()
    {
        var scenario = await CreateOrderAsync(1, unitPrice: 0.03m, tax: 25m, fractionalItem: true);
        await ShipAsync(scenario, 0, 0.5m);
        using var response = await client.PostWithKeyAsync(Path(scenario), Input([new(scenario.LineIds[0], 0.5m)]));
        var invoice = await response.ReadAsync<InvoiceView>();
        Assert.Equal(0.02m, invoice.SubtotalAmount);
        Assert.Equal(0.01m, invoice.TaxAmount);
        Assert.Equal(0.03m, invoice.TotalAmount);
        await AssertTotalsAsync(scenario, 1, 0.5m);
    }

    [Fact, Trait("Rule", "SAL-11")]
    public async Task A_shipped_zero_priced_line_can_be_invoiced_for_zero()
    {
        var scenario = await CreateOrderAsync(1, unitPrice: 0m, tax: 20m);
        await ShipAsync(scenario, 0, 1m);

        using var response = await client.PostWithKeyAsync(Path(scenario), Input([new(scenario.LineIds[0], 1m)]));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var invoice = await response.ReadAsync<InvoiceView>();
        Assert.Equal("ISSUED", invoice.Status);
        Assert.Equal(0m, invoice.SubtotalAmount);
        Assert.Equal(0m, invoice.TaxAmount);
        Assert.Equal(0m, invoice.TotalAmount);
        var line = Assert.Single(invoice.Lines);
        Assert.Equal(scenario.LineIds[0], line.OrderLineId);
        Assert.Equal(1m, line.Quantity);
        Assert.Equal(0m, await api.QueryAsync<decimal>(
            "SELECT total_amount FROM sales.customer_invoice WHERE invoice_id=$1", invoice.InvoiceId));
        await AssertTotalsAsync(scenario, 1, 1m);
    }

    [Fact, Trait("Rule", "SAL-9"), Trait("Rule", "SAL-11")]
    public async Task Unshipped_goods_and_issue_dates_before_the_order_or_shipment_are_refused()
    {
        var scenario = await CreateOrderAsync(1, orderedOn: Today.AddDays(-1));
        var input = Input([new(scenario.LineIds[0], 1m)]);
        using var unshipped = await client.PostWithKeyAsync(Path(scenario), input);
        await unshipped.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_over_shipped");
        await ShipAsync(scenario, 0, 1m);
        using var beforeOrder = await client.PostWithKeyAsync(Path(scenario), input with { IssuedOn = Today.AddDays(-2) });
        await beforeOrder.AssertProblemAsync(HttpStatusCode.BadRequest, "sales_invoice_date");
        using var beforeShipment = await client.PostWithKeyAsync(Path(scenario), input with { IssuedOn = Today.AddDays(-1) });
        await beforeShipment.AssertProblemAsync(HttpStatusCode.BadRequest, "sales_invoice_date");
        using var beforeIssue = await client.PostWithKeyAsync(Path(scenario), input with { DueOn = Today.AddDays(-1) });
        await beforeIssue.AssertProblemAsync(HttpStatusCode.BadRequest, "sales_invoice_date");
        await AssertTotalsAsync(scenario, 0, 0m);
    }

    [Fact, Trait("Rule", "SAL-9")]
    public async Task Same_key_and_same_invoice_number_cannot_be_billed_twice()
    {
        var scenario = await CreateOrderAsync(1);
        await ShipAsync(scenario, 0, 3m);
        var input = Input([new(scenario.LineIds[0], 1m)]);
        var key = Guid.NewGuid();
        var responses = await Http.ParallelAsync(4, _ => client.PostWithKeyAsync(Path(scenario), input, key));
        int? id = null;
        var replayed = 0;
        foreach (var response in responses)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                var invoice = await response.ReadAsync<InvoiceView>();
                id ??= invoice.InvoiceId;
                Assert.Equal(id, invoice.InvoiceId);
                if (response.Headers.Contains(IdempotencyKey.ReplayedHeaderName))
                    replayed++;
            }
        }
        Assert.Equal(3, replayed);
        using var later = await client.PostWithKeyAsync(Path(scenario), input, key);
        Assert.Equal(id, (await later.ReadAsync<InvoiceView>()).InvoiceId);
        var otherKey = Guid.NewGuid();
        using var duplicate = await client.PostWithKeyAsync(Path(scenario), input, otherKey);
        await duplicate.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_no_taken");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key=$1", otherKey));
        await AssertTotalsAsync(scenario, 1, 1m);
    }

    [Fact, Trait("Rule", "SAL-9")]
    public async Task Concurrent_distinct_requests_cannot_bill_more_than_the_same_shipment()
    {
        var scenario = await CreateOrderAsync(1);
        await ShipAsync(scenario, 0, 3m);
        var results = await Http.ParallelAsync(20, _ =>
            client.PostWithKeyAsync(Path(scenario), Input([new(scenario.LineIds[0], 1m)])));
        Assert.Equal(3, results.Count(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Equal(17, results.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        foreach (var response in results)
        {
            using (response)
            {
                if (response.StatusCode != HttpStatusCode.Created)
                    await response.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_over_shipped");
            }
        }
        await AssertTotalsAsync(scenario, 3, 3m);
    }

    [Fact, Trait("Rule", "SAL-9")]
    public async Task Invalid_or_unauthorized_invoice_leaves_all_lines_unchanged()
    {
        var scenario = await CreateOrderAsync(2);
        await ShipAsync(scenario, 0, 1m);
        var input = Input([new(scenario.LineIds[0], 1m), new(scenario.LineIds[1], 1m)]);
        using var withoutKey = await client.PostAsJsonAsync(Path(scenario), input, Ct);
        await withoutKey.AssertProblemAsync(HttpStatusCode.BadRequest, "idempotency_key_required");
        using var denied = await api.LoginAs(ErpRoles.Purchasing).PostWithKeyAsync(Path(scenario), input);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var unshipped = await client.PostWithKeyAsync(Path(scenario), input);
        await unshipped.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_over_shipped");
        using var duplicateLine = await client.PostWithKeyAsync(Path(scenario), input with { Lines = [input.Lines[0], input.Lines[0]] });
        await duplicateLine.AssertProblemAsync(HttpStatusCode.BadRequest, "sales_invoice_invalid_lines");
        await AssertTotalsAsync(scenario, 0, 0m);
    }

    private async Task AssertTotalsAsync(Scenario scenario, long invoices, decimal billed)
    {
        Assert.Equal(invoices, await api.QueryAsync<long>("SELECT count(*) FROM sales.customer_invoice WHERE order_id=$1", scenario.OrderId));
        Assert.Equal(billed, await api.QueryAsync<decimal>(
            "SELECT sum(invoiced_quantity) FROM sales.sales_order_line WHERE order_id=$1", scenario.OrderId));
        await api.AssertConsistentAsync();
    }

    private async Task<Scenario> CreateOrderAsync(int lines, decimal unitPrice = 25m, decimal tax = 20m, DateOnly? orderedOn = null,
        bool fractionalItem = false)
    {
        var customer = await api.QueryAsync<int>("SELECT customer_id FROM core.customer WHERE is_active ORDER BY customer_id LIMIT 1");
        using var created = await client.PostAsJsonAsync(Orders, new NewOrder(No("O-", 24), customer, orderedOn ?? Today, "TRY"), Ct);
        var order = await created.ReadAsync<OrderHeader>();
        var item = fractionalItem
            ? await api.QueryAsync<int>("""
                INSERT INTO core.item(item_code,item_name,category_code,unit_code,is_sellable,list_price)
                VALUES ($1,'Invoice fractional test item','RAW_MATERIAL','M3',true,0.03) RETURNING item_id
                """, No("M3-", 20))
            : await api.QueryAsync<int>(
                "SELECT item_id FROM core.item WHERE is_active AND is_sellable AND NOT is_serialized AND unit_code='PIECE' ORDER BY item_id LIMIT 1");
        var ids = new int[lines];
        for (var i = 0; i < lines; i++)
        {
            using var added = await client.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines", new OrderLineInput(item, 5m, unitPrice, tax), Ct);
            ids[i] = (await added.ReadAsync<OrderLineView>()).OrderLineId;
        }
        using var confirmed = await client.PostWithKeyAsync($"{Orders}/{order.OrderId}/confirmation", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var location = await api.QueryAsync<int>(
            "INSERT INTO inventory.stock_location(location_code, location_name, location_type) VALUES ($1,'Invoice test','STORE') RETURNING location_id",
            No("I", 10));
        await api.ExecuteAsync("""
            INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason)
            VALUES ('ADJUSTMENT_IN',$1,$2,25,$3,2,'Invoice test opening stock')
            """, location, item, Today);
        return new(order.OrderId, location, ids);
    }

    private async Task ShipAsync(Scenario scenario, int line, decimal quantity)
    {
        using var response = await client.PostWithKeyAsync($"{Orders}/{scenario.OrderId}/shipments",
            new ShipmentInput(scenario.LineIds[line], scenario.LocationId, quantity, Today));
        _ = await response.ReadAsync<ShipmentView>();
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static InvoiceInput Input(InvoiceLineInput[] lines) => new(No("INV-", 24), Today, Today.AddDays(10), lines);
    private static string Path(Scenario scenario) => $"{Orders}/{scenario.OrderId}/invoices";
    private static string No(string prefix, int max) => (prefix + Guid.NewGuid().ToString("N"))[..max];
    private sealed record Scenario(int OrderId, int LocationId, int[] LineIds);
}
