using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.IntegrationTests.Manufacturing;
using Erp.IntegrationTests.Sales;
using Erp.Inventory.Features.Stock;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Plans;
using Erp.Purchasing.Features.Invoices;
using Erp.Purchasing.Features.Orders;
using Erp.Purchasing.Features.Receipts;
using Erp.Purchasing.Features.Requisitions;
using Erp.Sales.Features.Invoices;
using Erp.Sales.Features.Orders;
using Erp.Sales.Features.Payments;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Foundation;

/// <summary>
/// Sales, Production and Purchasing in one run, through the API and with each department's own account: a customer orders
/// chairs, we plan them, buy the wood and everything else that's missing, make the seats and the chairs, ship them,
/// invoice them and get paid, and pay our suppliers. database/tests/full-cycle-test.sql tells the same story in SQL. Each
/// module has its own tests for its rules; this one checks that the three fit together and leave consistent records.
///
/// It needs the sample data as it is: the MDF boards in stock are whole ones, and 18 of the seats are in Bursa, so they
/// are transferred to the main warehouse before the chairs are made.
///
/// Not covered: HR, the screens, and shipping serial-numbered tables (SAL-16). It sells the chair (MM-0002).
/// </summary>
public sealed class FullCycleTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int MainWarehouse = 1; // DEPO-ANA
    private const decimal Chairs = 1000; // more than the sample stock has wood, board, screws or varnish for
    private const decimal ChairPrice = 2250m;

    private readonly HttpClient sales = api.LoginAs(ErpRoles.Sales);
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient purchasing = api.LoginAs(ErpRoles.Purchasing);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public async Task A_customer_order_is_planned_bought_for_made_shipped_and_paid()
    {
        var chair = await ItemAsync("MM-0002");
        var seat = await ItemAsync("BL-0002");
        var chairsBefore = await api.StockAsync(MainWarehouse, chair);

        // Sales: a customer orders the chairs.
        var order = await (await sales.PostAsJsonAsync("/api/sales-orders",
            new NewOrder($"SO-{EngineeringData.NewCode()}", 1, Today, "TRY"), Cancel)).ReadAsync<OrderHeader>();
        var sold = await (await sales.PostAsJsonAsync($"/api/sales-orders/{order.OrderId}/lines",
            new OrderLineInput(chair, Chairs, ChairPrice, 20), Cancel)).ReadAsync<OrderLineView>();
        await (await sales.PostWithKeyAsync($"/api/sales-orders/{order.OrderId}/confirmation", new { })).ReadAsync<OrderHeader>();

        // Production: a plan for that order line. Approving it adds a line to make the seats first, and asks Purchasing
        // for every material the two are short of.
        var plan = await production.NewPlanAsync(Today.AddDays(-30), Today.AddDays(30));
        await (await production.AddPlanLineAsync(plan.PlanId, chair, Chairs, sold.OrderLineId, Today, Today.AddDays(10))).ReadAsync<PlanDetails>();
        plan = await (await production.PostWithKeyAsync($"/api/production-plans/{plan.PlanId}/approve", new { })).ReadAsync<PlanDetails>();
        Assert.Equal("APPROVED", plan.Status);
        Assert.Equal(Chairs, await api.PlannedForSaleAsync(sold.OrderLineId)); // Sales knows its line is planned (MFG-8)
        var chairLine = Assert.Single(plan.Lines, line => line.ItemId == chair);
        var seatLine = Assert.Single(plan.Lines, line => line.ItemId == seat);

        // Purchasing: approves the plan's requisition, orders it, receives it, and pays the supplier's invoice.
        await BuyForPlanAsync(plan.PlanId, ["HM-0001", "HM-0002", "SM-0001", "SM-0002"]); // wood, board, screws, varnish

        // Production: the seats, then the chairs that use them. The plan counted the seats in stock everywhere, so the
        // ones in Bursa come to the main warehouse first.
        await MakeAsync(seatLine);
        await BringToMainWarehouseAsync(seat);
        await MakeAsync(chairLine);
        Assert.Equal(chairsBefore + Chairs, await api.StockAsync(MainWarehouse, chair));
        var closed = await (await production.PostWithKeyAsync($"/api/production-plans/{plan.PlanId}/close", new { })).ReadAsync<PlanDetails>();
        Assert.Equal("CLOSED", closed.Status);
        Assert.Equal(Chairs, await api.PlannedForSaleAsync(sold.OrderLineId)); // all made, so nothing is given back

        // Sales: ships them, invoices them, and gets paid.
        await ShipmentApi.ShipAsync(sales, order.OrderId, sold.OrderLineId, MainWarehouse, Chairs, Today);
        Assert.Equal(chairsBefore, await api.StockAsync(MainWarehouse, chair));
        var invoice = await (await sales.PostWithKeyAsync($"/api/sales-orders/{order.OrderId}/invoices",
            new InvoiceInput($"INV-{EngineeringData.NewCode()}", Today, Today.AddDays(30), [new InvoiceLineInput(sold.OrderLineId, Chairs)])))
            .ReadAsync<InvoiceView>();
        Assert.Equal((2_250_000m, 450_000m, 2_700_000m), (invoice.SubtotalAmount, invoice.TaxAmount, invoice.TotalAmount));
        var paid = await (await sales.PostWithKeyAsync($"/api/sales-orders/{order.OrderId}/invoices/{invoice.InvoiceId}/payments",
            new PaymentInput($"PAY-{EngineeringData.NewCode()}", Today, invoice.TotalAmount))).ReadAsync<PaymentReceipt>();
        Assert.Equal((2_700_000m, 0m), (paid.PaidAmount, paid.BalanceDue));

        await api.AssertConsistentAsync();
    }

    /// <summary>
    /// Everything the plan asked for, from its requisition to the paid invoice. One supplier sells it all here, at the
    /// item's standard cost, which is the simplest way to order a whole requisition.
    /// </summary>
    private async Task BuyForPlanAsync(int planId, string[] materials)
    {
        var requisitionId = await api.QueryAsync<int>("SELECT requisition_id FROM purchasing.purchase_requisition WHERE production_plan_id = $1", planId);
        var requisition = await (await purchasing.GetAsync($"/api/purchase-requisitions/{requisitionId}", Cancel)).ReadAsync<RequisitionDetails>();
        Assert.Equal(materials, requisition.Lines.Select(line => line.ItemCode).Order());
        Assert.Equal("SUBMITTED", requisition.Status); // the plan sends it for approval itself (MFG-23)
        await (await purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisitionId}/approve", new { })).ReadAsync<RequisitionDetails>();

        var lines = new List<object>();
        foreach (var line in requisition.Lines)
        {
            var cost = await api.QueryAsync<decimal>("SELECT standard_cost FROM core.item WHERE item_id = $1", line.ItemId);
            lines.Add(new { quantity = line.Quantity, unitPrice = cost, requisitionLineId = line.RequisitionLineId });
        }
        var order = await (await purchasing.PostAsJsonAsync("/api/purchase-orders",
            new { supplierId = 1, expectedOn = Today, lines }, Cancel)).ReadAsync<OrderDetails>();
        await (await purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/approve", new { })).ReadAsync<OrderDetails>();
        await (await purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/send", new { })).ReadAsync<OrderDetails>();

        var receipt = await (await purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/receipts", new
        {
            locationId = MainWarehouse,
            deliveryNoteNo = "IRS-FULL-CYCLE",
            lines = order.Lines.Select(line => new { orderLineId = line.OrderLineId, acceptedQuantity = line.Quantity }),
        })).ReadAsync<ReceiptDetails>();
        var invoice = await (await purchasing.PostWithKeyAsync("/api/supplier-invoices", new
        {
            orderId = order.OrderId,
            invoiceNo = $"INV-{EngineeringData.NewCode()}",
            issuedOn = Today,
            lines = receipt.Lines.Select(line => new { receiptLineId = line.ReceiptLineId, quantity = line.AcceptedQuantity }),
        })).ReadAsync<InvoiceDetails>();
        invoice = await (await purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve", new { })).ReadAsync<InvoiceDetails>();
        await (await purchasing.PostWithKeyAsync("/api/supplier-payments", new
        {
            supplierId = order.SupplierId,
            paymentType = "PAYMENT",
            paidOn = Today,
            paymentMethod = "EFT",
            currencyCode = "TRY",
            amount = invoice.TotalAmount,
            allocations = new[] { new { invoiceId = invoice.InvoiceId, amount = invoice.TotalAmount } },
        })).ReadAsync<object>();
        invoice = await (await purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}", Cancel)).ReadAsync<InvoiceDetails>();
        Assert.Equal(0m, invoice.BalanceDue);
    }

    /// <summary>Moves all the item's stock at other locations to the main warehouse, where production takes its materials.</summary>
    private async Task BringToMainWarehouseAsync(int itemId)
    {
        var balances = await (await production.GetAsync($"/api/stock/balances?itemId={itemId}", Cancel)).ReadAsync<Paged<StockBalanceRow>>();
        var elsewhere = balances.Items.Where(balance => balance.LocationId != MainWarehouse && balance.Quantity > 0).ToList();
        Assert.NotEmpty(elsewhere);
        foreach (var balance in elsewhere)
        {
            await (await production.PostWithKeyAsync("/api/stock/transfers",
                new { itemId, fromLocationId = balance.LocationId, toLocationId = MainWarehouse, quantity = balance.Quantity })).ReadAsync<object>();
        }
    }

    /// <summary>Makes the whole plan line today: releases and starts its order, issues its materials, does its steps and receives it.</summary>
    private async Task MakeAsync(PlanLineDetails line)
    {
        var order = await (await production.CreateOrderAsync(line.PlanLineId, line.PlannedQuantity)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "start")).ReadAsync<ProductionOrderDetails>();
        foreach (var component in order.Components)
        {
            await production.IssueAsync(order.ProductionOrderId, component.ComponentItemId, component.RequiredQuantity, Today, MainWarehouse);
        }
        foreach (var operation in order.Operations)
        {
            var step = $"/api/production-orders/{order.ProductionOrderId}/operations/{operation.OrderOperationId}";
            await (await production.PostWithKeyAsync($"{step}/start", new { })).ReadAsync<object>();
            await (await production.PostWithKeyAsync($"{step}/complete", new { })).ReadAsync<object>();
        }
        await production.ReceiveAsync(order.ProductionOrderId, line.PlannedQuantity, Today, MainWarehouse);
        var done = await (await production.OrderActionAsync(order.ProductionOrderId, "complete")).ReadAsync<ProductionOrderDetails>();
        Assert.Equal(("COMPLETED", line.PlannedQuantity), (done.Status, done.ReceivedQuantity));
    }

    private Task<int> ItemAsync(string code) => api.QueryAsync<int>("SELECT item_id FROM core.item WHERE item_code = $1", code);
}
