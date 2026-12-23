using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Manufacturing.Features.Plans;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Boms;

/// <summary>
/// Drafts, revisions, approval and retirement of BOMs (MFG-1 to MFG-4). Locks are taken in one order: the BOM graph
/// (line changes), then an item's revision lock, then BOM rows. Items are locked FOR SHARE as they're checked; only
/// Core's item changes conflict with that, and those lock a single item and no BOM.
/// </summary>
internal sealed class BomHandlers(ManufacturingDbContext db, BomQueries queries, ICurrentUser user, TimeProvider time) :
    ICommandHandler<CreateBom, BomDetails>,
    ICommandHandler<CopyBom, BomDetails>,
    ICommandHandler<UpdateBom, BomDetails>,
    ICommandHandler<DeleteBom, Done>,
    ICommandHandler<AddBomLine, BomDetails>,
    ICommandHandler<ChangeBomLine, BomDetails>,
    ICommandHandler<RemoveBomLine, BomDetails>,
    ICommandHandler<ApproveBom, BomDetails>,
    ICommandHandler<ObsoleteBom, BomDetails>
{
    private DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    public async Task<BomDetails> HandleAsync(CreateBom command, CancellationToken cancellationToken)
    {
        var item = await db.ManufacturableItemAsync(command.ItemId, cancellationToken); // MFG-1
        var from = command.EffectiveFrom ?? Today;
        EnsureDates(from, command.EffectiveTo);
        await db.LockItemRevisionsAsync(item.ItemId, cancellationToken);
        var bom = new Bom
        {
            ItemId = item.ItemId,
            Revision = await NextRevisionAsync(item.ItemId, cancellationToken),
            Status = EngineeringStatus.Draft,
            BaseQuantity = command.BaseQuantity,
            EffectiveFrom = from,
            EffectiveTo = command.EffectiveTo,
        };
        db.Boms.Add(bom);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(bom.BomId, cancellationToken);
    }

    public async Task<BomDetails> HandleAsync(CopyBom command, CancellationToken cancellationToken)
    {
        await db.LockGraphAsync(cancellationToken);
        var item = await db.ManufacturableItemAsync(await ItemOfAsync(command.BomId, cancellationToken), cancellationToken); // MFG-1
        var from = command.EffectiveFrom ?? Today;
        EnsureDates(from, command.EffectiveTo);
        await db.LockItemRevisionsAsync(item.ItemId, cancellationToken);
        // FOR SHARE: a draft being copied can't change halfway through the copy.
        var source = (await db.Boms.FromSql($"SELECT * FROM engineering.bom WHERE bom_id = {command.BomId} FOR SHARE")
                .AsNoTracking()
                .ToListAsync(cancellationToken)).SingleOrDefault()
            ?? throw new ErpException(ManufacturingErrors.BomNotFound, command.BomId); // deleted meanwhile
        var lines = await db.BomLines.AsNoTracking().Where(line => line.BomId == source.BomId).ToListAsync(cancellationToken);

        // The lines of an obsolete revision don't count in the graph, so bringing them back may close a cycle (MFG-2).
        // Components that are no longer consumable are copied anyway: remove them from the draft, approval checks them.
        foreach (var line in lines.OrderBy(line => line.ComponentItemId))
        {
            var component = await db.Items.AsNoTracking().SingleAsync(row => row.ItemId == line.ComponentItemId, cancellationToken);
            await db.EnsureNoCycleAsync(item, component, cancellationToken);
        }

        var copy = new Bom
        {
            ItemId = item.ItemId,
            Revision = await NextRevisionAsync(item.ItemId, cancellationToken),
            Status = EngineeringStatus.Draft,
            BaseQuantity = source.BaseQuantity,
            EffectiveFrom = from,
            EffectiveTo = command.EffectiveTo,
            BomLines = [.. lines.OrderBy(line => line.LineNo).Select(line => new BomLine
            {
                LineNo = line.LineNo,
                ComponentItemId = line.ComponentItemId,
                QuantityPer = line.QuantityPer,
                ScrapPercent = line.ScrapPercent,
            })],
        };
        db.Boms.Add(copy);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(copy.BomId, cancellationToken);
    }

    public async Task<BomDetails> HandleAsync(UpdateBom command, CancellationToken cancellationToken)
    {
        var bom = await db.LockBomAsync(command.BomId, cancellationToken);
        await EnsureDraftAsync(bom, cancellationToken);
        EnsureDates(command.EffectiveFrom, command.EffectiveTo);
        bom.BaseQuantity = command.BaseQuantity;
        bom.EffectiveFrom = command.EffectiveFrom;
        bom.EffectiveTo = command.EffectiveTo;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(bom.BomId, cancellationToken);
    }

    public async Task<Done> HandleAsync(DeleteBom command, CancellationToken cancellationToken)
    {
        var bom = await db.LockBomAsync(command.BomId, cancellationToken);
        await EnsureDraftAsync(bom, cancellationToken);
        db.Boms.Remove(bom); // the database deletes its lines with it
        await db.SaveChangesAsync(cancellationToken);
        return Done.Value;
    }

    public async Task<BomDetails> HandleAsync(AddBomLine command, CancellationToken cancellationToken)
    {
        await db.LockGraphAsync(cancellationToken);
        var bom = await db.LockBomAsync(command.BomId, cancellationToken);
        var parent = await EnsureDraftAsync(bom, cancellationToken); // MFG-4
        var component = await db.ComponentAsync(command.ComponentItemId, cancellationToken); // MFG-1
        await db.EnsureNoCycleAsync(parent, component, cancellationToken); // MFG-2
        var lastLine = await db.BomLines.Where(line => line.BomId == bom.BomId).MaxAsync(line => (int?)line.LineNo, cancellationToken) ?? 0;
        db.BomLines.Add(new BomLine
        {
            BomId = bom.BomId,
            LineNo = lastLine + 1,
            ComponentItemId = component.ItemId,
            QuantityPer = command.QuantityPer,
            ScrapPercent = command.ScrapPercent,
        });
        await db.SaveChangesAsync(cancellationToken); // a second line for the same component is 409 bom_component_duplicate
        return await queries.GetAsync(bom.BomId, cancellationToken);
    }

    public async Task<BomDetails> HandleAsync(ChangeBomLine command, CancellationToken cancellationToken)
    {
        await db.LockGraphAsync(cancellationToken);
        var bom = await db.LockBomAsync(command.BomId, cancellationToken);
        var parent = await EnsureDraftAsync(bom, cancellationToken); // MFG-4
        var line = await LineAsync(bom.BomId, command.BomLineId, cancellationToken);
        if (line.ComponentItemId != command.ComponentItemId)
        {
            var component = await db.ComponentAsync(command.ComponentItemId, cancellationToken); // MFG-1
            await db.EnsureNoCycleAsync(parent, component, cancellationToken); // MFG-2
            line.ComponentItemId = component.ItemId;
        }
        line.QuantityPer = command.QuantityPer;
        line.ScrapPercent = command.ScrapPercent;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(bom.BomId, cancellationToken);
    }

    public async Task<BomDetails> HandleAsync(RemoveBomLine command, CancellationToken cancellationToken)
    {
        var bom = await db.LockBomAsync(command.BomId, cancellationToken);
        await EnsureDraftAsync(bom, cancellationToken); // MFG-4
        db.BomLines.Remove(await LineAsync(bom.BomId, command.BomLineId, cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(bom.BomId, cancellationToken);
    }

    public async Task<BomDetails> HandleAsync(ApproveBom command, CancellationToken cancellationToken)
    {
        var item = await db.ManufacturableItemAsync(await ItemOfAsync(command.BomId, cancellationToken), cancellationToken); // MFG-1
        await db.LockItemRevisionsAsync(item.ItemId, cancellationToken); // approvals of one item take turns
        var bom = await db.LockBomAsync(command.BomId, cancellationToken);
        await EnsureDraftAsync(bom, cancellationToken);
        var components = await db.BomLines.Where(line => line.BomId == bom.BomId)
            .Select(line => line.ComponentItemId).Order().ToListAsync(cancellationToken);
        if (components.Count == 0)
        {
            throw new ErpException(ManufacturingErrors.BomHasNoLines, item.ItemCode, bom.Revision);
        }
        foreach (var component in components)
        {
            await db.ComponentAsync(component, cancellationToken); // MFG-1: still active and consumable
        }

        // MFG-3: an earlier approved revision ends the day before this one starts, unless a production order that
        // hasn't finished starts later and still needs it (MFG-9). An approved revision starting on or after this one
        // can't be ended for it: the constraint refuses the approval with 409 bom_overlap.
        var endsOn = bom.EffectiveFrom.AddDays(-1);
        var earlier = await db.Boms.FromSql(
                $"""
                SELECT * FROM engineering.bom
                WHERE item_id = {item.ItemId} AND status = 'APPROVED' AND effective_from < {bom.EffectiveFrom}
                  AND (effective_to IS NULL OR effective_to > {endsOn})
                ORDER BY bom_id
                FOR NO KEY UPDATE
                """)
            .ToListAsync(cancellationToken);
        foreach (var previous in earlier)
        {
            await EnsureNotNeededAsync(previous, item.ItemCode, endsOn, cancellationToken);
            previous.EffectiveTo = endsOn;
        }
        await db.SaveChangesAsync(cancellationToken); // ends them first: the overlap constraint checks every statement

        bom.Status = EngineeringStatus.Approved;
        bom.ApprovedBy = user.EmployeeId; // MFG-3: an approved BOM has an approver
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(bom.BomId, cancellationToken);
    }

    public async Task<BomDetails> HandleAsync(ObsoleteBom command, CancellationToken cancellationToken)
    {
        var bom = await db.LockBomAsync(command.BomId, cancellationToken);
        var itemCode = await ItemCodeAsync(bom.ItemId, cancellationToken);
        if (bom.Status != EngineeringStatus.Approved)
        {
            throw new ErpException(ManufacturingErrors.BomNotApproved, itemCode, bom.Revision);
        }
        await EnsureNotNeededAsync(bom, itemCode, endsOn: null, cancellationToken);
        bom.Status = EngineeringStatus.Obsolete;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(bom.BomId, cancellationToken);
    }

    /// <summary>
    /// MFG-9, checked again when a BOM ends or is retired: a production order that hasn't finished and starts after
    /// <paramref name="endsOn"/> (any, when null) still needs the BOM, 409 bom_in_use. So does an approved plan's line that
    /// starts after it and has quantity left to order, because the plan bought this BOM's material: 409 bom_needed_by_plan.
    /// Approving a plan locks the approved BOMs FOR SHARE, so none is approved meanwhile.
    /// </summary>
    private async Task EnsureNotNeededAsync(Bom bom, string itemCode, DateOnly? endsOn, CancellationToken cancellationToken)
    {
        var order = await db.ProductionOrders
            .Where(order => order.BomId == bom.BomId && ProductionOrderStatus.Unfinished.Contains(order.Status))
            .Where(order => endsOn == null || order.PlannedStartDate > endsOn)
            .OrderBy(order => order.PlannedStartDate)
            .Select(order => order.OrderNo)
            .FirstOrDefaultAsync(cancellationToken);
        if (order is not null)
        {
            throw new ErpException(ManufacturingErrors.BomInUse, itemCode, bom.Revision, order);
        }
        var line = await db.ProductionPlanLines
            .Where(line => line.ItemId == bom.ItemId && line.ProductionPlan.Status == PlanStatus.Approved && line.PlannedQuantity > line.AssignedQuantity)
            .Where(line => line.PlannedStartDate >= bom.EffectiveFrom && (bom.EffectiveTo == null || line.PlannedStartDate <= bom.EffectiveTo))
            .Where(line => endsOn == null || line.PlannedStartDate > endsOn)
            .OrderBy(line => line.PlannedStartDate).ThenBy(line => line.ProductionPlanLineId)
            .Select(line => new { line.ProductionPlan.PlanNo, line.PlannedStartDate })
            .FirstOrDefaultAsync(cancellationToken);
        if (line is not null)
        {
            throw new ErpException(ManufacturingErrors.BomNeededByPlan, itemCode, bom.Revision, line.PlanNo, Quantities.Day(line.PlannedStartDate));
        }
    }

    /// <summary>MFG-4: only drafts change. Returns the BOM's item, for the checks that follow.</summary>
    private async Task<Item> EnsureDraftAsync(Bom bom, CancellationToken cancellationToken)
    {
        var item = await db.Items.AsNoTracking().SingleAsync(row => row.ItemId == bom.ItemId, cancellationToken);
        return bom.Status == EngineeringStatus.Draft ? item : throw new ErpException(ManufacturingErrors.BomNotDraft, item.ItemCode, bom.Revision);
    }

    private async Task<BomLine> LineAsync(int bomId, int lineId, CancellationToken cancellationToken) =>
        await db.BomLines.SingleOrDefaultAsync(line => line.BomLineId == lineId && line.BomId == bomId, cancellationToken)
        ?? throw new ErpException(ManufacturingErrors.BomLineNotFound, bomId, lineId);

    /// <summary>The item a BOM makes. It never changes, so it's read without a lock. 404 bom_not_found.</summary>
    private async Task<int> ItemOfAsync(int bomId, CancellationToken cancellationToken) =>
        await db.Boms.Where(bom => bom.BomId == bomId).Select(bom => (int?)bom.ItemId).SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(ManufacturingErrors.BomNotFound, bomId);

    private Task<string> ItemCodeAsync(int itemId, CancellationToken cancellationToken) =>
        db.Items.Where(item => item.ItemId == itemId).Select(item => item.ItemCode).SingleAsync(cancellationToken);

    /// <summary>The item's next revision. Call it under <see cref="BomRows.LockItemRevisionsAsync"/>.</summary>
    private async Task<string> NextRevisionAsync(int itemId, CancellationToken cancellationToken) =>
        Revisions.NextAfter(await db.Boms.Where(bom => bom.ItemId == itemId).Select(bom => bom.Revision).ToListAsync(cancellationToken));

    private static void EnsureDates(DateOnly from, DateOnly? to)
    {
        EarliestDay.EnsureNotBefore(from);
        if (to < from)
        {
            throw new ErpException(ManufacturingErrors.InvalidBomDates);
        }
    }
}

internal static class BomRows
{
    /// <summary>Loads a BOM for changing and locks it until the command ends. 404 bom_not_found.</summary>
    public static async Task<Bom> LockBomAsync(this ManufacturingDbContext db, int bomId, CancellationToken cancellationToken) =>
        (await db.Boms.FromSql($"SELECT * FROM engineering.bom WHERE bom_id = {bomId} FOR NO KEY UPDATE").ToListAsync(cancellationToken)).SingleOrDefault()
        ?? throw new ErpException(ManufacturingErrors.BomNotFound, bomId);

    /// <summary>
    /// Makes changes to one item's revisions take turns until the command ends: numbering a new one, and approving
    /// one, which may end another.
    /// </summary>
    public static Task LockItemRevisionsAsync(this ManufacturingDbContext db, int itemId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('engineering.bom revisions'), {itemId})", cancellationToken);
}
