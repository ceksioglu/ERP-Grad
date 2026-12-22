using System.ComponentModel.DataAnnotations;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Reports;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Erp.Manufacturing.Controllers;

/// <summary>
/// Production orders: making part of an approved plan line. Anyone signed in reads them; Production and Admins write.
/// Statuses go PLANNED, RELEASED, IN_PROGRESS, COMPLETED (MFG-13).
/// </summary>
[ApiController]
[Route("api/production-orders")]
public sealed class ProductionOrdersController(ICommandRunner commands, ProductionOrderQueries queries) : ControllerBase
{
    /// <summary>Orders, the latest planned start first.</summary>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="status">Only PLANNED, RELEASED, IN_PROGRESS, COMPLETED or CANCELLED ones.</param>
    /// <param name="planId">Only the orders of this production plan.</param>
    /// <param name="itemId">Only the orders that make this item.</param>
    /// <param name="responsibleEmployeeId">Only the orders this employee is responsible for.</param>
    [HttpGet]
    public Task<Paged<ProductionOrderSummary>> List(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken,
        [AllowedValues(null, "PLANNED", "RELEASED", "IN_PROGRESS", "COMPLETED", "CANCELLED")] string? status = null,
        int? planId = null, int? itemId = null, int? responsibleEmployeeId = null) =>
        queries.ListAsync(status, planId, itemId, responsibleEmployeeId, paging, cancellationToken);

    /// <summary>
    /// Late orders, most days late first. OVERDUE: planned, released or in progress, and the planned finish has passed;
    /// days late count to today. FINISHED_LATE: completed after the planned finish; days late count to the day it was
    /// completed. Cancelled orders are left out. It runs database/reports/p2m/late-orders.sql, as psql does.
    /// </summary>
    /// <param name="report">The report.</param>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="kind">Only OVERDUE or only FINISHED_LATE orders.</param>
    /// <param name="itemId">Only the orders that make this item.</param>
    /// <param name="responsibleEmployeeId">Only the orders this employee is responsible for.</param>
    /// <param name="from">Only orders planned to finish on this day or later.</param>
    /// <param name="to">Only orders planned to finish on this day or earlier.</param>
    [HttpGet("late")]
    public Task<Paged<LateOrderRow>> Late(
        [FromServices] LateOrderQueries report, [FromQuery] PageRequest paging, CancellationToken cancellationToken,
        [AllowedValues(null, LateKind.Overdue, LateKind.FinishedLate)] string? kind = null,
        int? itemId = null, int? responsibleEmployeeId = null, DateOnly? from = null, DateOnly? to = null) =>
        report.ListAsync(kind, itemId, responsibleEmployeeId, from, to, paging, cancellationToken);

    /// <summary>One order with its components and operations. 404 production_order_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<ProductionOrderDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// Creates an order for part of an approved plan line, dated inside the plan's period. Its BOM (approved, in effect on
    /// the planned start, and the one the plan line was planned with) and routing (the item's approved one) are picked for
    /// it, and its components and operations copied from them. 400 unknown_plan_line, invalid_order_dates,
    /// fractional_quantity or quantity_too_precise; 409 plan_not_approved, order_outside_plan_period or
    /// order_bom_differs_from_plan (MFG-12), no_bom_in_effect or no_approved_routing (MFG-9), order_exceeds_plan_line
    /// (MFG-10), responsible_not_active, item_inactive or item_not_manufacturable (MFG-1).
    /// </summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // adds to the plan line's assigned quantity, a running total
    public async Task<ActionResult<ProductionOrderDetails>> Create(NewOrderRequest body, CancellationToken cancellationToken)
    {
        var order = await commands.ExecuteAsync(new CreateOrder(body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = order.ProductionOrderId }, order);
    }

