namespace Erp.Shared.Contracts.Core;

/// <summary>Checks current employee and sign-in account eligibility for the existing Sales write policy.</summary>
public interface IShipmentCompletionEligibility
{
    Task<bool> CanCompleteAsync(int employeeId, CancellationToken cancellationToken);
}
