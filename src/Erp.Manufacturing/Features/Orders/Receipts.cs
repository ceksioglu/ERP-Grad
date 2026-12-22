using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Manufacturing.Features.Plans;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Orders;

/// <param name="LocationId">Where the finished goods go.</param>
/// <param name="Quantity">How much is received, in the item's unit; whole for items counted in pieces (CORE-6).</param>
/// <param name="Date">The day it was received: not in the future (CORE-7), not before the order started and, from a completed order, not after it finished (MFG-16). Today if left out.</param>
/// <param name="SerialNumbers">For a serialized item, one unique serial number for each unit received (MFG-19); none otherwise.</param>
/// <param name="Notes">What the inspection found.</param>
public sealed record ReceiptRequest(
    [Required] int? LocationId,
    [Range(0.001, 999_999_999)] decimal Quantity,
    DateOnly? Date,
    IReadOnlyList<string>? SerialNumbers,
    [StringLength(2000)] string? Notes);

/// <summary>A receipt of finished goods, and how much of the order has been received with it.</summary>
/// <param name="ProductionReceiptId">The receipt.</param>
/// <param name="MovementId">Its stock movement.</param>
/// <param name="ReceivedQuantity">How much of the order has been received now.</param>
/// <param name="PlannedQuantity">How much the order makes.</param>
/// <param name="SerialNumbers">The units received, for a serialized item.</param>
public sealed record ReceiptPosted(int ProductionReceiptId, int MovementId, decimal ReceivedQuantity, decimal PlannedQuantity, IReadOnlyList<string> SerialNumbers);

/// <summary>Receives finished goods from a production order into stock (MFG-16 to MFG-19).</summary>
public sealed record ReceiveGoods(int ProductionOrderId, ReceiptRequest Receipt) : ICreateCommand<ReceiptPosted>;

