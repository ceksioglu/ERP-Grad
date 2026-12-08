using System.Net;
using System.Net.Http.Json;
using Erp.Inventory.Features.Locations;
using Erp.Inventory.Features.Stock;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Inventory;

/// <summary>Stock locations: Admins add, rename, retire and bring back stores and warehouses.</summary>
public sealed class StockLocationTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Pieces = 2; // HM-0002

    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string NewCode() => $"T-{Random.Shared.Next(100_000_000):D8}";

    private Task<HttpResponseMessage> CountAsync(int location, decimal counted) =>
        admin.PostWithKeyAsync("/api/stock/adjustments", new { locationId = location, itemId = Pieces, countedQuantity = counted, reason = "Stock count" });

    [Fact]
    public async Task Admin_adds_renames_and_lists_a_location()
    {
        var code = NewCode();

        var created = await admin.PostAsJsonAsync("/api/stock-locations", new LocationRequest(code, "Kadıköy store", "STORE"), Cancel);
        var location = await created.ReadAsync<LocationDetails>();
        var renamed = await (await admin.PutAsJsonAsync($"/api/stock-locations/{location.LocationId}", new LocationRequest(code, "Kadıköy warehouse", "WAREHOUSE"), Cancel))
            .ReadAsync<LocationDetails>();
        var list = await admin.GetFromJsonAsync<Paged<LocationDetails>>("/api/stock-locations?pageSize=200", Cancel);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"/api/stock-locations/{location.LocationId}", created.Headers.Location?.AbsolutePath);
        Assert.Equal(("STORE", "Store", true), (location.LocationType, location.LocationTypeLabel, location.IsActive));
        Assert.Equal(("Kadıköy warehouse", "WAREHOUSE", "Warehouse"), (renamed.LocationName, renamed.LocationType, renamed.LocationTypeLabel));
        Assert.Contains(list!.Items, row => row.LocationId == location.LocationId);
    }

    [Fact]
    public async Task Codes_are_unique_and_types_are_STORE_or_WAREHOUSE()
    {
        var code = NewCode();
        await admin.PostAsJsonAsync("/api/stock-locations", new LocationRequest(code, "First", "STORE"), Cancel);

        var duplicate = await admin.PostAsJsonAsync("/api/stock-locations", new LocationRequest(code, "Second", "STORE"), Cancel);
        var shed = await admin.PostAsJsonAsync("/api/stock-locations", new LocationRequest(NewCode(), "Shed", "SHED"), Cancel);

        await duplicate.AssertProblemAsync(HttpStatusCode.Conflict, "location_code_taken");
        await shed.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
    }

    [Theory]
    [InlineData(ErpRoles.Production)]
    [InlineData(ErpRoles.Purchasing)]
    public async Task Only_admins_manage_locations(string role)
    {
        var response = await api.LoginAs(role).PostAsJsonAsync("/api/stock-locations", new LocationRequest(NewCode(), "Mine", "STORE"), Cancel);

        await response.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task A_location_is_retired_only_once_empty_and_then_takes_no_stock()
    {
        var location = await (await admin.PostAsJsonAsync("/api/stock-locations", new LocationRequest(NewCode(), "Pop-up store", "STORE"), Cancel))
            .ReadAsync<LocationDetails>();
        await CountAsync(location.LocationId, 5);

        var holding = await admin.PostAsync($"/api/stock-locations/{location.LocationId}/deactivate", null, Cancel);
        await CountAsync(location.LocationId, 0);
        var retired = await (await admin.PostAsync($"/api/stock-locations/{location.LocationId}/deactivate", null, Cancel)).ReadAsync<LocationDetails>();
        var count = await CountAsync(location.LocationId, 1);
        var active = await admin.GetFromJsonAsync<Paged<LocationDetails>>("/api/stock-locations?pageSize=200", Cancel);
        var all = await admin.GetFromJsonAsync<Paged<LocationDetails>>("/api/stock-locations?pageSize=200&includeInactive=true", Cancel);
        var back = await (await admin.PostAsync($"/api/stock-locations/{location.LocationId}/activate", null, Cancel)).ReadAsync<LocationDetails>();

        var problem = await holding.AssertProblemAsync(HttpStatusCode.Conflict, "location_has_stock");
        Assert.Contains(location.LocationCode, problem.GetProperty("title").GetString());
        Assert.False(retired.IsActive);
        await count.AssertProblemAsync(HttpStatusCode.Conflict, "location_inactive");
        Assert.DoesNotContain(active!.Items, row => row.LocationId == location.LocationId);
        Assert.Contains(all!.Items, row => row.LocationId == location.LocationId);
        Assert.True(back.IsActive);
        Assert.Equal(1m, (await (await CountAsync(location.LocationId, 1)).ReadAsync<StockCountResult>()).Difference);
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData("GET", "/api/stock-locations/99999")]
    [InlineData("POST", "/api/stock-locations/99999/deactivate")]
    public async Task Unknown_location_is_not_found(string method, string path)
    {
        var response = await admin.SendAsync(new HttpRequestMessage(new HttpMethod(method), path), Cancel);

        await response.AssertProblemAsync(HttpStatusCode.NotFound, "location_not_found");
    }
}
