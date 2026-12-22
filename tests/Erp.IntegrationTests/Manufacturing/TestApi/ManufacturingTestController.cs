using Erp.Shared.Commands;
using Erp.Shared.Contracts.Manufacturing;
using Microsoft.AspNetCore.Mvc;

namespace Erp.IntegrationTests.Manufacturing.TestApi;

/// <summary>Endpoints that exist only in the integration tests: the contracts P2M owns, called the way other modules call them.</summary>
[ApiController]
[Route("test/manufacturing")]
public sealed class ManufacturingTestController(IProductionOrderQueries orders, ICommandRunner commands) : ControllerBase
{
    /// <summary>What HR's leave command sees through IProductionOrderQueries (HR-7).</summary>
    [HttpGet("open-orders/{employeeId:int}")]
    public Task<IReadOnlyList<OpenProductionOrder>> OpenOrders(int employeeId, CancellationToken cancellationToken) =>
        orders.OpenOrdersForAsync(employeeId, cancellationToken);

    /// <summary>A shipment of serialized units, as Sales will post it, through IItemUnits (SAL-16).</summary>
    [HttpPost("shipments")]
    public async Task<ActionResult<int>> Ship(ShipUnits body, CancellationToken cancellationToken) =>
        Created("/test/manufacturing/shipments", await commands.ExecuteAsync(body, cancellationToken));

    /// <summary>Takes a shipment back, as Sales' reversal will: its stock movement, then its units (INV-9).</summary>
    [HttpPost("shipments/{shipmentId:int}/reverse")]
    public Task<int> Reverse(int shipmentId, [FromQuery] bool forgetUnits, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ReverseShippedUnits(shipmentId, forgetUnits), cancellationToken);

    /// <summary>Units a customer sends back, as Sales' return does, through IItemUnits (SAL-16, SAL-17).</summary>
    [HttpPost("returns")]
    public async Task<ActionResult<int>> Return(ReturnUnits body, CancellationToken cancellationToken) =>
        Created("/test/manufacturing/returns", await commands.ExecuteAsync(body, cancellationToken));
}
