namespace Erp.Shared.Contracts.Core;

/// <summary>Checks current employee and account eligibility for the existing Sales write policy.</summary>
/// <remarks>Owner: ceksioglu (Core). Used by Sales.</remarks>
public interface IShipmentCompletionEligibility
{
    Task<bool> CanCompleteAsync(int employeeId, CancellationToken cancellationToken);
}
