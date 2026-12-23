using Erp.Sales.Errors;
using Erp.Sales.Features.Orders;
using Erp.Shared.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Sales.Controllers;

[ApiController]
[Route("api/sales-orders")]
public sealed class SalesOrdersController(ICommandRunner commands, OrderQueries queries) : ControllerBase
{
    /// <summary>Lists sales orders, newest order ID first.</summary>
    [HttpGet]
    public Task<Paged<OrderHeader>> List([FromQuery] PageRequest paging, CancellationToken ct) =>
        queries.ListAsync(paging, ct);

    /// <summary>Gets a sales order and its lines by order ID.</summary>
    [HttpGet("{id:int}")]
    public Task<OrderDetail> Get(int id, CancellationToken ct) => queries.GetAsync(id, ct);

    /// <summary>Creates a draft sales order for an active customer.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost]
    public async Task<ActionResult<OrderHeader>> Create(NewOrder input, CancellationToken ct)
    {
        var order = await commands.ExecuteAsync(new CreateOrder(input), ct);
        return CreatedAtAction(nameof(Get), new { id = order.OrderId }, order);
    }

    /// <summary>Adds a line to a draft sales order.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("{id:int}/lines")]
    public async Task<ActionResult<OrderLineView>> AddLine(int id, OrderLineInput input, CancellationToken ct)
    {
        var line = await commands.ExecuteAsync(new AddOrderLine(id, input), ct);
        return CreatedAtAction(nameof(GetLine), new { id, lineId = line.OrderLineId }, line);
    }

    /// <summary>Gets a line belonging to the specified sales order.</summary>
    [HttpGet("{id:int}/lines/{lineId:int}")]
    public Task<OrderLineView> GetLine(int id, int lineId, CancellationToken ct) => queries.GetLineAsync(id, lineId, ct);

    /// <summary>Updates a line on a draft sales order.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPut("{id:int}/lines/{lineId:int}")]
    public Task<OrderLineView> EditLine(int id, int lineId, OrderLineInput input, CancellationToken ct) =>
        commands.ExecuteAsync(new EditOrderLine(id, lineId, input), ct);

    /// <summary>Removes a line from a draft sales order.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpDelete("{id:int}/lines/{lineId:int}")]
    public Task<OrderLineView> DeleteLine(int id, int lineId, CancellationToken ct) =>
        commands.ExecuteAsync(new RemoveOrderLine(id, lineId), ct);

    /// <summary>Rejects retired direct shipment writes; complete an existing numbered document instead.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("{id:int}/shipments")]
    public IActionResult Ship(int id) =>
        throw new ErpException(SalesErrors.ShipmentDocumentRequired);

    /// <summary>Confirms a draft sales order so it can be shipped.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("{id:int}/confirmation")]
    [RequiresIdempotencyKey]
    public Task<OrderHeader> Confirm(int id, CancellationToken ct) =>
        commands.ExecuteAsync(new ConfirmOrder(id), ct);

    /// <summary>Checks the current cancellation eligibility; this does not reserve the order or change anything.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpGet("{id:int}/cancellation-eligibility")]
    public Task<OrderCancellationEligibility> CancellationEligibility(int id, CancellationToken ct) =>
        queries.CancellationEligibilityAsync(id, ct);

    /// <summary>Cancels a confirmed, unshipped order with no blocking Production dependency.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("{id:int}/cancellation")]
    [RequiresIdempotencyKey]
    public Task<OrderHeader> Cancel(int id, CancellationToken ct) =>
        commands.ExecuteAsync(new CancelOrder(id), ct);
}
