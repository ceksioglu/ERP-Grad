using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Plans;

/// <summary>What one line of a plan needs of one component (planning.material_requirement).</summary>
internal sealed record Requirement(ProductionPlanLine Line, int ComponentItemId, decimal Gross, DateOnly NeededBy);

/// <summary>
/// One component across the whole plan: how much its lines need, what's in stock and how much of that other plans
/// claim, what the plan makes of it, and what has to be bought. Needed by is the first day it's needed, short from the
/// first day there isn't enough of it.
/// </summary>
internal sealed record ComponentNeed(
    Item Item, decimal Gross, decimal OnHand, decimal Claimed, decimal PlannedProduction, decimal ToBuy, DateOnly NeededBy, DateOnly? ShortFrom);

/// <summary>An item's stock on hand across all locations, and how much of it other plans claim (P-4).</summary>
internal sealed record PlanningStock(int ItemId, decimal OnHand, decimal Claimed)
{
    /// <summary>What a plan can count on: the stock on hand less the claims, never below nothing.</summary>
    public static decimal Free(decimal onHand, decimal claimed) => Math.Max(0, onHand - claimed);
}

/// <summary>How much of a component is missing on the day the most is, and the first day any is.</summary>
internal sealed record Shortage(decimal Quantity, DateOnly From);

/// <summary>What approving the plan does: the lines it adds, the requirements and stock it saves, and what to buy.</summary>
internal sealed record Explosion(IReadOnlyList<ProductionPlanLine> NewLines, IReadOnlyList<Requirement> Requirements, IReadOnlyList<ComponentNeed> Components);

