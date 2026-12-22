using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Validation;
using Microsoft.AspNetCore.Mvc;

namespace Erp.IntegrationTests.Foundation.TestApi;

/// <summary>
/// Endpoints that exist only in the integration tests, to exercise the command runner, error mapping and
/// validation with real database contexts. A module's controller looks the same: routes only, one command each.
/// </summary>
[ApiController]
[Route("test")]
public sealed class TestController(ICommandRunner commands) : ControllerBase
{
    /// <summary>An ordinary write: the Idempotency-Key header is optional.</summary>
    [HttpPost("departments")]
    public async Task<ActionResult<DepartmentCreated>> CreateDepartment(NewDepartment body, CancellationToken cancellationToken)
    {
        var created = await commands.ExecuteAsync(body.ToCommand(), cancellationToken);
        return Created($"/test/departments/{created.DepartmentId}", created);
    }

    /// <summary>A posting action: the Idempotency-Key header is required.</summary>
    [HttpPost("posted-departments")]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<DepartmentCreated>> PostDepartment(NewDepartment body, CancellationToken cancellationToken)
    {
        var created = await commands.ExecuteAsync(body.ToCommand(), cancellationToken);
        return Created($"/test/departments/{created.DepartmentId}", created);
    }

    [HttpPost("stock-movements")]
    public async Task<ActionResult<int>> PostMovement(PostMovement body, CancellationToken cancellationToken) =>
        Created("/test/stock-movements", await commands.ExecuteAsync(body, cancellationToken));

    [HttpPost("stock")]
    public async Task<IReadOnlyList<int>> PostStock(PostStock body, CancellationToken cancellationToken) =>
        await commands.ExecuteAsync(body, cancellationToken);

    [HttpPost("stock/{id:int}/reverse")]
    public async Task<int> ReverseStock(int id, ReverseStock body, CancellationToken cancellationToken) =>
        await commands.ExecuteAsync(body with { MovementId = id }, cancellationToken);

    [HttpPost("employees")]
    public async Task<CreatedEmployee> HireEmployee(EmployeeDetails body, CancellationToken cancellationToken) =>
        await commands.ExecuteAsync(new HireEmployee(body), cancellationToken);

    [HttpPut("employees/{id:int}")]
    public async Task<IActionResult> ChangeEmployee(int id, EmployeeDetails body, CancellationToken cancellationToken)
    {
        await commands.ExecuteAsync(new ChangeEmployee(id, body), cancellationToken);
        return NoContent();
    }

    [HttpPost("employees/{id:int}/active/{active:bool}")]
    public async Task<IActionResult> SetEmployeeActive(int id, bool active, CancellationToken cancellationToken)
    {
        await commands.ExecuteAsync(new SetEmployeeActive(id, active), cancellationToken);
        return NoContent();
    }

    [HttpPost("employees/{id:int}/leave")]
    public async Task<IActionResult> EmployeeLeaves(int id, CancellationToken cancellationToken)
    {
        await commands.ExecuteAsync(new EmployeeLeaves(id), cancellationToken);
        return NoContent();
    }

    [HttpPost("locks")]
    public async Task<int> LockDepartments(LockDepartments body, CancellationToken cancellationToken) =>
        await commands.ExecuteAsync(body, cancellationToken);

    [HttpPost("sql")]
    public async Task<int> RunSql(RunSql body, CancellationToken cancellationToken) =>
        await commands.ExecuteAsync(body, cancellationToken);

    [HttpPost("validation/class")]
    public ValidatedClass Validate(ValidatedClass body) => body;

    [HttpPost("validation/record")]
    public ValidatedRecord Validate(ValidatedRecord body) => body;

    [HttpPost("validation/texts")]
    public ValidatedTexts Validate(ValidatedTexts body) => body;
}

public sealed record NewDepartment(string Code, string Name, string? LocationCode = null, bool FailAfterWriting = false)
{
    public CreateDepartment ToCommand() => new(Code, Name, LocationCode, FailAfterWriting);
}

public sealed class ValidatedClass
{
    [Required]
    public string? ItemCode { get; init; }

    [Range(1, 999)]
    public int LineNo { get; init; }
}

public sealed record ValidatedRecord([Required] string? ItemCode, [Range(1, 999)] int LineNo);

/// <summary>
/// Attributes that ASP.NET has no translating adapter for ([OptionalEmail], [AllowedValues], [DeniedValues]), or that
/// come with an English message of their own ([EmailAddress], [AllowedValues], [DeniedValues]).
/// </summary>
public sealed record ValidatedTexts(
    [OptionalEmail] string? Email,
    [EmailAddress] string? WorkEmail,
    [AllowedValues("STORE", "WAREHOUSE")] string? LocationType,
    [DeniedValues("NONE")] string? Code);
