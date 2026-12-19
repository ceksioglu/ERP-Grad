using System.ComponentModel.DataAnnotations;
using Erp.Manufacturing.Features.Orders;
using Erp.Shared.Queries;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Manufacturing.Controllers;

/// <summary>Serialized units of finished goods, recorded when they're received from production. Anyone signed in reads them.</summary>
[ApiController]
[Route("api/item-units")]
public sealed class ItemUnitsController(ItemUnitQueries queries) : ControllerBase
{
    /// <summary>Units by item and serial number.</summary>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="itemId">Only the units of this item.</param>
    /// <param name="productionOrderId">Only the units this production order made.</param>
    /// <param name="status">Only IN_STOCK, SHIPPED or SCRAPPED ones. IN_STOCK gives the units Sales can ship.</param>
    [HttpGet]
    public Task<Paged<ItemUnitDetails>> List(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken,
        int? itemId = null, int? productionOrderId = null, [AllowedValues(null, "IN_STOCK", "SHIPPED", "SCRAPPED")] string? status = null) =>
        queries.ListAsync(itemId, productionOrderId, status, paging, cancellationToken);
}
