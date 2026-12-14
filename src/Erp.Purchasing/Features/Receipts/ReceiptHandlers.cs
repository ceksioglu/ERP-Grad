using System.Globalization;
using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Purchasing.Features.Common;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Receipts;

internal sealed class ReceiptHandlers(
    PurchasingDbContext db, ICurrentUser user, TimeProvider time, IPostingRules rules, IStockPosting stock, IEmployeeStatus employees,
    ReceiptQueries queries)
    : ICommandHandler<PostGoodsReceipt, ReceiptDetails>
{
    public async Task<ReceiptDetails> HandleAsync(PostGoodsReceipt command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        // Lock the order first: receipts on the same order take turns (backend-rules.md rule 2).
        var order = await db.PurchaseOrders
            .FromSql($"SELECT * FROM purchasing.purchase_order WHERE order_id = {command.OrderId} FOR NO KEY UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.OrderNotFound, command.OrderId);
        if (order.Status is not ("APPROVED" or "SENT"))
        {
            throw new ErpException(PurchasingErrors.OrderNotOpen, order.OrderNo, order.Status); // PUR-5
        }
        var receivedOn = request.ReceivedOn ?? DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        rules.EnsureNotInFuture(receivedOn); // CORE-7
        if (receivedOn < order.OrderedOn)
        {
            throw new ErpException(PurchasingErrors.ReceiptBeforeOrderDate, Day(receivedOn), Day(order.OrderedOn)); // PUR-5
        }

        // CORE-2: the inspector named on the receipt is an active employee too, not only the caller.
        if (request.InspectedBy is { } inspector && inspector != user.EmployeeId && !await employees.IsActiveAsync(inspector, cancellationToken))
        {
            throw new ErpException(PurchasingErrors.InspectorNotActive, inspector);
        }

        var orderLines = await db.PurchaseOrderLines.AsNoTracking()
            .Where(l => l.OrderId == order.OrderId)
            .ToDictionaryAsync(l => l.OrderLineId, cancellationToken);
        var lines = request.Lines!;
        foreach (var line in lines)
        {
            if (!orderLines.ContainsKey(line.OrderLineId!.Value))
            {
                throw new ErpException(PurchasingErrors.ReceiptLineNotOnOrder, line.OrderLineId, order.OrderNo);
            }
            if (lines.Count(other => other.OrderLineId == line.OrderLineId) > 1)
            {
                throw new ErpException(PurchasingErrors.ReceiptLineRepeated, line.OrderLineId);
            }
            if (line.AcceptedQuantity + line.RejectedQuantity <= 0)
            {
                throw new ErpException(PurchasingErrors.ReceiptLineEmpty); // PUR-6
            }
            if (line.RejectedQuantity > 0 && string.IsNullOrWhiteSpace(line.RejectionReason))
            {
                throw new ErpException(PurchasingErrors.RejectionReasonRequired); // PUR-6
            }
        }
        await db.EnsurePurchasableAsync(lines.Select(l => orderLines[l.OrderLineId!.Value].ItemId), cancellationToken); // PUR-1
        await rules.EnsureWholeQuantitiesAsync(
            [.. lines.SelectMany(l => new[]
            {
                new ItemQuantity(orderLines[l.OrderLineId!.Value].ItemId, l.AcceptedQuantity),
                new ItemQuantity(orderLines[l.OrderLineId!.Value].ItemId, l.RejectedQuantity),
            })],
            cancellationToken); // CORE-6

        // PUR-7: accepted goods add to the line's received quantity, in SQL, never above the ordered quantity.
        foreach (var line in lines.Where(l => l.AcceptedQuantity > 0))
        {
            var orderLine = orderLines[line.OrderLineId!.Value];
            var updated = await db.PurchaseOrderLines
                .Where(l => l.OrderLineId == orderLine.OrderLineId && l.ReceivedQuantity + line.AcceptedQuantity <= l.Quantity)
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.ReceivedQuantity, l => l.ReceivedQuantity + line.AcceptedQuantity), cancellationToken);
            if (updated != 1)
            {
                throw new ErpException(PurchasingErrors.ReceiptExceedsOrdered);
            }
        }

        // PUR-8: one RECEIPT movement per line with accepted goods, for the accepted quantity only.
        var accepted = lines.Where(l => l.AcceptedQuantity > 0).ToList();
        var movementIds = accepted.Count == 0 ? [] : await stock.PostAsync(
            [.. accepted.Select(l => new StockMovementRequest(
                StockMovementType.Receipt, request.LocationId!.Value, orderLines[l.OrderLineId!.Value].ItemId, l.AcceptedQuantity, receivedOn))],
            cancellationToken);
        var movementOf = accepted.Select((line, index) => (line.OrderLineId!.Value, movementIds[index])).ToDictionary();

        var receipt = new GoodsReceipt
        {
            ReceiptNo = await db.NextNumberAsync(NumberSeries.Receipt, receivedOn, cancellationToken),
            OrderId = order.OrderId,
            LocationId = request.LocationId!.Value,
            DeliveryNoteNo = request.DeliveryNoteNo!.Trim(),
            ReceivedOn = receivedOn,
            ReceivedBy = user.EmployeeId,
            InspectedBy = request.InspectedBy ?? user.EmployeeId,
            Notes = request.Notes,
        };
        var lineNo = 0;
        foreach (var line in lines)
        {
            var orderLine = orderLines[line.OrderLineId!.Value];
            receipt.GoodsReceiptLines.Add(new GoodsReceiptLine
            {
                LineNo = ++lineNo,
                OrderId = order.OrderId,
                OrderLineId = orderLine.OrderLineId,
                ItemId = orderLine.ItemId,
                LocationId = receipt.LocationId,
                AcceptedQuantity = line.AcceptedQuantity,
                RejectedQuantity = line.RejectedQuantity,
                RejectionReason = line.RejectedQuantity > 0 ? line.RejectionReason!.Trim() : null,
                MovementId = movementOf.TryGetValue(orderLine.OrderLineId, out var movementId) ? movementId : null,
                MovementType = "RECEIPT",
            });
        }
        db.GoodsReceipts.Add(receipt);
        await db.SaveChangesAsync(cancellationToken);

        // Everything ordered has arrived: the order is done.
        var open = await db.PurchaseOrderLines.AnyAsync(l => l.OrderId == order.OrderId && l.ReceivedQuantity < l.Quantity, cancellationToken);
        if (!open)
        {
            order.Status = "CLOSED";
            await db.SaveChangesAsync(cancellationToken);
        }
        return await queries.GetAsync(receipt.ReceiptId, cancellationToken);
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
