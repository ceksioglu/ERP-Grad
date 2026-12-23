using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Purchasing.Features.Common;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Orders;

internal sealed class OrderHandlers(PurchasingDbContext db, ICurrentUser user, TimeProvider time, IPostingRules rules, OrderQueries queries)
    : ICommandHandler<CreateOrder, OrderDetails>,
      ICommandHandler<CreateOrderFromRequisition, OrderDetails>,
      ICommandHandler<AddOrderLine, OrderDetails>,
      ICommandHandler<ChangeOrderLine, OrderDetails>,
      ICommandHandler<RemoveOrderLine, OrderDetails>,
      ICommandHandler<ChangeOrderStatus, OrderDetails>
{
    private const string DefaultCurrency = "TRY";
    private const int DefaultPaymentTermsDays = 30;

    public async Task<OrderDetails> HandleAsync(CreateOrder command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        var orderedOn = request.OrderedOn ?? Today();
        // Requisitions before the order number, as CreateOrderFromRequisition does, so the two never wait on each other.
        await LockRequisitionsAsync(request.Lines ?? [], cancellationToken);
        var order = await NewOrderAsync(request.SupplierId!.Value, orderedOn, request.ExpectedOn!.Value, request.CurrencyCode,
            request.PaymentTermsDays, request.ShippingAddress, request.Notes, cancellationToken);
        await AddLinesAsync(order, 0, request.Lines ?? [], cancellationToken);
        return await queries.GetAsync(order.OrderId, cancellationToken);
    }

    public async Task<OrderDetails> HandleAsync(CreateOrderFromRequisition command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        var requisition = await db.PurchaseRequisitions
            .FromSql($"SELECT * FROM purchasing.purchase_requisition WHERE requisition_id = {command.RequisitionId} FOR NO KEY UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.RequisitionNotFound, command.RequisitionId);
        // CLOSED too: a line whose order was cancelled can be ordered again.
        if (requisition.Status is not ("APPROVED" or "CLOSED"))
        {
            throw new ErpException(PurchasingErrors.RequisitionNotApproved, requisition.RequisitionNo, requisition.Status);
        }
        // Lines a buyer already put on an order by hand are left out.
        var lines = await db.PurchaseRequisitionLines.AsNoTracking()
            .Where(l => l.RequisitionId == requisition.RequisitionId
                && !l.PurchaseOrderLines.Any(o => o.Order.Status != "CANCELLED"))
            .OrderBy(l => l.LineNo)
            .Select(l => new OrderLineRequest(l.ItemId, l.Quantity, null, l.RequisitionLineId))
            .ToListAsync(cancellationToken);
        if (lines.Count == 0)
        {
            throw new ErpException(PurchasingErrors.RequisitionNothingLeftToOrder, requisition.RequisitionNo);
        }
        if (request.Lines is { } chosen)
        {
            lines = await ChosenLinesAsync(requisition, chosen, cancellationToken);
        }
        var orderedOn = Today();
        var expectedOn = request.ExpectedOn ?? (requisition.RequiredBy > orderedOn ? requisition.RequiredBy : orderedOn);
        var order = await NewOrderAsync(request.SupplierId!.Value, orderedOn, expectedOn, request.CurrencyCode,
            request.PaymentTermsDays, request.ShippingAddress, $"From requisition {requisition.RequisitionNo}", cancellationToken);
        await AddLinesAsync(order, 0, lines, cancellationToken); // closes the requisition once every line is ordered
        return await queries.GetAsync(order.OrderId, cancellationToken);
    }

    /// <summary>
    /// The requisition's lines chosen for this supplier, each for its whole quantity. A line already on an order is
    /// refused when it's added (requisition_line_already_ordered), so it isn't left out without a word here.
    /// </summary>
    private async Task<List<OrderLineRequest>> ChosenLinesAsync(
        PurchaseRequisition requisition, IReadOnlyList<RequisitionLineToOrder> chosen, CancellationToken cancellationToken)
    {
        var lines = await db.PurchaseRequisitionLines.AsNoTracking()
            .Where(l => l.RequisitionId == requisition.RequisitionId)
            .ToDictionaryAsync(l => l.RequisitionLineId, cancellationToken);
        return [.. chosen.Select(choice => lines.TryGetValue(choice.RequisitionLineId!.Value, out var line)
            ? new OrderLineRequest(line.ItemId, line.Quantity, choice.UnitPrice, line.RequisitionLineId)
            : throw new ErpException(PurchasingErrors.RequisitionLineNotFound, choice.RequisitionLineId.Value))];
    }

    public async Task<OrderDetails> HandleAsync(AddOrderLine command, CancellationToken cancellationToken)
    {
        var order = await LockAsync(command.OrderId, cancellationToken);
        EnsureDraft(order);
        var last = await db.PurchaseOrderLines.Where(l => l.OrderId == order.OrderId).MaxAsync(l => (int?)l.LineNo, cancellationToken);
        await AddLinesAsync(order, last ?? 0, [command.Line], cancellationToken);
        return await queries.GetAsync(order.OrderId, cancellationToken);
    }

    public async Task<OrderDetails> HandleAsync(ChangeOrderLine command, CancellationToken cancellationToken)
    {
        var order = await LockAsync(command.OrderId, cancellationToken);
        EnsureDraft(order); // PUR-17: only drafts change
        Money.EnsureCents(command.Change.UnitPrice!.Value);
        var line = await LineAsync(order, command.OrderLineId, cancellationToken);
        await rules.EnsureWholeQuantitiesAsync([new ItemQuantity(line.ItemId, command.Change.Quantity)], cancellationToken);
        line.Quantity = command.Change.Quantity;
        line.UnitPrice = command.Change.UnitPrice.Value;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(order.OrderId, cancellationToken);
    }

    public async Task<OrderDetails> HandleAsync(RemoveOrderLine command, CancellationToken cancellationToken)
    {
        var order = await LockAsync(command.OrderId, cancellationToken);
        EnsureDraft(order);
        var line = await LineAsync(order, command.OrderLineId, cancellationToken);
        db.PurchaseOrderLines.Remove(line);
        await db.SaveChangesAsync(cancellationToken);
        if (line.RequisitionLineId is { } requisitionLineId)
        {
            await ReopenRequisitionsAsync([requisitionLineId], cancellationToken);
        }
        return await queries.GetAsync(order.OrderId, cancellationToken);
    }

    public async Task<OrderDetails> HandleAsync(ChangeOrderStatus command, CancellationToken cancellationToken)
    {
        var order = await LockAsync(command.OrderId, cancellationToken);
        switch (command.Action)
        {
            case OrderAction.Approve:
                EnsureDraft(order);
                var itemIds = await db.PurchaseOrderLines.Where(l => l.OrderId == order.OrderId).Select(l => l.ItemId).ToListAsync(cancellationToken);
                if (itemIds.Count == 0)
                {
                    throw new ErpException(PurchasingErrors.OrderEmpty, order.OrderNo);
                }
                await db.ActiveSupplierAsync(order.SupplierId, cancellationToken); // CORE-3, in case it changed since the draft
                await db.EnsurePurchasableAsync(itemIds, cancellationToken); // PUR-1
                order.Status = "APPROVED";
                order.ApprovedBy = user.EmployeeId; // PUR-3
                break;
            case OrderAction.Send:
                if (order.Status != "APPROVED")
                {
                    throw new ErpException(PurchasingErrors.OrderNotApproved, order.OrderNo, order.Status);
                }
                order.Status = "SENT";
                break;
            case OrderAction.Cancel:
                if (order.Status is not ("DRAFT" or "APPROVED" or "SENT"))
                {
                    throw new ErpException(PurchasingErrors.OrderCannotBeCancelled, order.OrderNo, order.Status);
                }
                if (await db.GoodsReceipts.AnyAsync(r => r.OrderId == order.OrderId, cancellationToken))
                {
                    throw new ErpException(PurchasingErrors.OrderHasReceipts, order.OrderNo);
                }
                if (await db.SupplierInvoices.AnyAsync(i => i.OrderId == order.OrderId && i.Status != "CANCELLED", cancellationToken))
                {
                    throw new ErpException(PurchasingErrors.OrderHasInvoices, order.OrderNo); // an invoice can arrive before the goods
                }
                order.Status = "CANCELLED";
                await db.SaveChangesAsync(cancellationToken);
                await ReopenRequisitionsAsync(await db.PurchaseOrderLines.AsNoTracking()
                    .Where(l => l.OrderId == order.OrderId && l.RequisitionLineId != null)
                    .Select(l => l.RequisitionLineId!.Value)
                    .ToListAsync(cancellationToken), cancellationToken);
                break;
            case OrderAction.Close:
                if (order.Status is not ("APPROVED" or "SENT"))
                {
                    throw new ErpException(PurchasingErrors.OrderCannotBeClosed, order.OrderNo, order.Status);
                }
                order.Status = "CLOSED";
                break;
        }
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(order.OrderId, cancellationToken);
    }

    private DateOnly Today() => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    /// <summary>
    /// Locks the requisitions the lines order from, in id order. Every handler that orders requisition lines takes
    /// these locks before the order number series; in any other order, two of them can deadlock.
    /// </summary>
    private async Task LockRequisitionsAsync(IReadOnlyList<OrderLineRequest> lines, CancellationToken cancellationToken)
    {
        var requisitionLineIds = lines.Where(l => l.RequisitionLineId is not null).Select(l => l.RequisitionLineId!.Value).Distinct().ToList();
        if (requisitionLineIds.Count == 0)
        {
            return;
        }
        await db.Database.ExecuteSqlAsync(
            $"""
            SELECT 1 FROM purchasing.purchase_requisition
            WHERE requisition_id IN (SELECT requisition_id FROM purchasing.purchase_requisition_line WHERE requisition_line_id = ANY({requisitionLineIds}))
            ORDER BY requisition_id FOR NO KEY UPDATE
            """, cancellationToken);
    }

    private async Task<PurchaseOrder> NewOrderAsync(
        int supplierId, DateOnly orderedOn, DateOnly expectedOn, string? currencyCode, int? paymentTermsDays,
        string? shippingAddress, string? notes, CancellationToken cancellationToken)
    {
        rules.EnsureNotInFuture(orderedOn);
        if (expectedOn < orderedOn)
        {
            throw new ErpException(PurchasingErrors.OrderDatesInvalid);
        }
        var supplier = await db.ActiveSupplierAsync(supplierId, cancellationToken); // CORE-3
        var order = new PurchaseOrder
        {
            OrderNo = await db.NextNumberAsync(NumberSeries.Order, orderedOn, cancellationToken),
            SupplierId = supplier.SupplierId,
            OrderedOn = orderedOn,
            ExpectedOn = expectedOn,
            PaymentTermsDays = paymentTermsDays ?? supplier.PaymentTermsDays ?? DefaultPaymentTermsDays,
            CurrencyCode = currencyCode ?? DefaultCurrency,
            Status = "DRAFT",
            CreatedBy = user.EmployeeId,
            ShippingAddress = shippingAddress,
            Notes = notes,
        };
        db.PurchaseOrders.Add(order);
        await db.SaveChangesAsync(cancellationToken);
        return order;
    }

    private async Task AddLinesAsync(PurchaseOrder order, int lastLineNo, IReadOnlyList<OrderLineRequest> lines, CancellationToken cancellationToken)
    {
        Money.EnsureCents([.. lines.Select(line => line.UnitPrice).OfType<decimal>()]);
        var resolved = new List<(OrderLineRequest Line, int ItemId)>();
        foreach (var line in lines)
        {
            if (line.RequisitionLineId is { } repeated && lines.Count(other => other.RequisitionLineId == repeated) > 1)
            {
                throw new ErpException(PurchasingErrors.OrderRequisitionLineRepeated, repeated);
            }
            resolved.Add((line, await ItemOfAsync(line, cancellationToken)));
        }
        await db.EnsurePurchasableAsync(resolved.Select(r => r.ItemId), cancellationToken); // PUR-1
        await rules.EnsureWholeQuantitiesAsync([.. resolved.Select(r => new ItemQuantity(r.ItemId, r.Line.Quantity))], cancellationToken); // CORE-6
        var lineNo = lastLineNo;
        foreach (var (line, itemId) in resolved)
        {
            db.PurchaseOrderLines.Add(new PurchaseOrderLine
            {
                OrderId = order.OrderId,
                LineNo = ++lineNo,
                RequisitionLineId = line.RequisitionLineId,
                ItemId = itemId, // the order_matches_requisition foreign key holds it to the requisition's item (PUR-2)
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice ?? await ListPriceAsync(order, itemId, cancellationToken),
            });
        }
        await db.SaveChangesAsync(cancellationToken);

        // A requisition is CLOSED once every one of its lines is on an order that isn't cancelled, however it got there.
        var requisitionLineIds = resolved.Where(r => r.Line.RequisitionLineId is not null).Select(r => r.Line.RequisitionLineId!.Value).ToList();
        if (requisitionLineIds.Count > 0)
        {
            await db.PurchaseRequisitions
                .Where(r => r.PurchaseRequisitionLines.Any(l => requisitionLineIds.Contains(l.RequisitionLineId))
                    && r.Status == "APPROVED"
                    && r.PurchaseRequisitionLines.All(l => l.PurchaseOrderLines.Any(o => o.Order.Status != "CANCELLED")))
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, "CLOSED"), cancellationToken);
        }
    }

    /// <summary>
    /// The other half of closing a requisition: once one of its lines is on no order that isn't cancelled (its order was
    /// cancelled or the line removed), a CLOSED requisition is APPROVED again, so its lines can be ordered. A requisition
    /// whose lines all still sit on a live order stays CLOSED.
    /// </summary>
    /// <remarks>
    /// The requisitions are locked first, in id order, as ordering their lines locks them. Without the lock, an order
    /// for another of the requisition's lines could close it at the same moment: this update would still read it as
    /// APPROVED and skip it, and once both commit it would stay CLOSED with this line on no live order. With the lock,
    /// this waits for that order to commit, and then sees the requisition CLOSED. The callers already hold the order,
    /// so the locks are taken order first, then requisition, the same as adding a line to an order.
    /// </remarks>
    private async Task ReopenRequisitionsAsync(IReadOnlyCollection<int> requisitionLineIds, CancellationToken cancellationToken)
    {
        if (requisitionLineIds.Count == 0)
        {
            return;
        }
        await db.Database.ExecuteSqlAsync(
            $"""
            SELECT 1 FROM purchasing.purchase_requisition
            WHERE requisition_id IN (SELECT requisition_id FROM purchasing.purchase_requisition_line WHERE requisition_line_id = ANY({requisitionLineIds.ToList()}))
            ORDER BY requisition_id FOR NO KEY UPDATE
            """, cancellationToken);
        await db.PurchaseRequisitions
            .Where(r => r.PurchaseRequisitionLines.Any(l => requisitionLineIds.Contains(l.RequisitionLineId))
                && r.Status == "CLOSED"
                && r.PurchaseRequisitionLines.Any(l => !l.PurchaseOrderLines.Any(o => o.Order.Status != "CANCELLED")))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, "APPROVED"), cancellationToken);
    }

    /// <summary>The line's item; for a requisition line, checks the requisition is approved and the item the same (PUR-2).</summary>
    private async Task<int> ItemOfAsync(OrderLineRequest line, CancellationToken cancellationToken)
    {
        if (line.RequisitionLineId is not { } requisitionLineId)
        {
            return line.ItemId ?? throw new ErpException(PurchasingErrors.ItemNotFound, "?");
        }
        var source = await db.PurchaseRequisitionLines.AsNoTracking()
            .Where(l => l.RequisitionLineId == requisitionLineId)
            .Select(l => new { l.ItemId, l.RequisitionId, l.Requisition.RequisitionNo, l.Requisition.Status })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.RequisitionLineNotFound, requisitionLineId);
        if (source.Status is not ("APPROVED" or "CLOSED"))
        {
            throw new ErpException(PurchasingErrors.RequisitionNotApproved, source.RequisitionNo, source.Status);
        }
        // Each requisition line is ordered once, unless its order was cancelled. Orders for the same requisition take
        // turns on its row, so two can't both pass this check.
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM purchasing.purchase_requisition WHERE requisition_id = {source.RequisitionId} FOR NO KEY UPDATE", cancellationToken);
        var orderedOn = await db.PurchaseOrderLines.AsNoTracking()
            .Where(l => l.RequisitionLineId == requisitionLineId && l.Order.Status != "CANCELLED")
            .Select(l => l.Order.OrderNo)
            .FirstOrDefaultAsync(cancellationToken);
        if (orderedOn is not null)
        {
            throw new ErpException(PurchasingErrors.RequisitionLineAlreadyOrdered, requisitionLineId, source.RequisitionNo, orderedOn);
        }
        if (line.ItemId is { } itemId && itemId != source.ItemId)
        {
            throw new ErpException(PurchasingErrors.OrderItemDiffersFromRequisition);
        }
        return source.ItemId;
    }

    private async Task<decimal> ListPriceAsync(PurchaseOrder order, int itemId, CancellationToken cancellationToken)
    {
        var price = await db.ItemSuppliers.AsNoTracking()
            .Where(p => p.ItemId == itemId && p.SupplierId == order.SupplierId && p.CurrencyCode == order.CurrencyCode)
            .Select(p => (decimal?)p.UnitPrice)
            .SingleOrDefaultAsync(cancellationToken);
        if (price is { } known)
        {
            return known;
        }
        var code = await db.Items.Where(i => i.ItemId == itemId).Select(i => i.ItemCode).SingleAsync(cancellationToken);
        throw new ErpException(PurchasingErrors.OrderPriceRequired, code);
    }

    private async Task<PurchaseOrder> LockAsync(int orderId, CancellationToken cancellationToken) =>
        await db.PurchaseOrders
            .FromSql($"SELECT * FROM purchasing.purchase_order WHERE order_id = {orderId} FOR NO KEY UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(PurchasingErrors.OrderNotFound, orderId);

    private async Task<PurchaseOrderLine> LineAsync(PurchaseOrder order, int orderLineId, CancellationToken cancellationToken) =>
        await db.PurchaseOrderLines.SingleOrDefaultAsync(l => l.OrderId == order.OrderId && l.OrderLineId == orderLineId, cancellationToken)
        ?? throw new ErpException(PurchasingErrors.OrderLineNotFound, orderLineId);

    private static void EnsureDraft(PurchaseOrder order)
    {
        if (order.Status != "DRAFT")
        {
            throw new ErpException(PurchasingErrors.OrderNotDraft, order.OrderNo, order.Status);
        }
    }
}