    /// <summary>PLANNED to RELEASED. 409 order_not_planned.</summary>
    [HttpPost("{id:int}/release")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<ProductionOrderDetails> Release(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ReleaseOrder(id), cancellationToken);

    /// <summary>
    /// RELEASED to IN_PROGRESS, on the given day or today, and no later than any material issued to it while released
    /// (MFG-14). 400 posting_date_in_future; 409 order_not_released or start_after_material_issued.
    /// </summary>
    [HttpPost("{id:int}/start")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<ProductionOrderDetails> Start(int id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] OrderDateRequest? body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new StartOrder(id, body?.Date), cancellationToken);

    /// <summary>
    /// IN_PROGRESS to COMPLETED, on the given day or today, not before its last receipt; it may complete short of its
    /// planned quantity. 400 posting_date_in_future or finish_before_start; 409 order_not_in_progress, nothing_received or
    /// finish_before_receipt.
    /// </summary>
    [HttpPost("{id:int}/complete")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<ProductionOrderDetails> Complete(int id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] OrderDateRequest? body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new CompleteOrder(id, body?.Date), cancellationToken);

    /// <summary>
    /// Cancels an order nothing has been received from, on the given day or today. Everything issued to it goes back to
    /// the locations it came from (MFG-21), and its plan line gets the quantity back. 400
    /// posting_date_in_future; 409 order_finished, order_has_receipts or material_before_start.
    /// </summary>
    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change that moves stock
    public Task<ProductionOrderDetails> Cancel(int id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] OrderDateRequest? body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new CancelOrder(id, body?.Date), cancellationToken);

    /// <summary>
    /// Issues material from a location to a released or in-progress order (MFG-14), up to its required quantity
    /// (MFG-15). 400 component_not_in_order, fractional_quantity, quantity_too_precise or posting_date_in_future; 409
    /// order_not_open_for_material, material_before_start, issue_exceeds_requirement, insufficient_stock or location_inactive.
    /// </summary>
    [HttpPost("{id:int}/material-issues")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // it moves stock
    public async Task<ActionResult<MaterialPosted>> IssueMaterial(int id, MaterialRequest body, CancellationToken cancellationToken)
    {
        var issued = await commands.ExecuteAsync(new IssueMaterial(id, body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id }, issued);
    }

    /// <summary>
    /// Receives finished goods into stock from an in-progress or completed order whose plan isn't closed, not before it
    /// started and not after a completed order finished (MFG-16), never more than planned (MFG-17), and only as much as
    /// the material issued by the receipt's day covers (MFG-18). A serialized item lists one serial number per unit
    /// (MFG-19). The signed-in employee is the inspector. 400 serial_numbers_mismatch, serial_numbers_not_allowed,
    /// duplicate_serial_number, invalid_serial_number, fractional_quantity, quantity_too_precise or
    /// posting_date_in_future; 409 order_not_started_for_receipt, plan_closed, receipt_before_start,
    /// receipt_after_finish, receipt_exceeds_planned, material_not_issued, serial_number_taken or location_inactive.
    /// </summary>
    [HttpPost("{id:int}/receipts")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // it moves stock
    public async Task<ActionResult<ReceiptPosted>> Receive(int id, ReceiptRequest body, CancellationToken cancellationToken)
    {
        var received = await commands.ExecuteAsync(new ReceiveGoods(id, body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id }, received);
    }

    /// <summary>
    /// Returns material the order didn't use to a location, also from a completed order that made fewer than planned.
    /// Never more than had been issued by that day (409 return_exceeds_issued), nor material the goods received from the
    /// order used (MFG-18, 409 return_used_by_receipts). Otherwise the same errors as issuing.
    /// </summary>
    [HttpPost("{id:int}/material-returns")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // it moves stock
    public async Task<ActionResult<MaterialPosted>> ReturnMaterial(int id, MaterialRequest body, CancellationToken cancellationToken)
    {
        var returned = await commands.ExecuteAsync(new ReturnMaterial(id, body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id }, returned);
    }

    /// <summary>
    /// Hands an unfinished order to another active employee, for example before its responsible employee leaves (HR-7).
    /// 409 order_finished or responsible_not_active.
    /// </summary>
    [HttpPut("{id:int}/responsible")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<ProductionOrderDetails> HandOver(int id, ResponsibleRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new HandOverOrder(id, body.EmployeeId!.Value), cancellationToken);

    /// <summary>
    /// Starts an operation of an order in progress, once the one before it in the routing has started; the signed-in
    /// employee is its operator. 404 order_operation_not_found; 409 order_not_in_progress, operation_not_waiting or
    /// previous_operation_not_started.
    /// </summary>
    [HttpPost("{id:int}/operations/{operationId:int}/start")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<ProductionOrderDetails> StartOperation(int id, int operationId, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new StartOperation(id, operationId), cancellationToken);

    /// <summary>
    /// Completes a started operation, once the one before it in the routing is completed. 404 order_operation_not_found;
    /// 409 order_not_in_progress, operation_not_started or previous_operation_not_completed.
    /// </summary>
    [HttpPost("{id:int}/operations/{operationId:int}/complete")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<ProductionOrderDetails> CompleteOperation(int id, int operationId, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new CompleteOperation(id, operationId), cancellationToken);
}
