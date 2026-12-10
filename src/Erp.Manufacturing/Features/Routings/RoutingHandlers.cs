using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Manufacturing.Features.WorkCenters;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Routings;

/// <summary>
/// Drafts, revisions, approval and retirement of routings. They follow the BOM lifecycle: only drafts change, and a
/// new revision replaces an approved one. An item has at most one approved routing: approving a revision makes the
/// earlier one obsolete. Locks are taken in one order: an item's routing revision lock, then routing rows, then work
/// centres (FOR SHARE). Items are locked FOR SHARE as they're checked.
/// </summary>
internal sealed class RoutingHandlers(ManufacturingDbContext db, RoutingQueries queries) :
    ICommandHandler<CreateRouting, RoutingDetails>,
    ICommandHandler<CopyRouting, RoutingDetails>,
    ICommandHandler<DeleteRouting, Done>,
    ICommandHandler<AddOperation, RoutingDetails>,
    ICommandHandler<ChangeOperation, RoutingDetails>,
    ICommandHandler<RemoveOperation, RoutingDetails>,
    ICommandHandler<ApproveRouting, RoutingDetails>,
    ICommandHandler<ObsoleteRouting, RoutingDetails>
{
    public async Task<RoutingDetails> HandleAsync(CreateRouting command, CancellationToken cancellationToken)
    {
        var item = await db.ManufacturableItemAsync(command.ItemId, cancellationToken); // MFG-1
        await LockItemRoutingsAsync(item.ItemId, cancellationToken);
        var routing = new Routing
        {
            ItemId = item.ItemId,
            Revision = await NextRevisionAsync(item.ItemId, cancellationToken),
            Status = EngineeringStatus.Draft,
        };
        db.Routings.Add(routing);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(routing.RoutingId, cancellationToken);
    }

    public async Task<RoutingDetails> HandleAsync(CopyRouting command, CancellationToken cancellationToken)
    {
        var item = await db.ManufacturableItemAsync(await ItemOfAsync(command.RoutingId, cancellationToken), cancellationToken); // MFG-1
        await LockItemRoutingsAsync(item.ItemId, cancellationToken);
        // FOR SHARE: a draft being copied can't change halfway through the copy.
        var source = (await db.Routings.FromSql($"SELECT * FROM engineering.routing WHERE routing_id = {command.RoutingId} FOR SHARE")
                .AsNoTracking()
                .ToListAsync(cancellationToken)).SingleOrDefault()
            ?? throw new ErpException(ManufacturingErrors.RoutingNotFound, command.RoutingId); // deleted meanwhile
        var operations = await db.RoutingOperations.AsNoTracking()
            .Where(operation => operation.RoutingId == source.RoutingId)
            .OrderBy(operation => operation.OperationNo)
            .ToListAsync(cancellationToken);
        foreach (var workCenter in operations.Select(operation => operation.WorkCenterId).Distinct().Order())
        {
            await db.ActiveWorkCenterAsync(workCenter, cancellationToken); // new operations need an active work centre
        }

        var copy = new Routing
        {
            ItemId = item.ItemId,
            Revision = await NextRevisionAsync(item.ItemId, cancellationToken),
            Status = EngineeringStatus.Draft,
            RoutingOperations = [.. operations.Select(operation => new RoutingOperation
            {
                OperationNo = operation.OperationNo,
                OperationName = operation.OperationName,
                WorkCenterId = operation.WorkCenterId,
                SetupMinutes = operation.SetupMinutes,
                RunMinutesPerUnit = operation.RunMinutesPerUnit,
            })],
        };
        db.Routings.Add(copy);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(copy.RoutingId, cancellationToken);
    }

    public async Task<Done> HandleAsync(DeleteRouting command, CancellationToken cancellationToken)
    {
        var routing = await LockRoutingAsync(command.RoutingId, cancellationToken);
        await EnsureDraftAsync(routing, cancellationToken);
        db.Routings.Remove(routing); // the database deletes its operations with it
        await db.SaveChangesAsync(cancellationToken);
        return Done.Value;
    }

    public async Task<RoutingDetails> HandleAsync(AddOperation command, CancellationToken cancellationToken)
    {
        var routing = await LockRoutingAsync(command.RoutingId, cancellationToken);
        await EnsureDraftAsync(routing, cancellationToken);
        var workCenter = await db.ActiveWorkCenterAsync(command.Operation.WorkCenterId!.Value, cancellationToken);
        var operation = new RoutingOperation
        {
            RoutingId = routing.RoutingId,
            OperationNo = command.Operation.OperationNo ?? await NextOperationNoAsync(routing.RoutingId, cancellationToken),
        };
        Apply(command.Operation, workCenter, operation);
        db.RoutingOperations.Add(operation);
        await db.SaveChangesAsync(cancellationToken); // a number in use is 409 operation_no_taken
        return await queries.GetAsync(routing.RoutingId, cancellationToken);
    }

    public async Task<RoutingDetails> HandleAsync(ChangeOperation command, CancellationToken cancellationToken)
    {
        var routing = await LockRoutingAsync(command.RoutingId, cancellationToken);
        await EnsureDraftAsync(routing, cancellationToken);
        var operation = await OperationAsync(routing.RoutingId, command.RoutingOperationId, cancellationToken);
        var workCenter = await db.ActiveWorkCenterAsync(command.Operation.WorkCenterId!.Value, cancellationToken);
        operation.OperationNo = command.Operation.OperationNo ?? operation.OperationNo;
        Apply(command.Operation, workCenter, operation);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(routing.RoutingId, cancellationToken);
    }

    public async Task<RoutingDetails> HandleAsync(RemoveOperation command, CancellationToken cancellationToken)
    {
        var routing = await LockRoutingAsync(command.RoutingId, cancellationToken);
        await EnsureDraftAsync(routing, cancellationToken);
        db.RoutingOperations.Remove(await OperationAsync(routing.RoutingId, command.RoutingOperationId, cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(routing.RoutingId, cancellationToken);
    }

    public async Task<RoutingDetails> HandleAsync(ApproveRouting command, CancellationToken cancellationToken)
    {
        var item = await db.ManufacturableItemAsync(await ItemOfAsync(command.RoutingId, cancellationToken), cancellationToken); // MFG-1
        await LockItemRoutingsAsync(item.ItemId, cancellationToken); // approvals of one item take turns
        var routing = await LockRoutingAsync(command.RoutingId, cancellationToken);
        await EnsureDraftAsync(routing, cancellationToken);
        var workCenters = await db.RoutingOperations.Where(operation => operation.RoutingId == routing.RoutingId)
            .Select(operation => operation.WorkCenterId).Distinct().Order().ToListAsync(cancellationToken);
        if (workCenters.Count == 0)
        {
            throw new ErpException(ManufacturingErrors.RoutingHasNoOperations, item.ItemCode, routing.Revision);
        }

        // One approved routing per item: the earlier one becomes obsolete, unless an unfinished production order still
        // uses it (MFG-9). Routing rows are locked before work centres.
        var earlier = await db.Routings
            .FromSql($"SELECT * FROM engineering.routing WHERE item_id = {item.ItemId} AND status = 'APPROVED' ORDER BY routing_id FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken);
        foreach (var workCenter in workCenters)
        {
            await db.ActiveWorkCenterAsync(workCenter, cancellationToken);
        }
        foreach (var previous in earlier)
        {
            await EnsureNotNeededAsync(previous, item.ItemCode, cancellationToken);
            previous.Status = EngineeringStatus.Obsolete;
        }
        routing.Status = EngineeringStatus.Approved;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(routing.RoutingId, cancellationToken);
    }

    public async Task<RoutingDetails> HandleAsync(ObsoleteRouting command, CancellationToken cancellationToken)
    {
        var routing = await LockRoutingAsync(command.RoutingId, cancellationToken);
        var itemCode = await db.Items.Where(item => item.ItemId == routing.ItemId).Select(item => item.ItemCode).SingleAsync(cancellationToken);
        if (routing.Status != EngineeringStatus.Approved)
        {
            throw new ErpException(ManufacturingErrors.RoutingNotApproved, itemCode, routing.Revision);
        }
        await EnsureNotNeededAsync(routing, itemCode, cancellationToken);
        routing.Status = EngineeringStatus.Obsolete;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(routing.RoutingId, cancellationToken);
    }

    private static void Apply(OperationRequest request, WorkCenter workCenter, RoutingOperation operation)
    {
        operation.OperationName = request.OperationName!.Trim();
        operation.WorkCenterId = workCenter.WorkCenterId;
        operation.SetupMinutes = request.SetupMinutes;
        operation.RunMinutesPerUnit = request.RunMinutesPerUnit!.Value;
    }

    /// <summary>MFG-9, checked again when a routing is retired: an unfinished production order still needs it. 409 routing_in_use.</summary>
    private async Task EnsureNotNeededAsync(Routing routing, string itemCode, CancellationToken cancellationToken)
    {
        var order = await db.ProductionOrders
            .Where(order => order.RoutingId == routing.RoutingId && ProductionOrderStatus.Unfinished.Contains(order.Status))
            .OrderBy(order => order.PlannedStartDate)
            .Select(order => order.OrderNo)
            .FirstOrDefaultAsync(cancellationToken);
        if (order is not null)
        {
            throw new ErpException(ManufacturingErrors.RoutingInUse, itemCode, routing.Revision, order);
        }
    }

    /// <summary>Only drafts change.</summary>
    private async Task EnsureDraftAsync(Routing routing, CancellationToken cancellationToken)
    {
        if (routing.Status != EngineeringStatus.Draft)
        {
            var itemCode = await db.Items.Where(item => item.ItemId == routing.ItemId).Select(item => item.ItemCode).SingleAsync(cancellationToken);
            throw new ErpException(ManufacturingErrors.RoutingNotDraft, itemCode, routing.Revision);
        }
    }

    private async Task<Routing> LockRoutingAsync(int routingId, CancellationToken cancellationToken) =>
        (await db.Routings.FromSql($"SELECT * FROM engineering.routing WHERE routing_id = {routingId} FOR NO KEY UPDATE").ToListAsync(cancellationToken))
        .SingleOrDefault()
        ?? throw new ErpException(ManufacturingErrors.RoutingNotFound, routingId);

    private async Task<RoutingOperation> OperationAsync(int routingId, int operationId, CancellationToken cancellationToken) =>
        await db.RoutingOperations.SingleOrDefaultAsync(operation => operation.RoutingOperationId == operationId && operation.RoutingId == routingId, cancellationToken)
        ?? throw new ErpException(ManufacturingErrors.OperationNotFound, routingId, operationId);

    /// <summary>The item a routing makes. It never changes, so it's read without a lock. 404 routing_not_found.</summary>
    private async Task<int> ItemOfAsync(int routingId, CancellationToken cancellationToken) =>
        await db.Routings.Where(routing => routing.RoutingId == routingId).Select(routing => (int?)routing.ItemId).SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(ManufacturingErrors.RoutingNotFound, routingId);

    /// <summary>The next ten after the routing's highest operation number: 10, 20, 30, …</summary>
    private async Task<int> NextOperationNoAsync(int routingId, CancellationToken cancellationToken) =>
        ((await db.RoutingOperations.Where(operation => operation.RoutingId == routingId).MaxAsync(operation => (int?)operation.OperationNo, cancellationToken) ?? 0) / 10 + 1) * 10;

    /// <summary>The item's next revision. Call it under <see cref="LockItemRoutingsAsync"/>.</summary>
    private async Task<string> NextRevisionAsync(int itemId, CancellationToken cancellationToken) =>
        Revisions.NextAfter(await db.Routings.Where(routing => routing.ItemId == itemId).Select(routing => routing.Revision).ToListAsync(cancellationToken));

    /// <summary>
    /// Makes changes to one item's routing revisions take turns until the command ends: numbering a new one, and
    /// approving one, which retires the earlier one.
    /// </summary>
    private Task LockItemRoutingsAsync(int itemId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('engineering.routing revisions'), {itemId})", cancellationToken);
}
