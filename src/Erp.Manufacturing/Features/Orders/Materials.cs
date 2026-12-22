using System.ComponentModel.DataAnnotations;
using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Orders;

/// <param name="ComponentItemId">The material: one of the order's components.</param>
/// <param name="LocationId">Where it's taken from, or returned to.</param>
/// <param name="Quantity">How much, in the material's unit; whole for items counted in pieces (CORE-6).</param>
/// <param name="Date">The day it moved: not in the future (CORE-7), not before the order started (MFG-14). Today if left out.</param>
public sealed record MaterialRequest(
    [Required] int? ComponentItemId,
    [Required] int? LocationId,
    [Range(0.001, 999_999_999)] decimal Quantity,
    DateOnly? Date);

/// <summary>A material issue or return, and where the component stands after it.</summary>
/// <param name="MaterialMovementId">The issue or return.</param>
/// <param name="MovementId">Its stock movement.</param>
/// <param name="ComponentItemId">The material.</param>
/// <param name="IssuedQuantity">How much of it the order now holds, issues less returns.</param>
/// <param name="RequiredQuantity">How much of it the order requires.</param>
public sealed record MaterialPosted(int MaterialMovementId, int MovementId, int ComponentItemId, decimal IssuedQuantity, decimal RequiredQuantity);

/// <summary>Issues material from a location to a production order (MFG-14, MFG-15).</summary>
public sealed record IssueMaterial(int ProductionOrderId, MaterialRequest Material) : ICreateCommand<MaterialPosted>;

/// <summary>
/// Returns material that the order didn't use to a location, also from a completed order that made fewer than planned.
/// Never material the goods received from the order used (MFG-18), nor material that hadn't been issued by that day.
/// </summary>
public sealed record ReturnMaterial(int ProductionOrderId, MaterialRequest Material) : ICreateCommand<MaterialPosted>;

/// <summary>Cancels an order nothing has been received from; its material goes back where it came from (MFG-21).</summary>
public sealed record CancelOrder(int ProductionOrderId, DateOnly? Date) : ICommand<ProductionOrderDetails>;

