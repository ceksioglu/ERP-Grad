using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Validation;

namespace Erp.HR.Features;

public sealed record ExpectedEmployeeDetails(
    [Required, StringLength(50)] string FirstName,
    [Required, StringLength(50)] string LastName,
    [StringLength(120)] string? Email,
    [StringLength(20)] string? Phone);

public sealed record EmployeeDetailsEditRequest(
    [Required, StringLength(50)] string FirstName,
    [Required, StringLength(50)] string LastName,
    [OptionalEmail, StringLength(120)] string? Email,
    [StringLength(20)] string? Phone,
    [Required] ExpectedEmployeeDetails Expected);

public sealed record EditEmployeeDetails(int EmployeeId, EmployeeDetailsEditRequest Request) : ICommand<Done>;

internal sealed class EditEmployeeDetailsHandler(IEmployees employees) : ICommandHandler<EditEmployeeDetails, Done>
{
    public async Task<Done> HandleAsync(EditEmployeeDetails command, CancellationToken cancellationToken)
    {
        var input = command.Request;
        await employees.UpdateAsync(command.EmployeeId, new EmployeeDetails(input.FirstName.Trim(), input.LastName.Trim(),
            Input.OrNull(input.Email), Input.OrNull(input.Phone)), cancellationToken,
            new EmployeeDetails(input.Expected.FirstName, input.Expected.LastName, input.Expected.Email, input.Expected.Phone));
        return Done.Value;
    }
}
