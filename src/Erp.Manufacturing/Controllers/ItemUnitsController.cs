using System.ComponentModel.DataAnnotations;
using Erp.Manufacturing.Features.Orders;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Manufacturing.Controllers;

/// <summary>
/// Units of serial-numbered items: recorded when they're received from production, moved by stock transfers, sent by
/// shipments and brought back by customer returns (INV-9). Anyone signed in reads them.
/// </summary>
[ApiController]
[Route("api/item-units")]
public sealed class ItemUnitsController(ICommandRunner commands, ItemUnitQueries queries) : ControllerBase
{
    /// <summary>Units by item and serial number. With itemId and locationId, the ones that can be shipped or moved from there.</summary>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="itemId">Only the units of this item.</param>
    /// <param name="productionOrderId">Only the units this production order made.</param>
    /// <param name="status">Only IN_STOCK, SHIPPED or SCRAPPED ones.</param>
    /// <param name="locationId">Only the units at this location.</param>
    /// <param name="transferId">Only the units this stock transfer moved.</param>
    /// <param name="shipmentId">Only the units this shipment sent and the customer still has.</param>
    /// <param name="orderLineId">Only the units shipped on this customer order line that the customer still has: the ones they can send back.</param>
    /// <param name="returnId">Only the units this customer return brought back.</param>
    /// <param name="withoutLocation">True for only the units in stock that nobody has recorded a location for.</param>
    [HttpGet]
    public Task<Paged<ItemUnitDetails>> List(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken,
        int? itemId = null, int? productionOrderId = null, [AllowedValues(null, "IN_STOCK", "SHIPPED", "SCRAPPED")] string? status = null,
        int? locationId = null, int? transferId = null, int? shipmentId = null, int? orderLineId = null, int? returnId = null, bool withoutLocation = false) =>
        queries.ListAsync(new ItemUnitFilter(itemId, productionOrderId, status, locationId, transferId, shipmentId, orderLineId, returnId, withoutLocation), paging, cancellationToken);

    /// <summary>One unit. 404 item_unit_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<ItemUnitDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// Records where a unit in stock is, when that isn't known: units from before locations were recorded. Until then it
    /// can't be shipped or moved. 409 item_unit_location_known (a known location changes only through a transfer),
    /// 409 item_unit_not_in_stock, 409 item_unit_over_stock when that location has no stock left without a serial number,
    /// 400 unknown_location, 404 item_unit_not_found. Sending the same location again changes nothing.
    /// </summary>
    [HttpPut("{id:int}/location")]
    [Authorize(Policy = ErpPolicies.WriteInventory)]
    public Task<ItemUnitDetails> RecordLocation(int id, UnitLocationRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new RecordUnitLocation(id, body.LocationId!.Value), cancellationToken);
}
