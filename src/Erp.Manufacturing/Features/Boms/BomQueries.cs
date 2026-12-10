using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Resources;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Boms;

/// <summary>Reads BOMs.</summary>
public sealed class BomQueries(ManufacturingDbContext db)
{
    /// <summary>BOMs by item code and revision, optionally for one item, in one status, or in effect on a day.</summary>
    public async Task<Paged<BomSummary>> ListAsync(int? itemId, string? status, DateOnly? effectiveOn, PageRequest paging, CancellationToken cancellationToken)
    {
        var page = await db.Boms.AsNoTracking()
            .Where(bom => itemId == null || bom.ItemId == itemId)
            .Where(bom => status == null || bom.Status == status)
            .Where(bom => effectiveOn == null || (bom.EffectiveFrom <= effectiveOn && (bom.EffectiveTo == null || bom.EffectiveTo >= effectiveOn)))
            .OrderBy(bom => bom.Item.ItemCode).ThenBy(bom => bom.Revision.Length).ThenBy(bom => bom.Revision).ThenBy(bom => bom.BomId)
            .Select(bom => new
            {
                bom.BomId, bom.ItemId, bom.Item.ItemCode, bom.Item.ItemName, bom.Revision, bom.Status,
                bom.BaseQuantity, bom.EffectiveFrom, bom.EffectiveTo, LineCount = bom.BomLines.Count,
            })
            .ToPageAsync(paging, cancellationToken);
        return new Paged<BomSummary>(
            [.. page.Items.Select(bom => new BomSummary(
                bom.BomId, bom.ItemId, bom.ItemCode, bom.ItemName, bom.Revision, bom.Status, StatusLabel(bom.Status),
                bom.BaseQuantity, bom.EffectiveFrom, bom.EffectiveTo, bom.LineCount))],
            page.Page, page.PageSize, page.Total);
    }

    /// <summary>One BOM with its lines, or 404 bom_not_found.</summary>
    public async Task<BomDetails> GetAsync(int bomId, CancellationToken cancellationToken)
    {
        var bom = await db.Boms.AsNoTracking()
            .Where(bom => bom.BomId == bomId)
            .Select(bom => new
            {
                bom.BomId, bom.ItemId, bom.Item.ItemCode, bom.Item.ItemName, bom.Revision, bom.Status,
                bom.BaseQuantity, bom.EffectiveFrom, bom.EffectiveTo, bom.ApprovedBy,
                Lines = bom.BomLines.OrderBy(line => line.LineNo).Select(line => new
                {
                    line.BomLineId, line.LineNo, line.ComponentItemId, line.ComponentItem.ItemCode, line.ComponentItem.ItemName,
                    line.ComponentItem.UnitCode, line.QuantityPer, line.ScrapPercent,
                }).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(ManufacturingErrors.BomNotFound, bomId);
        return new BomDetails(
            bom.BomId, bom.ItemId, bom.ItemCode, bom.ItemName, bom.Revision, bom.Status, StatusLabel(bom.Status),
            bom.BaseQuantity, bom.EffectiveFrom, bom.EffectiveTo, bom.ApprovedBy,
            [.. bom.Lines.Select(line => new BomLineDetails(
                line.BomLineId, line.LineNo, line.ComponentItemId, line.ItemCode, line.ItemName, line.UnitCode, Labels.Unit(line.UnitCode),
                line.QuantityPer, line.ScrapPercent))]);
    }

    /// <summary>DRAFT, APPROVED or OBSOLETE in the caller's language. Routings use the same statuses.</summary>
    internal static string StatusLabel(string status) => Labels.Get("engineering_status", status);
}
