using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Plans;
using Erp.Manufacturing.Features.Reports;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>
/// The late production orders report: GET /api/production-orders/late, which runs database/reports/p2m/late-orders.sql.
/// <para>
/// The API counts days late to today on its own clock, which tests can't move. So the orders here are planned for
/// January 2001: they are late whatever day the tests run, and no sample order is planned then. Rows are looked up by the
/// item each test makes.
/// </para>
/// </summary>
public sealed class LateOrderReportTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Main = 1; // DEPO-ANA
    private static readonly DateOnly Start = new(2001, 1, 1); // planned start; the orders are due 5 days later
    private static readonly DateOnly Due = Start.AddDays(5);

    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Today, as the API counts it.</summary>
    private static DateOnly Today => DateOnly.FromDateTime(TimeProvider.System.GetLocalNow().DateTime);

    private sealed record Orders(
        ProductionData.Factory Factory, int Responsible, ProductionOrderDetails Planned, ProductionOrderDetails Started,
        ProductionOrderDetails FinishedLate, ProductionOrderDetails OnTime, ProductionOrderDetails Cancelled, ProductionOrderDetails NotDueYet);

    /// <summary>
    /// Six orders of 2 tables, all due on 6 January 2001 but one: still planned, in progress (for another responsible
    /// employee), completed on 9 January, completed on the day, cancelled, and one not due for a month.
    /// </summary>
    private async Task<Orders> OrdersAsync()
    {
        var factory = await api.ApprovedPlanAsync(admin, production, bomFrom: Start, planFrom: Start);
        await production.CountAsync(Main, factory.Screws.ItemId, 10, new DateOnly(2000, 12, 1));
        await production.CountAsync(Main, factory.Wood.ItemId, 2, new DateOnly(2000, 12, 1));
        var responsible = await api.CreateEmployeeAsync();

        var cancelled = await NewOrderAsync(factory, Start); // first: once cancelled, it leaves room on the plan line's 10
        cancelled = await ActAsync(cancelled, "cancel");
        var planned = await NewOrderAsync(factory, Start);
        var started = await NewOrderAsync(factory, Start, responsible);
        await ActAsync(started, "release");
        started = await ActAsync(started, "start", Start.AddDays(1));
        var finishedLate = await FinishedAsync(factory, receivedOn: new DateOnly(2001, 1, 8), completedOn: new DateOnly(2001, 1, 9));
        var onTime = await FinishedAsync(factory, receivedOn: new DateOnly(2001, 1, 5), completedOn: Due);
        var notDueYet = await NotDueYetAsync(factory);
        return new Orders(factory, responsible, planned, started, finishedLate, onTime, cancelled, notDueYet);
    }

    /// <summary>An order of the same tables starting in 30 days, from a line of a second, current plan: orders stay in their plan's period.</summary>
    private async Task<ProductionOrderDetails> NotDueYetAsync(ProductionData.Factory factory)
    {
        var plan = await production.NewPlanAsync(Today, Today.AddDays(60));
        var line = (await (await production.AddPlanLineAsync(plan.PlanId, factory.Table.ItemId, 2, start: Today.AddDays(30), finish: Today.AddDays(35)))
            .ReadAsync<PlanDetails>()).Lines.Single();
        await (await production.PostWithKeyAsync($"/api/production-plans/{plan.PlanId}/approve", new { })).ReadAsync<PlanDetails>();
        return await (await production.CreateOrderAsync(line.PlanLineId, 2, Today.AddDays(30))).ReadAsync<ProductionOrderDetails>();
    }

    private async Task<ProductionOrderDetails> NewOrderAsync(ProductionData.Factory factory, DateOnly start, int? responsible = null) =>
        await (await production.CreateOrderAsync(factory.LineId, 2, start, responsible)).ReadAsync<ProductionOrderDetails>();

    private async Task<ProductionOrderDetails> ActAsync(ProductionOrderDetails order, string action, DateOnly? on = null) =>
        await (await production.OrderActionAsync(order.ProductionOrderId, action, on)).ReadAsync<ProductionOrderDetails>();

    /// <summary>An order started on 2 January 2001 with all its material, its 2 tables received, then completed.</summary>
    private async Task<ProductionOrderDetails> FinishedAsync(ProductionData.Factory factory, DateOnly receivedOn, DateOnly completedOn)
    {
        var started = Start.AddDays(1);
        var order = await NewOrderAsync(factory, Start);
        await ActAsync(order, "release");
        await ActAsync(order, "start", started);
        await production.IssueAsync(order.ProductionOrderId, factory.Screws.ItemId, 1, started);
        await production.IssueAsync(order.ProductionOrderId, factory.Wood.ItemId, 0.22m, started);
        await production.ReceiveAsync(order.ProductionOrderId, 2, receivedOn);
        return await ActAsync(order, "complete", completedOn);
    }

    private async Task<Paged<LateOrderRow>> ReportAsync(string filter, HttpClient? reader = null) =>
        (await (reader ?? production).GetFromJsonAsync<Paged<LateOrderRow>>($"/api/production-orders/late?{filter}", Cancel))!;

    [Fact]
    public async Task Overdue_and_finished_late_orders_are_listed_most_days_late_first()
    {
        var orders = await OrdersAsync();

        var report = await ReportAsync($"itemId={orders.Factory.Table.ItemId}&pageSize=200");

        // Planned and started are equally late, so they go by order number; the one finished 3 days late comes last.
        Assert.Equal([orders.Planned.ProductionOrderId, orders.Started.ProductionOrderId, orders.FinishedLate.ProductionOrderId],
            report.Items.Select(row => row.ProductionOrderId));
        var overdueDays = Today.DayNumber - Due.DayNumber;
        var (planned, started, finishedLate) = (report.Items[0], report.Items[1], report.Items[2]);
        Assert.Equal(("OVERDUE", "Overdue", overdueDays, "PLANNED", "Planned", Due, (DateOnly?)null), (planned.Kind, planned.KindLabel, planned.DaysLate, planned.Status, planned.StatusLabel, planned.PlannedFinishDate, planned.ActualStartDate));
        Assert.Equal(("OVERDUE", overdueDays, "IN_PROGRESS", (DateOnly?)Start.AddDays(1), orders.Responsible), (started.Kind, started.DaysLate, started.Status, started.ActualStartDate, started.ResponsibleId));
        Assert.Equal(("FINISHED_LATE", "Finished late", 3, "COMPLETED", (DateOnly?)new DateOnly(2001, 1, 9)), (finishedLate.Kind, finishedLate.KindLabel, finishedLate.DaysLate, finishedLate.Status, finishedLate.ActualFinishDate));
        Assert.Equal((orders.Factory.Table.ItemCode, "PIECE", "Piece", 2m, 2m), (finishedLate.ItemCode, finishedLate.UnitCode, finishedLate.UnitLabel, finishedLate.PlannedQuantity, finishedLate.ReceivedQuantity));
        Assert.Equal(orders.FinishedLate.OrderNo, finishedLate.OrderNo);
    }

    [Fact]
    public async Task The_report_is_filtered_and_paged()
    {
        var orders = await OrdersAsync();
        var item = $"itemId={orders.Factory.Table.ItemId}";

        var overdue = await ReportAsync($"{item}&kind=OVERDUE");
        var finishedLate = await ReportAsync($"{item}&kind=FINISHED_LATE");
        var theirs = await ReportAsync($"{item}&responsibleEmployeeId={orders.Responsible}");
        var dueOnTheDay = await ReportAsync($"{item}&from={Due:yyyy-MM-dd}&to={Due:yyyy-MM-dd}");
        var dueLater = await ReportAsync($"{item}&from={Due.AddDays(1):yyyy-MM-dd}");
        var secondPage = await ReportAsync($"{item}&page=2&pageSize=1");

        Assert.Equal([orders.Planned.ProductionOrderId, orders.Started.ProductionOrderId], overdue.Items.Select(row => row.ProductionOrderId));
        Assert.Equal([orders.FinishedLate.ProductionOrderId], finishedLate.Items.Select(row => row.ProductionOrderId));
        Assert.Equal([orders.Started.ProductionOrderId], theirs.Items.Select(row => row.ProductionOrderId));
        Assert.Equal(3, dueOnTheDay.Total);
        Assert.Empty(dueLater.Items);
        Assert.Equal((3, orders.Started.ProductionOrderId), (secondPage.Total, Assert.Single(secondPage.Items).ProductionOrderId));
    }

    [Fact]
    public async Task Another_kind_is_refused()
    {
        var response = await production.GetAsync("/api/production-orders/late?kind=LATE", Cancel);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Anyone_signed_in_reads_it_in_their_language()
    {
        var orders = await OrdersAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/production-orders/late?itemId={orders.Factory.Table.ItemId}");
        request.Headers.Add("Accept-Language", "tr-TR");

        var response = await api.LoginAs(ErpRoles.Sales).SendAsync(request, Cancel);
        var rows = (await response.ReadAsync<Paged<LateOrderRow>>()).Items;
        var anonymous = await api.CreateClient().GetAsync("/api/production-orders/late", Cancel);

        Assert.Equal(["Gecikmiş", "Gecikmiş", "Geç tamamlandı"], rows.Select(row => row.KindLabel));
        Assert.Equal(("Planlandı", "Adet"), (rows[0].StatusLabel, rows[0].UnitLabel));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }
}
