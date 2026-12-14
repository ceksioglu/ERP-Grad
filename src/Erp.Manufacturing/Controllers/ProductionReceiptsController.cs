using Erp.Manufacturing.Features.Orders;
using Erp.Shared.Queries;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Manufacturing.Controllers;

/// <summary>
/// The report of finished goods received from production. Anyone signed in reads it; receipts are entered with
/// POST /api/production-orders/{id}/receipts.
/// </summary>
[ApiController]
[Route("api/production-receipts")]
public sealed class ProductionReceiptsController(ProductionReceiptQueries queries) : ControllerBase
{
    /// <summary>
    /// Receipts, the latest day first, each with how much of its order had been received by then and what remained. For
    /// the serial numbers an order made, use GET /api/item-units?productionOrderId=….
    /// </summary>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="from">Only goods received on this day or later.</param>
    /// <param name="to">Only goods received on this day or earlier.</param>
    /// <param name="productionOrderId">Only the receipts of this production order.</param>
    /// <param name="itemId">Only the receipts of this item.</param>
    /// <param name="locationId">Only the goods received into this location.</param>
    [HttpGet]
    public Task<Paged<ProductionReceiptRow>> List(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken,
        DateOnly? from = null, DateOnly? to = null, int? productionOrderId = null, int? itemId = null, int? locationId = null) =>
        queries.ListAsync(from, to, productionOrderId, itemId, locationId, paging, cancellationToken);
}
