using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Routings;

/// <summary>Reads routings.</summary>
public sealed class RoutingQueries(ManufacturingDbContext db)
{
    /// <summary>Routings by item code and revision, optionally for one item or in one status.</summary>
    public async Task<Paged<RoutingSummary>> ListAsync(int? itemId, string? status, PageRequest paging, CancellationToken cancellationToken)
    {
        var page = await db.Routings.AsNoTracking()
            .Where(routing => itemId == null || routing.ItemId == itemId)
            .Where(routing => status == null || routing.Status == status)
            .OrderBy(routing => routing.Item.ItemCode).ThenBy(routing => routing.Revision.Length).ThenBy(routing => routing.Revision).ThenBy(routing => routing.RoutingId)
            .Select(routing => new
            {
                routing.RoutingId, routing.ItemId, routing.Item.ItemCode, routing.Item.ItemName, routing.Revision, routing.Status,
                OperationCount = routing.RoutingOperations.Count,
            })
            .ToPageAsync(paging, cancellationToken);
        return new Paged<RoutingSummary>(
            [.. page.Items.Select(routing => new RoutingSummary(
                routing.RoutingId, routing.ItemId, routing.ItemCode, routing.ItemName, routing.Revision, routing.Status,
                EngineeringStatus.Label(routing.Status), routing.OperationCount))],
            page.Page, page.PageSize, page.Total);
    }

    /// <summary>One routing with its operations, or 404 routing_not_found.</summary>
    public async Task<RoutingDetails> GetAsync(int routingId, CancellationToken cancellationToken)
    {
        var routing = await db.Routings.AsNoTracking()
            .Where(routing => routing.RoutingId == routingId)
            .Select(routing => new
            {
                routing.RoutingId, routing.ItemId, routing.Item.ItemCode, routing.Item.ItemName, routing.Revision, routing.Status,
                Operations = routing.RoutingOperations.OrderBy(operation => operation.OperationNo).Select(operation => new OperationDetails(
                    operation.RoutingOperationId, operation.OperationNo, operation.OperationName, operation.WorkCenterId,
                    operation.WorkCenter.WorkCenterCode, operation.WorkCenter.WorkCenterName, operation.SetupMinutes, operation.RunMinutesPerUnit)).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(ManufacturingErrors.RoutingNotFound, routingId);
        return new RoutingDetails(
            routing.RoutingId, routing.ItemId, routing.ItemCode, routing.ItemName, routing.Revision, routing.Status,
            EngineeringStatus.Label(routing.Status), routing.Operations);
    }
}
