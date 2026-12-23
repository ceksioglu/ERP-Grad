using Erp.HR.Features;
using Erp.Shared.Commands;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.HR.Controllers;

[ApiController]
[Authorize(Policy = ErpPolicies.WriteHR)]
[Route("api/hr/employees/{employeeId:int}/details")]
public sealed class EmployeeDetailsController(ICommandRunner commands) : ControllerBase
{
    /// <summary>Corrects the name and contact details on an existing employee. Does not change employment or account access.</summary>
    [HttpPut]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Edit(int employeeId, EmployeeDetailsEditRequest input, CancellationToken cancellationToken)
    {
        await commands.ExecuteAsync(new EditEmployeeDetails(employeeId, input), cancellationToken);
        return NoContent();
    }
}
