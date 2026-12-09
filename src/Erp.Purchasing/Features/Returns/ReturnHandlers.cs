using System.Globalization;
using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Returns;

internal sealed class ReturnHandlers(PurchasingDbContext db, TimeProvider time, IPostingRules rules, IStockPosting stock, ReturnQueries queries)
    : ICommandHandler<ReturnGoods, ReturnDetails>
{
    public async Task<ReturnDetails> HandleAsync(ReturnGoods command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        var line = await db.GoodsReceiptLines.AsNoTracking()
            .Where(l => l.ReceiptLineId == command.ReceiptLineId && l.ReceiptId == command.ReceiptId)
            .Select(l => new { l.ReceiptLineId, l.OrderId, l.OrderLineId, l.ItemId, l.LocationId, l.GoodsReceipt.ReceivedOn })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.ReceiptLineNotFound, command.ReceiptLineId);
        // Lock the order, as receipts do: its received quantities may change below.
        var order = await db.PurchaseOrders
            .FromSql($"SELECT * FROM purchasing.purchase_order WHERE order_id = {line.OrderId} FOR NO KEY UPDATE")
            .SingleAsync(cancellationToken);

        var returnedOn = request.ReturnedOn ?? DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        rules.EnsureNotInFuture(returnedOn);
        if (returnedOn < line.ReceivedOn)
        {
            throw new ErpException(PurchasingErrors.ReturnBeforeReceipt, Day(returnedOn), Day(line.ReceivedOn));
        }

        // PUR-18: only accepted goods go back, up to what's left of them; the running total changes in SQL.
        var updated = await db.GoodsReceiptLines
            .Where(l => l.ReceiptLineId == line.ReceiptLineId && l.ReturnedQuantity + request.Quantity <= l.AcceptedQuantity)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.ReturnedQuantity, l => l.ReturnedQuantity + request.Quantity), cancellationToken);
        if (updated != 1)
        {
            var left = await db.GoodsReceiptLines.Where(l => l.ReceiptLineId == line.ReceiptLineId)
                .Select(l => new { l.AcceptedQuantity, Left = l.AcceptedQuantity - l.ReturnedQuantity }).SingleAsync(cancellationToken);
            throw left.AcceptedQuantity == 0
                ? new ErpException(PurchasingErrors.ReturnNothingAccepted, line.ReceiptLineId)
                : new ErpException(PurchasingErrors.ReturnExceedsAccepted, line.ReceiptLineId, left.Left.ToString(CultureInfo.InvariantCulture));
        }

        // The goods leave stock where they came in. 409 insufficient_stock if they're no longer there.
        var movementId = (await stock.PostAsync(
            [new StockMovementRequest(StockMovementType.PurchaseReturn, line.LocationId, line.ItemId, request.Quantity, returnedOn, request.Reason)],
            cancellationToken))[0];

        if (request.ReplacementExpected)
        {
            // The supplier owes the goods again: they can be received on the order once more.
            await db.PurchaseOrderLines.Where(l => l.OrderLineId == line.OrderLineId)
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.ReceivedQuantity, l => l.ReceivedQuantity - request.Quantity), cancellationToken);
            if (order.Status == "CLOSED")
            {
                order.Status = "SENT";
            }
        }

        var purchaseReturn = new PurchaseReturn
        {
            OrderId = line.OrderId,
            ReceiptLineId = line.ReceiptLineId,
            ItemId = line.ItemId,
            LocationId = line.LocationId,
            Quantity = request.Quantity,
            MovementId = movementId,
            MovementType = "PURCHASE_RETURN",
            Reason = request.Reason!.Trim(),
        };
        db.PurchaseReturns.Add(purchaseReturn);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(purchaseReturn.ReturnId, cancellationToken);
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
