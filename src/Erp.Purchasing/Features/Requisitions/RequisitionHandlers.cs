using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Purchasing.Features.Common;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Requisitions;

internal sealed class RequisitionHandlers(PurchasingDbContext db, ICurrentUser user, TimeProvider time, IPostingRules rules, RequisitionQueries queries)
    : ICommandHandler<CreateRequisition, RequisitionDetails>,
      ICommandHandler<AddRequisitionLine, RequisitionDetails>,
      ICommandHandler<RemoveRequisitionLine, RequisitionDetails>,
      ICommandHandler<ChangeRequisitionStatus, RequisitionDetails>
{
    public async Task<RequisitionDetails> HandleAsync(CreateRequisition command, CancellationToken cancellationToken)
    {
        var requisition = await CreateAsync(command.DepartmentId, null, command.RequiredBy, command.Priority, "DRAFT", command.Notes, command.Lines, cancellationToken);
        return await queries.GetAsync(requisition.RequisitionId, cancellationToken);
    }

    /// <summary>A new requisition and its lines; shared with <see cref="RequisitionService"/>.</summary>
    internal async Task<PurchaseRequisition> CreateAsync(
        int departmentId, int? productionPlanId, DateOnly requiredBy, string priority, string status, string? notes,
        IReadOnlyList<RequisitionLineRequest> lines, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        if (requiredBy < today)
        {
            throw new ErpException(PurchasingErrors.RequisitionDatesInvalid);
        }
        await db.EnsureActiveDepartmentAsync(departmentId, cancellationToken);
        await CheckLinesAsync(lines, cancellationToken);
        var requisition = new PurchaseRequisition
        {
            RequisitionNo = await db.NextNumberAsync(NumberSeries.Requisition, today, cancellationToken),
            DepartmentId = departmentId,
            ProductionPlanId = productionPlanId,
            RequestedBy = user.EmployeeId,
            RequestedOn = today,
            RequiredBy = requiredBy,
            Priority = priority,
            Status = status,
            Notes = notes,
        };
        var lineNo = 0;
        foreach (var line in lines)
        {
            requisition.PurchaseRequisitionLines.Add(NewLine(++lineNo, line));
        }
        db.PurchaseRequisitions.Add(requisition);
        await db.SaveChangesAsync(cancellationToken);
        return requisition;
    }

    public async Task<RequisitionDetails> HandleAsync(AddRequisitionLine command, CancellationToken cancellationToken)
    {
        var requisition = await LockAsync(command.RequisitionId, cancellationToken);
        EnsureDraft(requisition);
        await CheckLinesAsync([command.Line], cancellationToken);
        var last = await db.PurchaseRequisitionLines.Where(l => l.RequisitionId == requisition.RequisitionId)
            .MaxAsync(l => (int?)l.LineNo, cancellationToken);
        var line = NewLine((last ?? 0) + 1, command.Line);
        line.RequisitionId = requisition.RequisitionId;
        db.PurchaseRequisitionLines.Add(line);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(requisition.RequisitionId, cancellationToken);
    }

    public async Task<RequisitionDetails> HandleAsync(RemoveRequisitionLine command, CancellationToken cancellationToken)
    {
        var requisition = await LockAsync(command.RequisitionId, cancellationToken);
        EnsureDraft(requisition);
        var line = await db.PurchaseRequisitionLines
            .SingleOrDefaultAsync(l => l.RequisitionId == requisition.RequisitionId && l.RequisitionLineId == command.RequisitionLineId, cancellationToken)
            ?? throw new ErpException(PurchasingErrors.RequisitionLineNotFound, command.RequisitionLineId);
        db.PurchaseRequisitionLines.Remove(line);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(requisition.RequisitionId, cancellationToken);
    }

    public async Task<RequisitionDetails> HandleAsync(ChangeRequisitionStatus command, CancellationToken cancellationToken)
    {
        var requisition = await LockAsync(command.RequisitionId, cancellationToken);
        switch (command.Action)
        {
            case RequisitionAction.Submit:
                EnsureDraft(requisition);
                var itemIds = await db.PurchaseRequisitionLines.Where(l => l.RequisitionId == requisition.RequisitionId)
                    .Select(l => l.ItemId).ToListAsync(cancellationToken);
                if (itemIds.Count == 0)
                {
                    throw new ErpException(PurchasingErrors.RequisitionEmpty, requisition.RequisitionNo);
                }
                await db.EnsurePurchasableAsync(itemIds, cancellationToken); // PUR-1: items may have changed since the draft
                requisition.Status = "SUBMITTED";
                break;
            case RequisitionAction.Approve or RequisitionAction.Reject:
                if (requisition.Status != "SUBMITTED")
                {
                    throw new ErpException(PurchasingErrors.RequisitionNotSubmitted, requisition.RequisitionNo, requisition.Status);
                }
                if (command.Action == RequisitionAction.Approve)
                {
                    requisition.Status = "APPROVED";
                    requisition.ApprovedBy = user.EmployeeId; // PUR-3
                }
                else
                {
                    requisition.Status = "REJECTED";
                }
                break;
            case RequisitionAction.Cancel:
                if (requisition.Status is not ("DRAFT" or "SUBMITTED"))
                {
                    throw new ErpException(PurchasingErrors.RequisitionCannotBeCancelled, requisition.RequisitionNo, requisition.Status);
                }
                requisition.Status = "CANCELLED";
                break;
        }
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(requisition.RequisitionId, cancellationToken);
    }

    private async Task<PurchaseRequisition> LockAsync(int requisitionId, CancellationToken cancellationToken) =>
        await db.PurchaseRequisitions
            .FromSql($"SELECT * FROM purchasing.purchase_requisition WHERE requisition_id = {requisitionId} FOR NO KEY UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(PurchasingErrors.RequisitionNotFound, requisitionId);

    private static void EnsureDraft(PurchaseRequisition requisition)
    {
        if (requisition.Status != "DRAFT")
        {
            throw new ErpException(PurchasingErrors.RequisitionNotDraft, requisition.RequisitionNo, requisition.Status);
        }
    }

    private async Task CheckLinesAsync(IReadOnlyList<RequisitionLineRequest> lines, CancellationToken cancellationToken)
    {
        Money.EnsureCents([.. lines.Select(l => l.EstimatedUnitCost).OfType<decimal>()]);
        await db.EnsurePurchasableAsync(lines.Select(l => l.ItemId!.Value), cancellationToken); // PUR-1
        await rules.EnsureWholeQuantitiesAsync([.. lines.Select(l => new ItemQuantity(l.ItemId!.Value, l.Quantity))], cancellationToken); // CORE-6
    }

    private static PurchaseRequisitionLine NewLine(int lineNo, RequisitionLineRequest line) => new()
    {
        LineNo = lineNo,
        ItemId = line.ItemId!.Value,
        Quantity = line.Quantity,
        EstimatedUnitCost = line.EstimatedUnitCost,
    };
}
