using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Boms;

/// <summary>
/// MFG-2: no item can be a component of itself at any depth. The lines of every BOM that isn't obsolete count,
/// drafts included, so a draft never holds a cycle and approving one can't create one.
/// </summary>
internal static class BomGraph
{
    /// <summary>
    /// Changes to BOM lines take turns, so two changes at once can't close a cycle between them. Take it first,
    /// before locking the BOM.
    /// </summary>
    public static Task LockGraphAsync(this ManufacturingDbContext db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('engineering.bom graph'))", cancellationToken);

    /// <summary>
    /// Refuses (409 bom_cycle) a line that puts <paramref name="component"/> into a BOM of <paramref name="parent"/>
    /// when that would close a cycle: the component is the parent, or the parent is already used, at some level, to
    /// make the component. Call it under <see cref="LockGraphAsync"/>, before the line is saved.
    /// </summary>
    public static async Task EnsureNoCycleAsync(this ManufacturingDbContext db, Item parent, Item component, CancellationToken cancellationToken)
    {
        // UNION, not UNION ALL: an item reached twice is walked once, so the query ends on any graph.
        var closesCycle = await db.Database.SqlQuery<bool>(
                $"""
                WITH RECURSIVE below (item_id) AS (
                    SELECT {component.ItemId}
                    UNION
                    SELECT line.component_item_id
                    FROM below
                    JOIN engineering.bom bom ON bom.item_id = below.item_id AND bom.status <> 'OBSOLETE'
                    JOIN engineering.bom_line line ON line.bom_id = bom.bom_id)
                SELECT EXISTS (SELECT 1 FROM below WHERE item_id = {parent.ItemId}) AS "Value"
                """)
            .ToListAsync(cancellationToken);
        if (closesCycle[0])
        {
            throw new ErpException(ManufacturingErrors.BomCycle, component.ItemCode, parent.ItemCode);
        }
    }
}
