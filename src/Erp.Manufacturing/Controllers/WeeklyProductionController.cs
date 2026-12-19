using System.ComponentModel.DataAnnotations;
using Erp.Manufacturing.Features.Reports;
using Erp.Shared.Queries;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Manufacturing.Controllers;

/// <summary>The weekly production report: planned against received, per item. Anyone signed in reads it.</summary>
[ApiController]
[Route("api/weekly-production")]
public sealed class WeeklyProductionController(WeeklyProductionQueries queries) : ControllerBase
{
    /// <summary>
    /// For the week from weekStart (a Monday) to the Sunday after, one row per item: what production orders planned to
    /// finish that week (cancelled ones left out), next to what was received from production that week, whichever week
    /// its order was planned for. An item planned but not received still gets a row. By item code. It runs
    /// database/reports/p2m/weekly-production.sql, as psql does. 400 week_start_not_monday.
    /// </summary>
    /// <param name="weekStart">The week's Monday.</param>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet]
    public Task<Paged<WeeklyProductionRow>> Get([Required] DateOnly? weekStart, [FromQuery] PageRequest paging, CancellationToken cancellationToken) =>
        queries.ListAsync(weekStart!.Value, paging, cancellationToken);
}
