using Erp.Inventory.Features.Locations;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Inventory.Controllers;

/// <summary>Stores and warehouses that hold stock. Anyone signed in reads them; Admins manage them.</summary>
[ApiController]
[Route("api/stock-locations")]
public sealed class StockLocationsController(ICommandRunner commands, LocationQueries queries) : ControllerBase
{
    /// <summary>Locations by code. Retired ones only with includeInactive=true.</summary>
    [HttpGet]
    public Task<Paged<LocationDetails>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, bool includeInactive = false) =>
        queries.ListAsync(includeInactive, paging, cancellationToken);

    /// <summary>One location. 404 location_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<LocationDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>Adds a location. 409 location_code_taken.</summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.Admin)]
    public async Task<ActionResult<LocationDetails>> Create(LocationRequest body, CancellationToken cancellationToken)
    {
        var location = await commands.ExecuteAsync(new CreateLocation(body.LocationCode!, body.LocationName!, body.LocationType!), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = location.LocationId }, location);
    }

    /// <summary>Changes a location's code, name and type. 404 location_not_found, 409 location_code_taken.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = ErpPolicies.Admin)]
    public Task<LocationDetails> Update(int id, LocationRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new UpdateLocation(id, body.LocationCode!, body.LocationName!, body.LocationType!), cancellationToken);

    /// <summary>Retires a location: stock can no longer move there. 409 location_has_stock while it holds any.</summary>
    [HttpPost("{id:int}/deactivate")]
    [Authorize(Policy = ErpPolicies.Admin)]
    public Task<LocationDetails> Deactivate(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new SetLocationActive(id, false), cancellationToken);

    /// <summary>Brings a retired location back into use.</summary>
    [HttpPost("{id:int}/activate")]
    [Authorize(Policy = ErpPolicies.Admin)]
    public Task<LocationDetails> Activate(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new SetLocationActive(id, true), cancellationToken);
}
