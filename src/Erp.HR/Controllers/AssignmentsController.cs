using Erp.HR.Features;
using Erp.Shared.Commands;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;

namespace Erp.HR.Controllers;

[ApiController]
[Authorize(Policy = ErpPolicies.WriteHR)]
[Route("api/hr/assignments")]
public sealed class AssignmentsController(ICommandRunner commands, AssignmentQueries queries) : ControllerBase
{
    /// <summary>Active assignment choices, supervisors covering the start date, and employee history choices.</summary>
    [HttpGet("options")]
    public Task<AssignmentOptions> Options([FromQuery] DateOnly? startsOn, CancellationToken ct) => queries.OptionsAsync(startsOn, ct);

    /// <summary>Assignment history for one employee, including closed periods and their supervisors.</summary>
    [HttpGet("history/{employeeId:int}")]
    public Task<IReadOnlyList<AssignmentHistoryRow>> History(int employeeId, CancellationToken ct) => queries.HistoryAsync(employeeId, ct);

    /// <summary>Assigns an active employee and closes their previous assignment on the preceding day.</summary>
    [HttpPost]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<AssignmentSaved>> Create(AssignmentRequest input, CancellationToken ct)
    {
        var saved = await commands.ExecuteAsync(new SaveAssignment(input), ct);
        return CreatedAtAction(nameof(History), new { employeeId = saved.EmployeeId }, saved);
    }

    /// <summary>Loads the development demonstration screen. Its data endpoints still require HR or Admin.</summary>
    [AllowAnonymous]
    [HttpGet("/hr/assignments")]
    public IActionResult Demo([FromServices] IWebHostEnvironment environment)
    {
        if (!environment.IsDevelopment())
            return NotFound();
        var content = typeof(AssignmentsController).Assembly.GetManifestResourceStream("Erp.HR.Demo.Assignments.html");
        return content is null ? NotFound() : File(content, "text/html; charset=utf-8");
    }
    [AllowAnonymous]
    [HttpGet("/hr/assignment-history-report")]
    public IActionResult Report([FromServices] IWebHostEnvironment environment)
    {
        if (!environment.IsDevelopment())
            return NotFound();
        var content = typeof(AssignmentsController).Assembly.GetManifestResourceStream("Erp.HR.Demo.AssignmentHistoryReport.html");
        return content is null ? NotFound() : File(content, "text/html; charset=utf-8");
    }
}
