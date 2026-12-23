using Erp.Purchasing.Features.Orders;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Purchasing.Controllers;

/// <summary>Purchase orders to suppliers. Anyone signed in reads them; Purchasing and Admin write.</summary>
[ApiController]
[Route("api/purchase-orders")]
public sealed class PurchaseOrdersController(ICommandRunner commands, OrderQueries queries) : ControllerBase
{
    /// <summary>Orders, newest first, optionally with one status (DRAFT, APPROVED, SENT, CLOSED, CANCELLED) or for one supplier.</summary>
    [HttpGet]
    public Task<Paged<OrderSummary>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, string? status = null, int? supplierId = null) =>
        queries.ListAsync(status, supplierId, paging, cancellationToken);

    /// <summary>One order with its lines, received and open quantities. 404 purchase_order_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<OrderDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// A new DRAFT order, created by the caller. 409 purchasing_supplier_inactive (CORE-3), 409 purchasing_item_inactive or
    /// item_not_purchasable (PUR-1), 409 order_item_differs_from_requisition (PUR-2), 400 purchase_order_price_required,
    /// 400 posting_date_in_future.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public async Task<ActionResult<OrderDetails>> Create(OrderRequest body, CancellationToken cancellationToken)
    {
        var order = await commands.ExecuteAsync(new CreateOrder(body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = order.OrderId }, order);
    }

    /// <summary>
    /// Orders lines of an APPROVED requisition from one supplier: the ones sent, or every line not on an order yet. A line
    /// without a price takes the supplier's list price. The requisition closes once all its lines are ordered. 409
    /// requisition_not_approved, requisition_nothing_left_to_order, requisition_line_already_ordered, 404
    /// requisition_line_not_found, 400 purchase_order_price_required, and the checks of Create.
    /// </summary>
    [HttpPost("~/api/purchase-requisitions/{requisitionId:int}/purchase-orders")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<OrderDetails>> CreateFromRequisition(int requisitionId, OrderFromRequisitionRequest body, CancellationToken cancellationToken)
    {
        var order = await commands.ExecuteAsync(new CreateOrderFromRequisition(requisitionId, body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = order.OrderId }, order);
    }

    /// <summary>Adds a line to a draft. 409 purchase_order_not_draft (PUR-17), and the line checks of Create.</summary>
    [HttpPost("{id:int}/lines")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public async Task<ActionResult<OrderDetails>> AddLine(int id, OrderLineRequest body, CancellationToken cancellationToken)
    {
        var order = await commands.ExecuteAsync(new AddOrderLine(id, body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id }, order);
    }

    /// <summary>Changes a draft's line. 409 purchase_order_not_draft (PUR-17), 404 purchase_order_line_not_found.</summary>
    [HttpPut("{id:int}/lines/{lineId:int}")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public Task<OrderDetails> ChangeLine(int id, int lineId, OrderLineChange body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeOrderLine(id, lineId, body), cancellationToken);

    /// <summary>Removes a draft's line. 409 purchase_order_not_draft (PUR-17), 404 purchase_order_line_not_found.</summary>
    [HttpDelete("{id:int}/lines/{lineId:int}")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public Task<OrderDetails> RemoveLine(int id, int lineId, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new RemoveOrderLine(id, lineId), cancellationToken);

    /// <summary>Approves a draft, with the caller as approver (PUR-3). 409 purchase_order_not_draft, purchase_order_empty, and the supplier and item checks.</summary>
    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<OrderDetails> Approve(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeOrderStatus(id, OrderAction.Approve), cancellationToken);

    /// <summary>Marks an approved order as sent to the supplier. 409 purchase_order_not_approved.</summary>
    [HttpPost("{id:int}/send")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<OrderDetails> Send(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeOrderStatus(id, OrderAction.Send), cancellationToken);

    /// <summary>Cancels an order nothing was received on. 409 purchase_order_has_receipts, purchase_order_cannot_be_cancelled.</summary>
    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<OrderDetails> Cancel(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeOrderStatus(id, OrderAction.Cancel), cancellationToken);

    /// <summary>Closes an approved or sent order: nothing more will be received. 409 purchase_order_cannot_be_closed.</summary>
    [HttpPost("{id:int}/close")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<OrderDetails> Close(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeOrderStatus(id, OrderAction.Close), cancellationToken);
}
