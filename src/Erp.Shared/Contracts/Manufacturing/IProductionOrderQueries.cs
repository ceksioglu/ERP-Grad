namespace Erp.Shared.Contracts.Manufacturing;

/// <summary>Production orders, as other modules need to read them. Owner: ceksioglu (Manufacturing). Used by HR (HR-7) and Sales (P-6).</summary>
public interface IProductionOrderQueries
{
    /// <summary>Returns the number of a production plan that prevents cancelling this sales order, or null.</summary>
    Task<string?> FindSalesCancellationBlockAsync(int salesOrderId, CancellationToken cancellationToken);

    /// <summary>
    /// The production orders this employee is responsible for that aren't completed or cancelled, so HR can have
    /// them handed over before the employee leaves.
    /// </summary>
    Task<IReadOnlyList<OpenProductionOrder>> OpenOrdersForAsync(int employeeId, CancellationToken cancellationToken);
}

/// <summary>A production order that isn't finished yet.</summary>
/// <param name="Id">production_order_id.</param>
/// <param name="OrderNo">The order number people use.</param>
/// <param name="Status">PLANNED, RELEASED or IN_PROGRESS.</param>
public sealed record OpenProductionOrder(int Id, string OrderNo, string Status);
