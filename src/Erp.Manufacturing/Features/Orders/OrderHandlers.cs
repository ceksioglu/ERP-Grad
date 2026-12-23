using System.Globalization;
using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Manufacturing.Features.Plans;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Orders;

/// <summary>Statuses of production orders and their operations.</summary>
internal static class OrderStatus
{
    public const string Planned = "PLANNED";
    public const string Released = "RELEASED";
    public const string InProgress = "IN_PROGRESS";
    public const string Completed = "COMPLETED";
    public const string Cancelled = "CANCELLED";

    public const string Waiting = "WAITING";

    public static string Label(string status) => Erp.Shared.Resources.Labels.Get("production_order_status", status);

    public static string OperationLabel(string status) => Erp.Shared.Resources.Labels.Get("operation_status", status);
}

/// <summary>
/// Production orders: creating them from approved plans (MFG-9 to MFG-12), their statuses in a fixed order (MFG-13),
/// their operations, and handing them over (HR-7).
/// </summary>
internal sealed class OrderHandlers(
    ManufacturingDbContext db, ProductionOrderQueries queries, ICurrentUser user, IEmployeeStatus employees, IPostingRules rules, TimeProvider time) :
    ICommandHandler<CreateOrder, ProductionOrderDetails>,
    ICommandHandler<ReleaseOrder, ProductionOrderDetails>,
    ICommandHandler<StartOrder, ProductionOrderDetails>,
    ICommandHandler<CompleteOrder, ProductionOrderDetails>,
    ICommandHandler<HandOverOrder, ProductionOrderDetails>,
    ICommandHandler<StartOperation, ProductionOrderDetails>,
    ICommandHandler<CompleteOperation, ProductionOrderDetails>
{
    private DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    public async Task<ProductionOrderDetails> HandleAsync(CreateOrder command, CancellationToken cancellationToken)
    {
        var request = command.Order;
        var line = await db.ProductionPlanLines.AsNoTracking()
                .SingleOrDefaultAsync(line => line.ProductionPlanLineId == request.ProductionPlanLineId, cancellationToken)
            ?? throw new ErpException(ManufacturingErrors.UnknownPlanLine, request.ProductionPlanLineId!.Value);
        // MFG-12: production starts only from an approved plan. FOR SHARE: the plan can't be closed meanwhile.
        var plan = (await db.ProductionPlans
                .FromSql($"SELECT * FROM planning.production_plan WHERE production_plan_id = {line.ProductionPlanId} FOR SHARE")
                .AsNoTracking()
                .ToListAsync(cancellationToken)).Single();
        if (plan.Status != PlanStatus.Approved)
        {
            throw new ErpException(ManufacturingErrors.PlanNotApproved, plan.PlanNo);
        }
        var item = await db.ManufacturableItemAsync(line.ItemId, cancellationToken); // MFG-1
        await rules.EnsureWholeQuantitiesAsync([new ItemQuantity(item.ItemId, request.PlannedQuantity)], cancellationToken); // CORE-6
        var (start, finish) = (request.PlannedStartDate ?? line.PlannedStartDate, request.PlannedFinishDate ?? line.PlannedFinishDate);
        if (finish < start)
        {
            throw new ErpException(ManufacturingErrors.InvalidOrderDates);
        }
        // MFG-12: the order follows its plan, inside the plan's period.
        if (start < plan.PeriodStart || finish > plan.PeriodEnd)
        {
            throw new ErpException(ManufacturingErrors.OrderOutsidePlanPeriod,
                Quantities.Day(start), Quantities.Day(finish), plan.PlanNo, Quantities.Day(plan.PeriodStart), Quantities.Day(plan.PeriodEnd));
        }
        var responsible = request.ResponsibleEmployeeId ?? user.EmployeeId;
        if (request.ResponsibleEmployeeId is { } named && !await employees.IsActiveAsync(named, cancellationToken))
        {
            throw new ErpException(ManufacturingErrors.ResponsibleNotActive, named);
        }

        // MFG-9: the BOM approved and in effect on the planned start, and the item's approved routing. FOR SHARE: they
        // can't be ended, retired or replaced until this commits; after that, they refuse while the order needs them.
        var bom = (await db.Boms
                .FromSql($"""
                    SELECT * FROM engineering.bom
                    WHERE item_id = {item.ItemId} AND status = 'APPROVED' AND effective_from <= {start} AND (effective_to IS NULL OR effective_to >= {start})
                    FOR SHARE
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken)).SingleOrDefault()
            ?? throw new ErpException(ManufacturingErrors.NoBomInEffect, item.ItemCode, Quantities.Day(start));
        // MFG-12: and with the BOM its plan line was planned with, the one in effect on the line's start, because that's
        // the material the plan bought. That one can't be ended or retired while the line has quantity left to order
        // (MFG-9); if an older plan's was, there's nothing to keep to.
        if (start != line.PlannedStartDate)
        {
            var planned = (await db.Boms
                    .FromSql($"""
                        SELECT * FROM engineering.bom
                        WHERE item_id = {item.ItemId} AND status = 'APPROVED' AND effective_from <= {line.PlannedStartDate}
                          AND (effective_to IS NULL OR effective_to >= {line.PlannedStartDate})
                        FOR SHARE
                        """)
                    .AsNoTracking()
                    .ToListAsync(cancellationToken)).SingleOrDefault();
            if (planned is not null && planned.BomId != bom.BomId)
            {
                throw new ErpException(ManufacturingErrors.OrderBomDiffersFromPlan,
                    item.ItemCode, bom.Revision, Quantities.Day(start), planned.Revision, Quantities.Day(line.PlannedStartDate));
            }
        }
        var routing = (await db.Routings
                .FromSql($"SELECT * FROM engineering.routing WHERE item_id = {item.ItemId} AND status = 'APPROVED' ORDER BY routing_id FOR SHARE")
                .AsNoTracking()
                .ToListAsync(cancellationToken)).FirstOrDefault()
            ?? throw new ErpException(ManufacturingErrors.NoApprovedRouting, item.ItemCode);

        // MFG-10: the plan line's running total, in SQL. assigned_within_planned turns too much into 409.
        await db.ProductionPlanLines.Where(row => row.ProductionPlanLineId == line.ProductionPlanLineId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.AssignedQuantity, row => row.AssignedQuantity + request.PlannedQuantity), cancellationToken);

        // MFG-11 and MFG-15: components and operations come from the order's own BOM and routing.
        var parts = await db.BomLines.AsNoTracking().Where(part => part.BomId == bom.BomId).OrderBy(part => part.LineNo)
            .Include(part => part.ComponentItem)
            .ToListAsync(cancellationToken);
        var fractions = await db.UnitOfMeasures.AsNoTracking().ToDictionaryAsync(unit => unit.UnitCode, unit => unit.AllowsFractions, cancellationToken);
        // The plan line's other orders, for the material they take together. The update above locked the line, so none is
        // added, completed or cancelled meanwhile. A completed one counts at what it received, as on the line (MFG-10).
        var others = await db.ProductionOrders.AsNoTracking()
            .Where(other => other.ProductionPlanLineId == line.ProductionPlanLineId && other.BomId == bom.BomId && other.Status != OrderStatus.Cancelled)
            .Include(other => other.ProductionOrderComponents)
            .ToListAsync(cancellationToken);
        static decimal Makes(ProductionOrder other) => other.Status == OrderStatus.Completed ? other.ReceivedQuantity : other.PlannedQuantity;
        decimal OthersRequire(BomLine part) => others.Sum(other => Math.Min(
            other.ProductionOrderComponents.Where(component => component.ComponentItemId == part.ComponentItemId).Sum(component => component.RequiredQuantity),
            Quantities.RequiredFor(Makes(other), part, bom.BaseQuantity, part.ComponentItem, fractions)));
        var steps = await db.RoutingOperations.AsNoTracking().Where(step => step.RoutingId == routing.RoutingId).OrderBy(step => step.OperationNo)
            .ToListAsync(cancellationToken);
        var order = new ProductionOrder
        {
            OrderNo = await NextOrderNoAsync(start.Year, cancellationToken),
            ProductionPlanLineId = line.ProductionPlanLineId,
            ItemId = item.ItemId,
            BomId = bom.BomId,
            RoutingId = routing.RoutingId,
            PlannedQuantity = request.PlannedQuantity,
            Status = OrderStatus.Planned,
            PlannedStartDate = start,
            PlannedFinishDate = finish,
            ResponsibleEmployeeId = responsible,
            ProductionOrderComponents = [.. parts.Select(part => new ProductionOrderComponent
            {
                BomId = bom.BomId,
                ComponentItemId = part.ComponentItemId,
                RequiredQuantity = Quantities.RequiredForNext(
                    request.PlannedQuantity, others.Sum(Makes), OthersRequire(part), part, bom.BaseQuantity, part.ComponentItem, fractions),
            })],
            ProductionOrderOperations = [.. steps.Select(step => new ProductionOrderOperation
            {
                RoutingId = routing.RoutingId,
                RoutingOperationId = step.RoutingOperationId,
                PlannedSetupMinutes = step.SetupMinutes,
                PlannedRunMinutes = decimal.Round(step.RunMinutesPerUnit * request.PlannedQuantity, 2, MidpointRounding.AwayFromZero),
                Status = OrderStatus.Waiting,
            })],
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(order.ProductionOrderId, cancellationToken);
    }

    public async Task<ProductionOrderDetails> HandleAsync(ReleaseOrder command, CancellationToken cancellationToken)
    {
        var order = await LockOrderAsync(command.ProductionOrderId, cancellationToken);
        Ensure(order, OrderStatus.Planned, ManufacturingErrors.OrderNotPlanned); // MFG-13
        order.Status = OrderStatus.Released;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(order.ProductionOrderId, cancellationToken);
    }

    public async Task<ProductionOrderDetails> HandleAsync(StartOrder command, CancellationToken cancellationToken)
    {
        var order = await LockOrderAsync(command.ProductionOrderId, cancellationToken);
        Ensure(order, OrderStatus.Released, ManufacturingErrors.OrderNotReleased); // MFG-13
        var startedOn = command.StartedOn ?? Today;
        rules.EnsureNotInFuture(startedOn); // CORE-7
        // MFG-14: material issued while the order was released can't end up dated before its start. Issues lock the
        // order too, so none slips in meanwhile.
        var firstIssue = await db.MaterialMovements
            .Where(material => material.ProductionOrderId == order.ProductionOrderId && material.MovementType == "PROD_ISSUE")
            .MinAsync(material => (DateOnly?)material.StockMovement.MovedOn, cancellationToken);
        if (firstIssue is { } issuedOn && issuedOn < startedOn)
        {
            throw new ErpException(ManufacturingErrors.StartAfterMaterialIssued, order.OrderNo, Quantities.Day(issuedOn));
        }
        order.Status = OrderStatus.InProgress;
        order.ActualStartDate = startedOn; // starting needs a start date
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(order.ProductionOrderId, cancellationToken);
    }

    public async Task<ProductionOrderDetails> HandleAsync(CompleteOrder command, CancellationToken cancellationToken)
    {
        var order = await LockOrderAsync(command.ProductionOrderId, cancellationToken); // receipts lock it too, so none slips in
        Ensure(order, OrderStatus.InProgress, ManufacturingErrors.OrderNotInProgress); // MFG-13: completed orders aren't reopened
        if (order.ReceivedQuantity == 0)
        {
            throw new ErpException(ManufacturingErrors.NothingReceived, order.OrderNo);
        }
        var finishedOn = command.FinishedOn ?? Today;
        rules.EnsureNotInFuture(finishedOn); // CORE-7
        if (finishedOn < order.ActualStartDate)
        {
            throw new ErpException(ManufacturingErrors.FinishBeforeStart);
        }
        // Goods were made by the day they were received, so the order can't have finished before its last receipt.
        var lastReceipt = await db.ProductionReceipts.Where(receipt => receipt.ProductionOrderId == order.ProductionOrderId)
            .MaxAsync(receipt => (DateOnly?)receipt.StockMovement.MovedOn, cancellationToken);
        if (finishedOn < lastReceipt)
        {
            throw new ErpException(ManufacturingErrors.FinishBeforeReceipt, order.OrderNo, Quantities.Day(lastReceipt.Value));
        }
        order.Status = OrderStatus.Completed;
        order.ActualFinishDate = finishedOn; // completing needs a finish date
        // MFG-10: a completed order takes up its plan line at what it received, so what it didn't make can be ordered again.
        var unmade = order.PlannedQuantity - order.ReceivedQuantity;
        if (unmade > 0)
        {
            await db.ProductionPlanLines.Where(line => line.ProductionPlanLineId == order.ProductionPlanLineId)
                .ExecuteUpdateAsync(set => set.SetProperty(line => line.AssignedQuantity, line => line.AssignedQuantity - unmade), cancellationToken);
        }
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(order.ProductionOrderId, cancellationToken);
    }

    public async Task<ProductionOrderDetails> HandleAsync(HandOverOrder command, CancellationToken cancellationToken)
    {
        var order = await LockOrderAsync(command.ProductionOrderId, cancellationToken);
        if (!ProductionOrderStatus.Unfinished.Contains(order.Status))
        {
            throw new ErpException(ManufacturingErrors.OrderFinished, order.OrderNo);
        }
        if (!await employees.IsActiveAsync(command.EmployeeId, cancellationToken)) // locks the employee, so HR can't make them leave meanwhile
        {
            throw new ErpException(ManufacturingErrors.ResponsibleNotActive, command.EmployeeId);
        }
        order.ResponsibleEmployeeId = command.EmployeeId;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(order.ProductionOrderId, cancellationToken);
    }

    public async Task<ProductionOrderDetails> HandleAsync(StartOperation command, CancellationToken cancellationToken)
    {
        var (order, operation) = await OperationAsync(command.ProductionOrderId, command.OrderOperationId, cancellationToken);
        if (operation.Status != OrderStatus.Waiting)
        {
            throw new ErpException(ManufacturingErrors.OperationNotWaiting, await OperationNameAsync(operation, cancellationToken));
        }
        // Steps run in routing order: one starts once the step before it has started, so they can overlap.
        if (await PreviousAsync(operation, cancellationToken) is { } previous && previous.Status == OrderStatus.Waiting)
        {
            throw new ErpException(ManufacturingErrors.PreviousOperationNotStarted, await OperationNameAsync(operation, cancellationToken), previous.Name);
        }
        operation.Status = OrderStatus.InProgress;
        operation.OperatorId = user.EmployeeId;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(order.ProductionOrderId, cancellationToken);
    }

    public async Task<ProductionOrderDetails> HandleAsync(CompleteOperation command, CancellationToken cancellationToken)
    {
        var (order, operation) = await OperationAsync(command.ProductionOrderId, command.OrderOperationId, cancellationToken);
        if (operation.Status != OrderStatus.InProgress)
        {
            throw new ErpException(ManufacturingErrors.OperationNotStarted, await OperationNameAsync(operation, cancellationToken));
        }
        // ... and is completed once the step before it is.
        if (await PreviousAsync(operation, cancellationToken) is { } previous && previous.Status != OrderStatus.Completed)
        {
            throw new ErpException(ManufacturingErrors.PreviousOperationNotCompleted, await OperationNameAsync(operation, cancellationToken), previous.Name);
        }
        operation.Status = OrderStatus.Completed;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(order.ProductionOrderId, cancellationToken);
    }

    /// <summary>
    /// An operation of an order in progress, locked for changing. The order is locked FOR SHARE, so it can't be
    /// completed meanwhile. Operations are only recorded: they don't hold up receipts or completing the order.
    /// </summary>
    private async Task<(ProductionOrder Order, ProductionOrderOperation Operation)> OperationAsync(int orderId, int operationId, CancellationToken cancellationToken)
    {
        var order = (await db.ProductionOrders
                .FromSql($"SELECT * FROM production.production_order WHERE production_order_id = {orderId} FOR SHARE")
                .AsNoTracking()
                .ToListAsync(cancellationToken)).SingleOrDefault()
            ?? throw new ErpException(ManufacturingErrors.ProductionOrderNotFound, orderId);
        var operation = (await db.ProductionOrderOperations
                .FromSql($"SELECT * FROM production.production_order_operation WHERE production_order_operation_id = {operationId} AND production_order_id = {orderId} FOR NO KEY UPDATE")
                .ToListAsync(cancellationToken)).SingleOrDefault()
            ?? throw new ErpException(ManufacturingErrors.OrderOperationNotFound, orderId, operationId);
        Ensure(order, OrderStatus.InProgress, ManufacturingErrors.OrderNotInProgress);
        return (order, operation);
    }

    /// <summary>
    /// The order's step just before this one in its routing, or null for the first. Statuses only move forward, so a
    /// stale read can only refuse a step that would have been allowed a moment later.
    /// </summary>
    private async Task<PreviousStep?> PreviousAsync(ProductionOrderOperation operation, CancellationToken cancellationToken)
    {
        var number = await db.RoutingOperations.Where(step => step.RoutingOperationId == operation.RoutingOperationId)
            .Select(step => step.OperationNo).SingleAsync(cancellationToken);
        return await db.ProductionOrderOperations.AsNoTracking()
            .Where(other => other.ProductionOrderId == operation.ProductionOrderId && other.RoutingOperation.OperationNo < number)
            .OrderByDescending(other => other.RoutingOperation.OperationNo)
            .Select(other => new PreviousStep(other.RoutingOperation.OperationName, other.Status))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private sealed record PreviousStep(string Name, string Status);

    private Task<string> OperationNameAsync(ProductionOrderOperation operation, CancellationToken cancellationToken) =>
        db.RoutingOperations.Where(step => step.RoutingOperationId == operation.RoutingOperationId).Select(step => step.OperationName).SingleAsync(cancellationToken);

    private static void Ensure(ProductionOrder order, string status, ErpError otherwise)
    {
        if (order.Status != status)
        {
            throw new ErpException(otherwise, order.OrderNo);
        }
    }

    private async Task<ProductionOrder> LockOrderAsync(int orderId, CancellationToken cancellationToken) =>
        await db.LockOrderAsync(orderId, cancellationToken);

    /// <summary>
    /// The next order number of the planned start's year: UE-2027-0001, UE-2027-0002, … continuing the sample data's
    /// series. Orders being created take turns, so two never get the same number.
    /// </summary>
    private async Task<string> NextOrderNoAsync(int year, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('production.order numbers'))", cancellationToken);
        var prefix = $"UE-{year:D4}-";
        var used = await db.ProductionOrders.Where(order => order.OrderNo.StartsWith(prefix)).Select(order => order.OrderNo).ToListAsync(cancellationToken);
        var last = used
            .Where(no => no.Length == prefix.Length + 4 && no[prefix.Length..].All(char.IsAsciiDigit))
            .Select(no => int.Parse(no[prefix.Length..], CultureInfo.InvariantCulture))
            .DefaultIfEmpty(0)
            .Max();
        return $"{prefix}{last + 1:D4}";
    }
}

internal static class OrderRows
{
    /// <summary>Loads a production order for changing and locks it until the command ends. 404 production_order_not_found.</summary>
    public static async Task<ProductionOrder> LockOrderAsync(this ManufacturingDbContext db, int orderId, CancellationToken cancellationToken) =>
        (await db.ProductionOrders
            .FromSql($"SELECT * FROM production.production_order WHERE production_order_id = {orderId} FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken)).SingleOrDefault()
        ?? throw new ErpException(ManufacturingErrors.ProductionOrderNotFound, orderId);
}
