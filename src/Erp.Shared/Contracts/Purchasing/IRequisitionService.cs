namespace Erp.Shared.Contracts.Purchasing;

/// <summary>
/// Turns material shortages into purchase requisitions, and withdraws them when their plan closes. Owner: ceksioglu
/// (Purchasing). Used by Manufacturing (MFG-23).
/// </summary>
public interface IRequisitionService
{
    /// <summary>
    /// Creates one purchase requisition for a production plan's shortages, linked by production_plan_id, requested
    /// by the signed-in employee, and returns its id. Purchasing chooses its number, department, priority and status.
    /// </summary>
    /// <param name="productionPlanId">The approved plan the shortages come from.</param>
    /// <param name="lines">What to buy: one line per item, each quantity positive.</param>
    /// <param name="requiredBy">When production needs the material.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<int> CreateForShortagesAsync(int productionPlanId, IReadOnlyList<ShortageLine> lines, DateOnly requiredBy, CancellationToken cancellationToken);

    /// <summary>
    /// Cancels a closed plan's requisitions Purchasing hasn't approved yet, with a note saying why: what they ask for isn't
    /// needed any more. Approved ones stay as they are, because Purchasing may already be ordering them.
    /// </summary>
    /// <param name="productionPlanId">The plan being closed.</param>
    /// <param name="planNo">Its number, for the note.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task WithdrawForPlanAsync(int productionPlanId, string planNo, CancellationToken cancellationToken);
}

/// <summary>How much more of an item a production plan needs than there is.</summary>
public sealed record ShortageLine(int ItemId, decimal Quantity);
