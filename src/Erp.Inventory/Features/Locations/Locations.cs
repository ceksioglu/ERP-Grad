using System.ComponentModel.DataAnnotations;
using Erp.Inventory.Data;
using Erp.Inventory.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Resources;
using Microsoft.EntityFrameworkCore;

namespace Erp.Inventory.Features.Locations;

/// <summary>A store or warehouse that holds stock.</summary>
/// <param name="LocationId">The location's id.</param>
/// <param name="LocationCode">The short code people use, such as DEPO-ANA.</param>
/// <param name="LocationName">Its name.</param>
/// <param name="LocationType">STORE or WAREHOUSE.</param>
/// <param name="LocationTypeLabel">The type, in the caller's language.</param>
/// <param name="IsActive">False once retired: stock can't move there.</param>
public sealed record LocationDetails(int LocationId, string LocationCode, string LocationName, string LocationType, string LocationTypeLabel, bool IsActive);

/// <param name="LocationCode">A short, unique code, such as DEPO-ANA.</param>
/// <param name="LocationName">The location's name.</param>
/// <param name="LocationType">STORE or WAREHOUSE.</param>
public sealed record LocationRequest(
    [Required, StringLength(24)] string? LocationCode,
    [Required, StringLength(100)] string? LocationName,
    [Required, AllowedValues("STORE", "WAREHOUSE")] string? LocationType);

public sealed record CreateLocation(string Code, string Name, string Type) : ICreateCommand<LocationDetails>;

public sealed record UpdateLocation(int LocationId, string Code, string Name, string Type) : ICommand<LocationDetails>;

/// <summary>Activates or retires a location. A location that still holds stock can't be retired.</summary>
public sealed record SetLocationActive(int LocationId, bool Active) : ICommand<LocationDetails>;

internal sealed class CreateLocationHandler(InventoryDbContext inventory, LocationQueries queries) : ICommandHandler<CreateLocation, LocationDetails>
{
    public async Task<LocationDetails> HandleAsync(CreateLocation command, CancellationToken cancellationToken)
    {
        var location = new StockLocation { LocationCode = command.Code, LocationName = command.Name, LocationType = command.Type, IsActive = true };
        inventory.StockLocations.Add(location);
        await inventory.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(location.LocationId, cancellationToken);
    }
}

internal sealed class UpdateLocationHandler(InventoryDbContext inventory, LocationQueries queries) : ICommandHandler<UpdateLocation, LocationDetails>
{
    public async Task<LocationDetails> HandleAsync(UpdateLocation command, CancellationToken cancellationToken)
    {
        var location = await inventory.LockLocationAsync(command.LocationId, cancellationToken);
        location.LocationCode = command.Code;
        location.LocationName = command.Name;
        location.LocationType = command.Type;
        await inventory.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(location.LocationId, cancellationToken);
    }
}

internal sealed class SetLocationActiveHandler(InventoryDbContext inventory, LocationQueries queries) : ICommandHandler<SetLocationActive, LocationDetails>
{
    public async Task<LocationDetails> HandleAsync(SetLocationActive command, CancellationToken cancellationToken)
    {
        // Postings hold the location shared until they end (IStockPosting), so after this lock the stock can't change.
        var location = await inventory.LockLocationAsync(command.LocationId, cancellationToken);
        if (!command.Active && await inventory.StockBalances.AnyAsync(balance => balance.LocationId == location.LocationId && balance.QuantityOnHand != 0, cancellationToken))
        {
            throw new ErpException(InventoryErrors.LocationHasStock, location.LocationCode);
        }
        location.IsActive = command.Active;
        await inventory.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(location.LocationId, cancellationToken);
    }
}

internal static class LocationRows
{
    /// <summary>Loads a location for changing and locks it until the command ends. 404 location_not_found.</summary>
    public static async Task<StockLocation> LockLocationAsync(this InventoryDbContext inventory, int locationId, CancellationToken cancellationToken) =>
        (await inventory.StockLocations
            .FromSql($"SELECT * FROM inventory.stock_location WHERE location_id = {locationId} FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken)).SingleOrDefault()
        ?? throw new ErpException(InventoryErrors.LocationNotFound, locationId);
}

/// <summary>Reads stock locations.</summary>
public sealed class LocationQueries(InventoryDbContext inventory)
{
    public async Task<Paged<LocationDetails>> ListAsync(bool includeInactive, PageRequest paging, CancellationToken cancellationToken)
    {
        var page = await inventory.StockLocations.AsNoTracking()
            .Where(location => includeInactive || location.IsActive)
            .OrderBy(location => location.LocationCode)
            .ToPageAsync(paging, cancellationToken);
        return new Paged<LocationDetails>([.. page.Items.Select(Details)], page.Page, page.PageSize, page.Total);
    }

    /// <summary>One location, or 404 location_not_found.</summary>
    public async Task<LocationDetails> GetAsync(int locationId, CancellationToken cancellationToken) =>
        Details(await inventory.StockLocations.AsNoTracking().SingleOrDefaultAsync(location => location.LocationId == locationId, cancellationToken)
                ?? throw new ErpException(InventoryErrors.LocationNotFound, locationId));

    private static LocationDetails Details(StockLocation location) => new(
        location.LocationId, location.LocationCode, location.LocationName, location.LocationType, Labels.LocationType(location.LocationType), location.IsActive);
}