/// <summary>
/// Works out a plan's material requirements through every level of its BOMs (backend-rules.md, "Calculations"). It only
/// reads: the draft's requirement preview runs it as it is, and approval runs it after locking what it reads.
/// <list type="number">
/// <item>Each line needs, of each component of the approved BOM in effect on its start,
/// <c>planned_quantity * quantity_per * (1 + scrap_percent / 100) / base_quantity</c>, rounded up as one production order
/// for the whole line rounds it (<see cref="Quantities.RequiredFor"/>), by its start.</item>
/// <item>Components are netted in BOM level order, so all of an item's demand is known before it's netted: what its lines
/// need, minus the stock used for planning, minus what the plan's own lines make of it for stock. A line only counts for
/// days after it finishes, so the shortage is that of the day the most is missing. The stock used for planning is the
/// stock on hand across all locations, less what other approved plans claim of it (see <see cref="StockAsync"/>), and
/// counts once for the whole plan.</item>
/// <item>A short item is made if it can be: a new line finishes the day before the first day it's short, and starts the
/// item's lead time earlier; its own components are then needed too. That takes an approved routing, an approved BOM
/// in effect on the day the line starts, and a start inside the plan period (MFG-5). Otherwise a purchasable item is
/// bought. Quantities round up, to whole units where the unit has no fractions.</item>
/// </list>
/// Every line, added ones included, needs an approved BOM in effect on its start and an approved routing.
/// </summary>
internal sealed class PlanExplosion(ManufacturingDbContext db)
{
    /// <param name="plan">The plan.</param>
    /// <param name="lines">Its lines.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <param name="lockItems">
    /// True for approval: every item the plan's BOMs reach is locked FOR SHARE, in id order, before it's read, so none can
    /// be retired or lose a role between the make-or-buy decision and the commit (backend-rules.md rule 2).
    /// </param>
    public async Task<Explosion> RunAsync(ProductionPlan plan, IReadOnlyList<ProductionPlanLine> lines, CancellationToken cancellationToken, bool lockItems = false)
    {
        if (lines.Count == 0)
        {
            throw new ErpException(ManufacturingErrors.PlanHasNoLines, plan.PlanNo);
        }
        var boms = await db.Boms.AsNoTracking().Where(bom => bom.Status == EngineeringStatus.Approved).Include(bom => bom.BomLines).ToListAsync(cancellationToken);
        var bomsByItem = boms.ToLookup(bom => bom.ItemId);
        var routed = (await db.Routings.Where(routing => routing.Status == EngineeringStatus.Approved).Select(routing => routing.ItemId).ToListAsync(cancellationToken))
            .ToHashSet();

        // BOM levels over every approved BOM: a component is always deeper than anything it goes into. Approved BOMs
        // have no cycles (MFG-2), so the walk ends.
        var parts = boms.GroupBy(bom => bom.ItemId)
            .ToDictionary(group => group.Key, group => group.SelectMany(bom => bom.BomLines).Select(line => line.ComponentItemId).Distinct().ToList());
        var level = new Dictionary<int, int>();
        void Visit(int itemId, int depth)
        {
            if (level.TryGetValue(itemId, out var known) && known >= depth)
            {
                return;
            }
            level[itemId] = depth;
            foreach (var part in parts.GetValueOrDefault(itemId) ?? [])
            {
                Visit(part, depth + 1);
            }
        }
        foreach (var line in lines)
        {
            Visit(line.ItemId, 0);
        }

        // Every item the plan can need is now known: the lines' items and everything below them.
        if (lockItems)
        {
            var reached = level.Keys.Order().ToArray();
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM core.item WHERE item_id = ANY({reached}) ORDER BY item_id FOR SHARE", cancellationToken);
        }
        var items = await db.Items.AsNoTracking().ToDictionaryAsync(item => item.ItemId, cancellationToken);
        var fractions = await db.UnitOfMeasures.AsNoTracking().ToDictionaryAsync(unit => unit.UnitCode, unit => unit.AllowsFractions, cancellationToken);
        var stocks = await StockAsync(plan.ProductionPlanId, [.. level.Keys.Order()], cancellationToken);

        var requirements = new List<Requirement>();
        var demand = new Dictionary<int, List<(decimal Quantity, DateOnly NeededBy)>>();
        void Explode(ProductionPlanLine line, Bom bom)
        {
            foreach (var part in bom.BomLines.OrderBy(part => part.LineNo))
            {
                var gross = Quantities.RequiredFor(line.PlannedQuantity, part, bom.BaseQuantity, items[part.ComponentItemId], fractions);
                requirements.Add(new Requirement(line, part.ComponentItemId, gross, line.PlannedStartDate));
                if (!demand.TryGetValue(part.ComponentItemId, out var needs))
                {
                    demand[part.ComponentItemId] = needs = [];
                }
                needs.Add((gross, line.PlannedStartDate));
            }
        }
        Bom? BomOn(int itemId, DateOnly day) =>
            bomsByItem[itemId].SingleOrDefault(bom => bom.EffectiveFrom <= day && (bom.EffectiveTo == null || bom.EffectiveTo >= day));
        Bom Makeable(Item item, DateOnly start)
        {
            var bom = BomOn(item.ItemId, start) ?? throw new ErpException(ManufacturingErrors.NoBomInEffect, item.ItemCode, Quantities.Day(start));
            return routed.Contains(item.ItemId) ? bom : throw new ErpException(ManufacturingErrors.NoApprovedRouting, item.ItemCode);
        }

        foreach (var line in lines.OrderBy(line => line.LineNo))
        {
            var item = items[line.ItemId];
            if (!item.IsActive)
            {
                throw new ErpException(ManufacturingErrors.ItemInactive, item.ItemCode);
            }
            if (!item.IsManufacturable)
            {
                throw new ErpException(ManufacturingErrors.ItemNotManufacturable, item.ItemCode); // MFG-1
            }
            Explode(line, Makeable(item, line.PlannedStartDate));
        }

        var forStock = lines.Where(line => line.SalesOrderLineId == null).ToLookup(line => line.ItemId);
        var newLines = new List<ProductionPlanLine>();
        var components = new List<ComponentNeed>();
        var nextLineNo = lines.Max(line => line.LineNo) + 1;
        var netted = new HashSet<int>();
        // New lines only add demand for deeper items, so taking the shallowest item left is always safe.
        while (demand.Keys.Where(itemId => !netted.Contains(itemId)).OrderBy(itemId => level[itemId]).ThenBy(itemId => itemId).ToList() is [var itemId, ..])
        {
            netted.Add(itemId);
            var item = items[itemId];
            var needs = demand[itemId];
            var gross = needs.Sum(need => need.Quantity);
            var neededBy = needs.Min(need => need.NeededBy);
            var stock = stocks.GetValueOrDefault(itemId) ?? new PlanningStock(itemId, 0, 0);
            var planned = forStock[itemId].Sum(line => line.PlannedQuantity);
            var (made, bought) = (0m, 0m);
            var shortage = ShortageOf(needs, PlanningStock.Free(stock.OnHand, stock.Claimed), forStock[itemId]);
            if (shortage is not null)
            {
                var finish = shortage.From.AddDays(-1);
                var start = finish.AddDays(-(item.LeadTimeDays ?? 0));
                // Make or buy is decided on the day production would start, because that's when the new line needs its BOM.
                // A part that can't be made then, for want of a BOM in effect or an approved routing, is bought if it can
                // be. If it can't, but has a BOM by the day it's short, it fails below on what it's missing. So is a part
                // that would have to start before the plan period (MFG-5): bought if it can be, else refused.
                var canBeMade = BomOn(itemId, start) is not null && routed.Contains(itemId);
                var hasBom = BomOn(itemId, start) is not null || BomOn(itemId, shortage.From) is not null;
                var makeable = item is { IsActive: true, IsManufacturable: true } && (canBeMade || (hasBom && !item.IsPurchasable));
                var startsInPeriod = start >= plan.PeriodStart;
                if (makeable && (startsInPeriod || !item.IsPurchasable))
                {
                    if (!startsInPeriod)
                    {
                        throw new ErpException(ManufacturingErrors.SubAssemblyBeforePeriod, item.ItemCode, Quantities.Day(start), Quantities.Day(plan.PeriodStart)); // MFG-5
                    }
                    made = Quantities.RoundUp(shortage.Quantity, item, fractions);
                    var line = new ProductionPlanLine
                    {
                        ProductionPlanId = plan.ProductionPlanId,
                        LineNo = nextLineNo++,
                        ItemId = itemId,
                        PlannedQuantity = made,
                        PlannedStartDate = start,
                        PlannedFinishDate = finish,
                    };
                    newLines.Add(line);
                    Explode(line, Makeable(item, start));
                }
                else if (item is { IsActive: true, IsPurchasable: true })
                {
                    bought = Quantities.RoundUp(shortage.Quantity, item, fractions);
                }
                else
                {
                    throw new ErpException(ManufacturingErrors.ShortageCannotBeSupplied, item.ItemCode, Quantities.Day(shortage.From));
                }
            }
            components.Add(new ComponentNeed(item, gross, stock.OnHand, stock.Claimed, planned + made, bought, neededBy, shortage?.From));
        }
        return new Explosion(newLines, requirements, components);
    }

