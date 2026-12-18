using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Plans;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>Planning test data: plans made through the API, and customer orders to plan for.</summary>
internal static class PlanningData
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static readonly DateOnly PeriodStart = new(2027, 1, 1);
    public static readonly DateOnly PeriodEnd = new(2027, 3, 31);

    /// <summary>A new draft plan, by default for January to March 2027.</summary>
    public static async Task<PlanDetails> NewPlanAsync(this HttpClient client, DateOnly? start = null, DateOnly? end = null)
    {
        var response = await client.PostAsJsonAsync("/api/production-plans", new PlanRequest("Test plan", start ?? PeriodStart, end ?? PeriodEnd), Cancel);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<PlanDetails>();
    }

    /// <summary>Adds a line, by default made from 1 to 10 February 2027.</summary>
    public static Task<HttpResponseMessage> AddPlanLineAsync(
        this HttpClient client, int planId, int itemId, decimal quantity, int? salesOrderLineId = null, DateOnly? start = null, DateOnly? finish = null) =>
        client.PostWithKeyAsync($"/api/production-plans/{planId}/lines",
            new PlanLineRequest(itemId, salesOrderLineId, quantity, start ?? new DateOnly(2027, 2, 1), finish ?? new DateOnly(2027, 2, 10)));

    public static async Task<PlanDetails> GetPlanAsync(this HttpClient client, int planId) =>
        await (await client.GetAsync($"/api/production-plans/{planId}", Cancel)).ReadAsync<PlanDetails>();

    /// <summary>
    /// A customer order with one line for the item, written straight to the database: the Sales API would refuse these
    /// test items, which aren't for sale. By default confirmed and dated 2 January 2027. Returns the order line's id.
    /// </summary>
    public static Task<int> NewSalesOrderLineAsync(this ErpApi api, int itemId, decimal quantity, string status = "CONFIRMED", DateOnly? orderedOn = null) =>
        api.QueryAsync<int>(
            """
            WITH new_order AS (
                INSERT INTO sales.sales_order (order_no, customer_id, ordered_on, currency_code, status, created_by)
                SELECT $1, (SELECT customer_id FROM core.customer WHERE is_active ORDER BY customer_id LIMIT 1), $2, 'TRY', $3,
                       (SELECT employee_id FROM core.employee WHERE employee_no = 'E-0002')
                RETURNING order_id)
            INSERT INTO sales.sales_order_line (order_id, line_no, item_id, quantity, unit_price, tax_rate)
            SELECT order_id, 1, $4, $5, 100, 20 FROM new_order
            RETURNING order_line_id
            """,
            $"SO-{EngineeringData.NewCode()}", orderedOn ?? new DateOnly(2027, 1, 2), status, itemId, quantity);

    /// <summary>
    /// How much of the order line production plans cover, as Sales keeps it (sales_order_line.planned_quantity). P2M
    /// changes it only through Sales' ISalesPlanning (MFG-8).
    /// </summary>
    public static Task<decimal> PlannedForSaleAsync(this ErpApi api, int salesOrderLineId) =>
        api.QueryAsync<decimal>("SELECT planned_quantity FROM sales.sales_order_line WHERE order_line_id = $1", salesOrderLineId);
}