/// <summary>
/// Material issues and returns, and cancelling. Each locks the order first, so an order's material changes take turns,
/// then changes the component's issued quantity in SQL and posts the stock through <see cref="IStockPosting"/>.
/// </summary>
internal sealed class MaterialHandlers(
    ManufacturingDbContext db, ProductionOrderQueries queries, IStockPosting stock, IPostingRules rules, TimeProvider time) :
    ICommandHandler<IssueMaterial, MaterialPosted>,
    ICommandHandler<ReturnMaterial, MaterialPosted>,
    ICommandHandler<CancelOrder, ProductionOrderDetails>
{
    private const string Issue = "PROD_ISSUE";
    private const string Return = "PROD_RETURN";

    private DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    public async Task<MaterialPosted> HandleAsync(IssueMaterial command, CancellationToken cancellationToken)
    {
        var (order, component, movedOn) = await OpenForMaterialAsync(command.ProductionOrderId, command.Material, returning: false, cancellationToken);
        var quantity = command.Material.Quantity;
        // MFG-15: the running total in SQL; issued_within_required turns too much into 409 issue_exceeds_requirement.
        await Components(order, component).ExecuteUpdateAsync(
            set => set.SetProperty(row => row.IssuedQuantity, row => row.IssuedQuantity + quantity), cancellationToken);
        return await PostAsync(order, component, StockMovementType.ProdIssue, Issue, command.Material.LocationId!.Value, quantity, movedOn, cancellationToken);
    }

    public async Task<MaterialPosted> HandleAsync(ReturnMaterial command, CancellationToken cancellationToken)
    {
        var (order, component, movedOn) = await OpenForMaterialAsync(command.ProductionOrderId, command.Material, returning: true, cancellationToken);
        var quantity = command.Material.Quantity;
        // Checked on the return's day and every later day: the order is locked, so its movements can't change meanwhile.
        var cover = (await db.FromAsync(order, movedOn, cancellationToken)).Single(cover => cover.ItemId == component.ComponentItemId);
        if (cover.LeastIssued < quantity)
        {
            throw new ErpException(ManufacturingErrors.ReturnExceedsIssued, cover.ItemCode, Quantities.Day(cover.LeastIssuedOn));
        }
        if (cover.LeastSpare < quantity * order.PlannedQuantity) // MFG-18: the goods received by then used it
        {
            throw new ErpException(ManufacturingErrors.ReturnUsedByReceipts, order.OrderNo, cover.ItemCode, Quantities.Day(cover.LeastSpareOn));
        }
        await Components(order, component).ExecuteUpdateAsync(
            set => set.SetProperty(row => row.IssuedQuantity, row => row.IssuedQuantity - quantity), cancellationToken);
        return await PostAsync(order, component, StockMovementType.ProdReturn, Return, command.Material.LocationId!.Value, quantity, movedOn, cancellationToken);
    }

    public async Task<ProductionOrderDetails> HandleAsync(CancelOrder command, CancellationToken cancellationToken)
    {
        var order = await db.LockOrderAsync(command.ProductionOrderId, cancellationToken); // receipts lock it too
        if (!ProductionOrderStatus.Unfinished.Contains(order.Status))
        {
            throw new ErpException(ManufacturingErrors.OrderFinished, order.OrderNo);
        }
        if (order.ReceivedQuantity > 0)
        {
            throw new ErpException(ManufacturingErrors.OrderHasReceipts, order.OrderNo);
        }
        var movedOn = command.Date ?? Today;
        rules.EnsureNotInFuture(movedOn); // CORE-7, here too: with nothing to give back, no stock posting checks it
        EnsureNotBeforeStart(order, movedOn);
        // Everything still issued goes back that day, so none of it can have been issued later (a released order has no
        // start to check the day against).
        if ((await db.FromAsync(order, movedOn, cancellationToken)).FirstOrDefault(cover => cover.LeastIssued < cover.Issued) is { } later)
        {
            throw new ErpException(ManufacturingErrors.ReturnExceedsIssued, later.ItemCode, Quantities.Day(later.LeastIssuedOn));
        }

        // MFG-21: everything still issued goes back to where it came from. Per component and location: issued there
        // less returned there; returns made to another location are taken off the locations it was issued from first.
        var held = await db.ProductionOrderComponents.AsNoTracking()
            .Where(component => component.ProductionOrderId == order.ProductionOrderId && component.IssuedQuantity > 0)
            .ToDictionaryAsync(component => component.ComponentItemId, component => component.IssuedQuantity, cancellationToken);
        var byLocation = await db.MaterialMovements.AsNoTracking()
            .Where(movement => movement.ProductionOrderId == order.ProductionOrderId)
            .GroupBy(movement => new { movement.ComponentItemId, movement.LocationId })
            .Select(group => new
            {
                group.Key.ComponentItemId,
                group.Key.LocationId,
                Net = group.Sum(movement => movement.MovementType == Issue ? movement.Quantity : -movement.Quantity),
            })
            .ToListAsync(cancellationToken);
        var returns = new List<(int ItemId, int LocationId, decimal Quantity)>();
        foreach (var (itemId, still) in held)
        {
            var left = still;
            foreach (var place in byLocation.Where(place => place.ComponentItemId == itemId && place.Net > 0).OrderBy(place => place.LocationId))
            {
                var back = Math.Min(place.Net, left);
                if (back > 0)
                {
                    returns.Add((itemId, place.LocationId, back));
                    left -= back;
                }
            }
        }
        if (returns.Count > 0)
        {
            var movements = await stock.PostAsync(
                [.. returns.Select(back => new StockMovementRequest(StockMovementType.ProdReturn, back.LocationId, back.ItemId, back.Quantity, movedOn))],
                cancellationToken);
            db.MaterialMovements.AddRange(returns.Select((back, index) => new MaterialMovement
            {
                ProductionOrderId = order.ProductionOrderId,
                ComponentItemId = back.ItemId,
                LocationId = back.LocationId,
                Quantity = back.Quantity,
                MovementId = movements[index],
                MovementType = Return,
            }));
            await db.ProductionOrderComponents.Where(component => component.ProductionOrderId == order.ProductionOrderId)
                .ExecuteUpdateAsync(set => set.SetProperty(component => component.IssuedQuantity, 0m), cancellationToken);
        }

        // MFG-10: a cancelled order no longer takes up its plan line.
        await db.ProductionPlanLines.Where(line => line.ProductionPlanLineId == order.ProductionPlanLineId)
            .ExecuteUpdateAsync(set => set.SetProperty(line => line.AssignedQuantity, line => line.AssignedQuantity - order.PlannedQuantity), cancellationToken);
        order.Status = OrderStatus.Cancelled;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(order.ProductionOrderId, cancellationToken);
    }

    /// <summary>
    /// The order locked for a material change, the component, and the day, which can't be before the order started
    /// (MFG-14). Issues go to released or in-progress orders only (MFG-14); returns also come from completed ones, which
    /// may have made fewer than planned. IStockPosting checks the day isn't in the future.
    /// </summary>
    private async Task<(ProductionOrder Order, ProductionOrderComponent Component, DateOnly MovedOn)> OpenForMaterialAsync(
        int orderId, MaterialRequest request, bool returning, CancellationToken cancellationToken)
    {
        var order = await db.LockOrderAsync(orderId, cancellationToken);
        if (!(order.Status is OrderStatus.Released or OrderStatus.InProgress || returning && order.Status == OrderStatus.Completed))
        {
            throw new ErpException(ManufacturingErrors.OrderNotOpenForMaterial, order.OrderNo);
        }
        var movedOn = request.Date ?? Today;
        EnsureNotBeforeStart(order, movedOn);
        var component = await db.ProductionOrderComponents.AsNoTracking()
                .SingleOrDefaultAsync(row => row.ProductionOrderId == order.ProductionOrderId && row.ComponentItemId == request.ComponentItemId, cancellationToken)
            ?? throw new ErpException(ManufacturingErrors.ComponentNotInOrder);
        // INV-9: new BOMs can't have a serial-numbered material, but one approved before that rule still can.
        if (await db.Items.Where(row => row.ItemId == component.ComponentItemId && row.IsSerialized).Select(row => row.ItemCode).SingleOrDefaultAsync(cancellationToken) is { } serialized)
        {
            throw new ErpException(ManufacturingErrors.ComponentHasSerialNumbers, serialized);
        }
        return (order, component, movedOn);
    }

    private static void EnsureNotBeforeStart(ProductionOrder order, DateOnly movedOn)
    {
        if (movedOn < order.ActualStartDate)
        {
            throw new ErpException(ManufacturingErrors.MaterialBeforeStart, order.OrderNo, Quantities.Day(order.ActualStartDate.Value));
        }
    }

    private IQueryable<ProductionOrderComponent> Components(ProductionOrder order, ProductionOrderComponent component) =>
        db.ProductionOrderComponents.Where(row => row.ProductionOrderId == order.ProductionOrderId && row.ComponentItemId == component.ComponentItemId);

    /// <summary>
    /// Posts the stock (which may answer 409 insufficient_stock, then nothing above is saved either) and the document that
    /// points at it; the composite foreign key keeps the two in agreement (INV-3).
    /// </summary>
    private async Task<MaterialPosted> PostAsync(
        ProductionOrder order, ProductionOrderComponent component, StockMovementType type, string code, int locationId, decimal quantity, DateOnly movedOn,
        CancellationToken cancellationToken)
    {
        var movementId = (await stock.PostAsync([new StockMovementRequest(type, locationId, component.ComponentItemId, quantity, movedOn)], cancellationToken))[0];
        var document = new MaterialMovement
        {
            ProductionOrderId = order.ProductionOrderId,
            ComponentItemId = component.ComponentItemId,
            LocationId = locationId,
            Quantity = quantity,
            MovementId = movementId,
            MovementType = code,
        };
        db.MaterialMovements.Add(document);
        await db.SaveChangesAsync(cancellationToken);
        var now = await Components(order, component).AsNoTracking().Select(row => new { row.IssuedQuantity, row.RequiredQuantity }).SingleAsync(cancellationToken);
        return new MaterialPosted(document.MaterialMovementId, movementId, component.ComponentItemId, now.IssuedQuantity, now.RequiredQuantity);
    }
}
