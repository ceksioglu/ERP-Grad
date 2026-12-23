using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Orders;

internal sealed class OrderHandlers(SalesDbContext db, ICurrentUser user, IStockPosting stock, TimeProvider time, IPostingRules rules, IShipmentCompletionEligibility shipmentEligibility, ShipmentDocumentQueries shipmentDocuments, IItemUnits itemUnits, IProductionOrderQueries productionOrders)
    : ICommandHandler<CreateOrder, OrderHeader>,
      ICommandHandler<AddOrderLine, OrderLineView>,
      ICommandHandler<EditOrderLine, OrderLineView>,
      ICommandHandler<RemoveOrderLine, OrderLineView>,
      ICommandHandler<ConfirmOrder, OrderHeader>,
      ICommandHandler<CancelOrder, OrderHeader>,
      ICommandHandler<PrepareShipment, ShipmentDocumentView>,
      ICommandHandler<CompleteShipment, ShipmentDocumentView>,
      ICommandHandler<ReassignShipment, ShipmentDocumentView>
{
    public async Task<OrderHeader> HandleAsync(CreateOrder command, CancellationToken ct)
    {
        var employee = user.EmployeeId;
        var input = command.Input;
        if (string.IsNullOrWhiteSpace(input.OrderNo) || input.OrderedOn == default)
            throw new ErpException(SalesErrors.InvalidOrder);
        await EnsureCustomerActiveAsync(input.CustomerId, ct);
        var order = new SalesOrder
        {
            OrderNo = input.OrderNo.Trim(),
            CustomerId = input.CustomerId,
            OrderedOn = input.OrderedOn,
            CurrencyCode = input.CurrencyCode,
            Status = "DRAFT",
            CreatedBy = employee,
        };
        db.SalesOrders.Add(order);
        await db.SaveChangesAsync(ct);
        return Header(order);
    }

    public async Task<OrderLineView> HandleAsync(AddOrderLine command, CancellationToken ct)
    {
        var order = await LockAsync(command.OrderId, ct);
        SalesErrors.Ensure(SalesOrderRules.CheckEdit(StatusOf(order)));
        await CheckItemAsync(order, null, command.Input, ct);
        var last = await db.SalesOrderLines.Where(line => line.OrderId == order.OrderId)
            .MaxAsync(line => (int?)line.LineNo, ct);
        var line = new SalesOrderLine { OrderId = order.OrderId, LineNo = (last ?? 0) + 1 };
        Apply(line, command.Input);
        db.SalesOrderLines.Add(line);
        await db.SaveChangesAsync(ct);
        return View(line);
    }

    public async Task<OrderLineView> HandleAsync(EditOrderLine command, CancellationToken ct)
    {
        var order = await LockAsync(command.OrderId, ct);
        SalesErrors.Ensure(SalesOrderRules.CheckEdit(StatusOf(order)));
        var line = await LineAsync(command.OrderId, command.OrderLineId, ct);
        await CheckItemAsync(order, line.OrderId, command.Input, ct);
        var input = command.Input;
        // ItemId participates in EF alternate keys for posted documents. Use a scoped
        // update instead of mutating an EF key; PostgreSQL still validates references.
        await db.SalesOrderLines.Where(row => row.OrderId == order.OrderId && row.OrderLineId == line.OrderLineId)
            .ExecuteUpdateAsync(update => update
                .SetProperty(row => row.ItemId, input.ItemId)
                .SetProperty(row => row.Quantity, input.Quantity)
                .SetProperty(row => row.UnitPrice, input.UnitPrice!.Value)
                .SetProperty(row => row.TaxRate, input.TaxRate!.Value), ct);
        return new(line.OrderLineId, line.OrderId, line.LineNo, input.ItemId, input.Quantity, input.UnitPrice!.Value, input.TaxRate!.Value);
    }

    public async Task<OrderLineView> HandleAsync(RemoveOrderLine command, CancellationToken ct)
    {
        var order = await LockAsync(command.OrderId, ct);
        SalesErrors.Ensure(SalesOrderRules.CheckEdit(StatusOf(order)));
        var line = await LineAsync(command.OrderId, command.OrderLineId, ct);
        SalesErrors.Ensure(SalesOrderRules.CheckLineRemoval(StatusOf(order), order.OrderId, line.OrderId));
        var view = View(line);
        db.SalesOrderLines.Remove(line);
        await db.SaveChangesAsync(ct);
        return view;
    }

    public async Task<OrderHeader> HandleAsync(ConfirmOrder command, CancellationToken ct)
    {
        var order = await LockAsync(command.OrderId, ct);
        var hasLines = await db.SalesOrderLines.AnyAsync(line => line.OrderId == order.OrderId, ct);
        SalesErrors.Ensure(SalesOrderRules.CheckConfirmation(StatusOf(order), hasLines));
        // A customer can be retired while an order is still a draft (CORE-3).
        await EnsureCustomerActiveAsync(order.CustomerId, ct);
        // Items may have been deactivated while the document was a draft. Lock referenced
        // items in a stable order so the flags can't change between this check and commit.
        var itemIds = await db.SalesOrderLines.Where(line => line.OrderId == order.OrderId)
            .Select(line => line.ItemId).Distinct().OrderBy(id => id).ToListAsync(ct);
        foreach (var itemId in itemIds)
            await CheckFlagsAsync(order, order.OrderId, itemId, ct);
        order.Status = "CONFIRMED";
        await db.SaveChangesAsync(ct);
        return Header(order);
    }

    public async Task<OrderHeader> HandleAsync(CancelOrder command, CancellationToken ct)
    {
        // Shipment completion takes this same lock. Manufacturing validates new Sales links under FOR SHARE.
        var order = await LockAsync(command.OrderId, ct);
        var (error, planNo) = await OrderQueries.FindCancellationBlockAsync(db, productionOrders, order.OrderId, order.Status, ct);
        if (error is not null)
            throw new ErpException(error, planNo is null ? [] : [planNo]);
        order.Status = "CANCELLED";
        await db.SaveChangesAsync(ct);
        return Header(order);
    }

    private async Task<int> PostDocumentShipmentAsync(
        SalesOrder order, ShipmentDocumentView document, CompleteShipmentInput input, CancellationToken ct)
    {
        if (order.Status != "CONFIRMED")
            throw new ErpException(SalesErrors.ShipmentOrderNotConfirmed);
        // Keep historical shipments disabled until historical balances and order-date limits are verified together.
        if (input.ShippedOn < order.OrderedOn
            || input.ShippedOn != DateOnly.FromDateTime(time.GetLocalNow().DateTime))
            throw new ErpException(SalesErrors.ShipmentDate);
        var line = await LineAsync(order.OrderId, document.OrderLineId, ct);
        if (input.Quantity <= 0 || decimal.Round(input.Quantity, 3) != input.Quantity)
            throw new ErpException(SalesErrors.InvalidPrecision);
        if (input.Quantity > line.Quantity - line.ShippedQuantity)
            throw new ErpException(SalesErrors.ShipmentOverOrder);
        var ids = await stock.PostAsync(
            [new(StockMovementType.SaleIssue, document.LocationId, line.ItemId, input.Quantity, input.ShippedOn)], ct);
        // Atomic increment on the current database value; a late limit failure rolls back the shared stock posting.
        var updated = await db.SalesOrderLines.Where(row => row.OrderId == order.OrderId
                && row.OrderLineId == line.OrderLineId && row.ShippedQuantity + input.Quantity <= row.Quantity)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.ShippedQuantity, row => row.ShippedQuantity + input.Quantity), ct);
        if (updated != 1)
            throw new ErpException(SalesErrors.ShipmentOverOrder);
        var shipment = new Shipment
        {
            OrderLineId = line.OrderLineId,
            ItemId = line.ItemId,
            LocationId = document.LocationId,
            Quantity = input.Quantity,
            MovementId = ids.Single(),
            MovementType = "SALE_ISSUE",
        };
        db.Shipments.Add(shipment);
        await db.SaveChangesAsync(ct);
        // SAL-16: checks and locks the named units, and refuses serial numbers for an item that has none.
        await itemUnits.MarkShippedAsync(shipment.ShipmentId, line.ItemId, input.SerialNumbers ?? [], ct);
        return shipment.ShipmentId;
    }

    public async Task<ShipmentDocumentView> HandleAsync(PrepareShipment command, CancellationToken ct)
    {
        var order = await LockAsync(command.OrderId, ct);
        var input = command.Input;
        if (order.Status != "CONFIRMED")
            throw new ErpException(SalesErrors.ShipmentOrderNotConfirmed);
        var line = await LineAsync(order.OrderId, input.OrderLineId, ct);
        if (input.Quantity <= 0 || decimal.Round(input.Quantity, 3) != input.Quantity)
            throw new ErpException(SalesErrors.InvalidPrecision);
        // CORE-6: half a table can't leave, so it can't be prepared either; completing it would be refused for good.
        await rules.EnsureWholeQuantitiesAsync([new ItemQuantity(line.ItemId, input.Quantity)], ct);
        if (input.Quantity > line.Quantity - line.ShippedQuantity)
            throw new ErpException(SalesErrors.ShipmentOverOrder);
        if (!await shipmentEligibility.CanCompleteAsync(input.ResponsibleEmployeeId, ct))
            throw new ErpException(SalesErrors.ShipmentAssigneeIneligible);
        if (!await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS (SELECT 1 FROM inventory.stock_location
                    WHERE location_id={input.LocationId} AND is_active) AS "Value"
                """).SingleAsync(ct))
            throw new ErpException(SalesErrors.ShipmentPreparationInvalid);

        var ids = await db.Database.SqlQuery<int>($"""
            INSERT INTO sales.shipment_document
                (order_id, order_line_id, item_id, location_id, prepared_quantity, created_by, responsible_employee_id)
            VALUES ({order.OrderId}, {line.OrderLineId}, {line.ItemId}, {input.LocationId}, {input.Quantity},
                {user.EmployeeId}, {input.ResponsibleEmployeeId})
            RETURNING document_id AS "Value"
            """).ToListAsync(ct);
        return await shipmentDocuments.GetAsync(order.OrderId, ids.Single(), ct);
    }

    public async Task<ShipmentDocumentView> HandleAsync(CompleteShipment command, CancellationToken ct)
    {
        var order = await LockAsync(command.OrderId, ct);
        var document = await shipmentDocuments.GetAsync(order.OrderId, command.DocumentId, ct);
        if (user.EmployeeId != document.ResponsibleEmployeeId)
            throw new ErpException(SalesErrors.ShipmentResponsibleOnly);
        if (document.ShipmentId != null)
            throw new ErpException(SalesErrors.ShipmentAlreadyCompleted);
        if (command.Input.Quantity > document.PreparedQuantity)
            throw new ErpException(SalesErrors.ShipmentOverOrder);

        if (!await shipmentEligibility.CanCompleteAsync(user.EmployeeId, ct))
            throw new ErpException(SalesErrors.ShipmentAssigneeIneligible);

        var shipmentId = await PostDocumentShipmentAsync(order, document, command.Input, ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE sales.shipment_document SET shipment_id={shipmentId}, actual_quantity={command.Input.Quantity},
                completed_by={user.EmployeeId}, completed_on={command.Input.ShippedOn}
            WHERE document_id={document.DocumentId}
            """, ct);
        return await shipmentDocuments.GetAsync(order.OrderId, document.DocumentId, ct);
    }

    public async Task<ShipmentDocumentView> HandleAsync(ReassignShipment command, CancellationToken ct)
    {
        var order = await LockAsync(command.OrderId, ct);
        var document = await shipmentDocuments.GetAsync(order.OrderId, command.DocumentId, ct);
        var actor = user.EmployeeId;
        if (actor != document.CreatedBy && !user.IsInRole(ErpRoles.Admin))
            throw new ErpException(SalesErrors.ShipmentReassignmentForbidden);
        if (document.ShipmentId != null)
            throw new ErpException(SalesErrors.ShipmentAlreadyCompleted);
        var assignee = command.Input.ResponsibleEmployeeId;
        if (!await shipmentEligibility.CanCompleteAsync(assignee, ct))
            throw new ErpException(SalesErrors.ShipmentAssigneeIneligible);
        if (assignee == document.ResponsibleEmployeeId)
            return document;

        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO sales.shipment_document_reassignment
                (document_id, previous_employee_id, new_employee_id, changed_by)
            VALUES ({document.DocumentId}, {document.ResponsibleEmployeeId}, {assignee}, {actor});
            UPDATE sales.shipment_document SET responsible_employee_id={assignee}
            WHERE document_id={document.DocumentId};
            """, ct);
        return await shipmentDocuments.GetAsync(order.OrderId, document.DocumentId, ct);
    }

    private async Task<SalesOrder> LockAsync(int id, CancellationToken ct)
    {
        _ = user.EmployeeId;
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.sales_order WHERE order_id = {id} FOR NO KEY UPDATE", ct);
        return await db.SalesOrders.SingleOrDefaultAsync(order => order.OrderId == id, ct)
            ?? throw new ErpException(SalesErrors.OrderNotFound);
    }

    private async Task<SalesOrderLine> LineAsync(int id, int lineId, CancellationToken ct) =>
        await db.SalesOrderLines.SingleOrDefaultAsync(line => line.OrderId == id && line.OrderLineId == lineId, ct)
            ?? throw new ErpException(SalesErrors.LineNotFound);

    private async Task EnsureCustomerActiveAsync(int customerId, CancellationToken ct)
    {
        // Customer deactivation takes FOR NO KEY UPDATE. Keep the customer active through this commit (CORE-3).
        var states = await db.Database.SqlQuery<bool>($"""
            SELECT is_active AS "Value" FROM core.customer
            WHERE customer_id = {customerId} FOR SHARE
            """).ToListAsync(ct);
        if (states.Count == 0)
            throw new ErpException(SalesErrors.CustomerNotFound);
        if (!states[0])
            throw new ErpException(SalesErrors.CustomerInactive);
    }

    private async Task CheckItemAsync(SalesOrder order, int? lineOrderId, OrderLineInput input, CancellationToken ct)
    {
        if (decimal.Round(input.Quantity, 3) != input.Quantity
            || decimal.Round(input.UnitPrice!.Value, 2) != input.UnitPrice!.Value
            || decimal.Round(input.TaxRate!.Value, 2) != input.TaxRate!.Value)
            throw new ErpException(SalesErrors.InvalidPrecision);
        await CheckFlagsAsync(order, lineOrderId, input.ItemId, ct);
        await rules.EnsureWholeQuantitiesAsync([new ItemQuantity(input.ItemId, input.Quantity)], ct); // CORE-6
    }

    private async Task CheckFlagsAsync(SalesOrder order, int? lineOrderId, int itemId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM core.item WHERE item_id = {itemId} FOR SHARE", ct);
        var flags = await db.Items.AsNoTracking().Where(item => item.ItemId == itemId)
            .Select(item => new { item.IsActive, item.IsSellable }).SingleOrDefaultAsync(ct)
            ?? throw new ErpException(SalesErrors.ItemNotFound);
        SalesErrors.Ensure(SalesOrderRules.CheckLineChange(StatusOf(order), order.OrderId, lineOrderId, flags.IsActive, flags.IsSellable));
    }

    private static SalesOrderRules.Status StatusOf(SalesOrder order) => order.Status switch
    {
        "DRAFT" => SalesOrderRules.Status.Draft,
        "CONFIRMED" => SalesOrderRules.Status.Confirmed,
        "CANCELLED" => SalesOrderRules.Status.Cancelled,
        _ => throw new InvalidOperationException("Unknown sales order status."),
    };

    private static void Apply(SalesOrderLine line, OrderLineInput input)
    {
        line.ItemId = input.ItemId;
        line.Quantity = input.Quantity;
        line.UnitPrice = input.UnitPrice!.Value;
        line.TaxRate = input.TaxRate!.Value;
    }

    private static OrderHeader Header(SalesOrder order) =>
        new(order.OrderId, order.OrderNo, order.CustomerId, order.OrderedOn, order.CurrencyCode, order.Status);

    private static OrderLineView View(SalesOrderLine line) =>
        new(line.OrderLineId, line.OrderId, line.LineNo, line.ItemId, line.Quantity, line.UnitPrice, line.TaxRate);
}