    /// <summary>
    /// For each item, the stock on hand across all locations and how much of it other approved plans claim (P-4,
    /// backend-rules.md "Stock used for planning"), read in one statement so both come from the same moment. A plan
    /// claims what its lines still need of an item and haven't been issued, less what its own lines will still make of
    /// it, never below nothing:
    /// <list type="bullet">
    /// <item>needs: the part of each line's requirement no production order has taken yet, in proportion to what's left of
    /// the line, plus what its unfinished orders' components still need (required less issued);</item>
    /// <item>makes: what's left of its lines for the item, plus what its unfinished orders for it haven't received. Only
    /// lines for stock count, as in the plan's own netting: what a line makes for a customer order goes to that customer.</item>
    /// </list>
    /// A plan that makes part of what it needs claims only the rest, so other plans don't make or buy again what sits in
    /// stock waiting for it. Closed plans have no unfinished orders, so they claim nothing. Open purchase orders aren't
    /// counted.
    /// </summary>
    private async Task<Dictionary<int, PlanningStock>> StockAsync(int planId, int[] itemIds, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<PlanningStock>(
                $"""
                WITH other_line AS (
                    SELECT l.* FROM planning.production_plan_line l
                    JOIN planning.production_plan p ON p.production_plan_id = l.production_plan_id
                    WHERE p.status = 'APPROVED' AND p.production_plan_id <> {planId}
                ),
                open_order AS (
                    SELECT o.*, l.production_plan_id, l.sales_order_line_id FROM production.production_order o
                    JOIN other_line l ON l.production_plan_line_id = o.production_plan_line_id
                    WHERE o.status IN ('PLANNED', 'RELEASED', 'IN_PROGRESS')
                ),
                per_plan AS (
                    SELECT production_plan_id, item_id, SUM(quantity) AS net FROM (
                        SELECT l.production_plan_id, r.component_item_id AS item_id,
                               r.gross_requirement * (l.planned_quantity - l.assigned_quantity) / l.planned_quantity AS quantity
                        FROM planning.material_requirement r
                        JOIN other_line l ON l.production_plan_line_id = r.production_plan_line_id
                        UNION ALL
                        SELECT o.production_plan_id, c.component_item_id, c.required_quantity - c.issued_quantity
                        FROM production.production_order_component c
                        JOIN open_order o ON o.production_order_id = c.production_order_id
                        UNION ALL
                        SELECT production_plan_id, item_id, -(planned_quantity - assigned_quantity) FROM other_line WHERE sales_order_line_id IS NULL
                        UNION ALL
                        SELECT production_plan_id, item_id, -(planned_quantity - received_quantity) FROM open_order WHERE sales_order_line_id IS NULL
                    ) parts
                    WHERE item_id = ANY ({itemIds})
                    GROUP BY production_plan_id, item_id
                )
                SELECT i.item_id AS "ItemId",
                       COALESCE((SELECT SUM(b.quantity_on_hand) FROM inventory.stock_balance b WHERE b.item_id = i.item_id), 0) AS "OnHand",
                       ROUND(COALESCE((SELECT SUM(GREATEST(p.net, 0)) FROM per_plan p WHERE p.item_id = i.item_id), 0), 4) AS "Claimed"
                FROM unnest({itemIds}) AS i(item_id)
                """)
            .ToDictionaryAsync(stock => stock.ItemId, cancellationToken);

    /// <summary>
    /// What a component is short of, or null if there's always enough. A day is short of what's needed up to it, less the
    /// stock, less what the plan's own lines have finished making for stock before it. Supplying the most any day is short
    /// of by the first short day covers every later one.
    /// </summary>
    internal static Shortage? ShortageOf(
        IReadOnlyCollection<(decimal Quantity, DateOnly NeededBy)> needs, decimal stock, IEnumerable<ProductionPlanLine> forStock)
    {
        var made = forStock.ToList();
        var missing = needs.Select(need => need.NeededBy).Distinct().Order()
            .Select(day => new Shortage(
                needs.Where(need => need.NeededBy <= day).Sum(need => need.Quantity)
                    - stock
                    - made.Where(line => line.PlannedFinishDate < day).Sum(line => line.PlannedQuantity),
                day))
            .Where(day => day.Quantity > 0)
            .ToList();
        return missing is [var first, ..] ? new Shortage(missing.Max(day => day.Quantity), first.From) : null;
    }
}
