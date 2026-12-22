using Erp.Sales.Errors;
using Erp.Sales.Features.Reports;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Sales.Controllers;

[ApiController]
[Route("api/weekly-sales")]
public sealed class WeeklySalesController(WeeklySalesReportQueries queries, ICurrentUser user) : ControllerBase
{
    /// <summary>Weekly confirmed order intake, excluding tax and grouped by currency; not invoiced revenue or cash.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(WeeklySalesReport), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<WeeklySalesReport> Get([FromQuery] string? weekStart, CancellationToken ct)
    {
        _ = user.EmployeeId;
        if (Request.Query.TryGetValue(nameof(weekStart), out var values) &&
            (values.Count != 1 || string.IsNullOrEmpty(weekStart)))
            throw new ErpException(SalesErrors.InvalidReportWeek);
        return queries.RunAsync(weekStart, ct);
    }
}