/// <summary>
/// Receipts lock the order, like material issues and completing it, so an order's receipts take turns with them.
/// </summary>
internal sealed class ReceiptHandlers(ManufacturingDbContext db, IStockPosting stock, ICurrentUser user, TimeProvider time) :
    ICommandHandler<ReceiveGoods, ReceiptPosted>
{
    public async Task<ReceiptPosted> HandleAsync(ReceiveGoods command, CancellationToken cancellationToken)
    {
        var request = command.Receipt;
        var order = await db.LockOrderAsync(command.ProductionOrderId, cancellationToken);
        // MFG-16: from in-progress or completed orders, not before the order started. A completed order's goods were all made
        // by the day it finished, so a receipt recorded late is dated no later than that.
        if (order.Status is not (OrderStatus.InProgress or OrderStatus.Completed))
        {
            throw new ErpException(ManufacturingErrors.OrderNotStartedForReceipt, order.OrderNo);
        }
        // A closed plan gave back what its orders hadn't received (MFG-8), so they take no more. FOR SHARE: the plan
        // can't close until this receipt commits, so closing sees it.
        var plan = (await db.ProductionPlans
                .FromSql($"""
                    SELECT p.* FROM planning.production_plan p
                    JOIN planning.production_plan_line l ON l.production_plan_id = p.production_plan_id
                    WHERE l.production_plan_line_id = {order.ProductionPlanLineId}
                    FOR SHARE OF p
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken)).Single();
        if (plan.Status == PlanStatus.Closed)
        {
            throw new ErpException(ManufacturingErrors.PlanClosed, plan.PlanNo, order.OrderNo);
        }
        var receivedOn = request.Date ?? DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        if (receivedOn < order.ActualStartDate)
        {
            throw new ErpException(ManufacturingErrors.ReceiptBeforeStart, order.OrderNo, Quantities.Day(order.ActualStartDate.Value));
        }
        if (order.Status == OrderStatus.Completed && receivedOn > order.ActualFinishDate)
        {
            throw new ErpException(ManufacturingErrors.ReceiptAfterFinish, order.OrderNo, Quantities.Day(order.ActualFinishDate!.Value));
        }
        var item = await db.Items.AsNoTracking().SingleAsync(item => item.ItemId == order.ItemId, cancellationToken);
        var serials = SerialNumbers.Trimmed(request.SerialNumbers ?? []);
        SerialNumbers.EnsureOnePerUnit(item, request.Quantity, serials); // MFG-19

        // MFG-17: never more than planned. The order is locked, so this holds; received_within_planned backs it up.
        var after = order.ReceivedQuantity + request.Quantity;
        if (after > order.PlannedQuantity)
        {
            throw new ErpException(ManufacturingErrors.ReceiptExceedsPlanned);
        }
        // MFG-18: only as much as the material issued by the receipt's day covers, component by component, and on
        // every later day too (a later return may have taken some back). Same-day issues count.
        if ((await db.FromAsync(order, receivedOn, cancellationToken))
            .FirstOrDefault(cover => cover.LeastSpare < request.Quantity * cover.RequiredQuantity) is { } uncovered)
        {
            throw new ErpException(ManufacturingErrors.MaterialNotIssued, order.OrderNo, uncovered.ItemCode, Quantities.Day(uncovered.LeastSpareOn));
        }

        // MFG-10: a completed order takes up its plan line at what it received, so a receipt recorded late takes room again,
        // and what it didn't make may have been ordered again since.
        if (order.Status == OrderStatus.Completed)
        {
            var line = (await db.ProductionPlanLines
                    .FromSql($"SELECT * FROM planning.production_plan_line WHERE production_plan_line_id = {order.ProductionPlanLineId} FOR NO KEY UPDATE")
                    .AsNoTracking()
                    .ToListAsync(cancellationToken)).Single();
            var room = line.PlannedQuantity - line.AssignedQuantity;
            if (request.Quantity > room)
            {
                throw new ErpException(ManufacturingErrors.ReceiptExceedsPlanLine, order.OrderNo, room.ToString("0.###", CultureInfo.InvariantCulture));
            }
            await db.ProductionPlanLines.Where(row => row.ProductionPlanLineId == line.ProductionPlanLineId)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.AssignedQuantity, row => row.AssignedQuantity + request.Quantity), cancellationToken);
        }
        await db.ProductionOrders.Where(row => row.ProductionOrderId == order.ProductionOrderId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.ReceivedQuantity, row => row.ReceivedQuantity + request.Quantity), cancellationToken);
        var movementId = (await stock.PostAsync(
            [new StockMovementRequest(StockMovementType.ProdReceipt, request.LocationId!.Value, item.ItemId, request.Quantity, receivedOn)],
            cancellationToken))[0];
        var receipt = new ProductionReceipt
        {
            ProductionOrderId = order.ProductionOrderId,
            ItemId = item.ItemId,
            LocationId = request.LocationId!.Value,
            Quantity = request.Quantity,
            MovementId = movementId,
            MovementType = "PROD_RECEIPT",
            InspectedBy = user.EmployeeId,
            Notes = request.Notes,
        };
        db.ProductionReceipts.Add(receipt);
        await db.SaveChangesAsync(cancellationToken);
        db.ItemUnits.AddRange(serials.Select(serial => new ItemUnit
        {
            ItemId = item.ItemId,
            ProductionOrderId = order.ProductionOrderId,
            SerialNumber = serial,
            Status = ItemUnitStatus.InStock,
            ProductionReceiptId = receipt.ProductionReceiptId, // INV-9: where each unit came from, and where it is
            LocationId = receipt.LocationId,
            LocatedSince = receivedOn,
        }));
        await db.SaveChangesAsync(cancellationToken); // a serial number the item already has is 409 serial_number_taken
        return new ReceiptPosted(receipt.ProductionReceiptId, movementId, after, order.PlannedQuantity, serials);
    }
}

/// <summary>The checks every list of serial numbers gets: from receipts, transfers and Sales' shipments alike.</summary>
internal static class SerialNumbers
{
    /// <summary>Trimmed, as they're stored; a missing one becomes blank, so it's refused rather than a 500.</summary>
    public static IReadOnlyList<string> Trimmed(IEnumerable<string?> serials) => [.. serials.Select(serial => serial?.Trim() ?? "")];

    /// <summary>
    /// A serial-numbered item has one valid serial number for each unit that moves, and other items have none: 400
    /// serial_numbers_mismatch or serial_numbers_not_allowed.
    /// </summary>
    public static void EnsureOnePerUnit(Item item, decimal quantity, IReadOnlyList<string> serials)
    {
        if (!item.IsSerialized)
        {
            if (serials.Count > 0)
            {
                throw new ErpException(ManufacturingErrors.SerialNumbersNotAllowed, item.ItemCode);
            }
            return;
        }
        if (serials.Count != quantity)
        {
            throw new ErpException(ManufacturingErrors.SerialNumbersMismatch, quantity.ToString("0.###", CultureInfo.InvariantCulture));
        }
        EnsureValid(serials);
    }

    /// <summary>Each 1 to 40 characters, and none twice: 400 invalid_serial_number or duplicate_serial_number.</summary>
    private static void EnsureValid(IReadOnlyList<string> serials)
    {
        if (serials.FirstOrDefault(serial => serial.Length is 0 or > 40) is { } invalid)
        {
            throw new ErpException(ManufacturingErrors.InvalidSerialNumber, invalid);
        }
        if (serials.GroupBy(serial => serial, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            throw new ErpException(ManufacturingErrors.DuplicateSerialNumber, twice.Key);
        }
    }
}
