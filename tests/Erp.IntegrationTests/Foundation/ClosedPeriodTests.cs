using System.Net;
using System.Net.Http.Json;
using Erp.Core.Accounts;
using Erp.Core.Features.ClosedPeriods;
using Erp.IntegrationTests.Infrastructure;
using Erp.Inventory.Features.Locations;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Foundation;

// CORE-7 (P-9): nothing is posted on or before the closed-period date an Admin sets. The date only moves forward, so
// each class below has its own database (ErpApi per class), and a test that moves it is the only one that does.

/// <summary>Setting the closed-period date: who may, which days, and the record of each move.</summary>
public sealed class ClosedPeriodSettingTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private Task<HttpResponseMessage> CloseAsync(DateOnly day, HttpClient? client = null) =>
        (client ?? admin).PutAsJsonAsync("/api/closed-period", new ClosedPeriodRequest(day), Cancel);

    // The tests of this class share its database and run in any order. Only The_date_moves_only_forward... moves the date,
    // so it starts from no closed period, and the others check that they changed nothing.
    private Task<long> MovesAsync() => api.QueryAsync<long>("SELECT count(*) FROM core.closed_period");

    [Fact]
    [Trait("Rule", "CORE-7")]
    public async Task Only_an_Admin_closes_a_period()
    {
        var before = await MovesAsync();
        var production = await CloseAsync(Today.AddDays(-10), api.LoginAs(ErpRoles.Production));

        Assert.Equal(HttpStatusCode.Forbidden, production.StatusCode);
        Assert.Equal(before, await MovesAsync());
    }

    [Fact]
    [Trait("Rule", "CORE-7")]
    public async Task Today_and_later_stay_open()
    {
        var before = await MovesAsync();
        var today = await CloseAsync(Today);
        var tomorrow = await CloseAsync(Today.AddDays(1));

        await today.AssertProblemAsync(HttpStatusCode.BadRequest, "closed_period_not_past");
        await tomorrow.AssertProblemAsync(HttpStatusCode.BadRequest, "closed_period_not_past");
        Assert.Equal(before, await MovesAsync());
    }

    [Fact]
    [Trait("Rule", "CORE-7")]
    public async Task The_date_moves_only_forward_and_each_move_is_kept()
    {
        var first = Today.AddDays(-40);
        var second = Today.AddDays(-20);

        var empty = await admin.GetFromJsonAsync<ClosedPeriodDetails>("/api/closed-period", Cancel);
        var closed = await (await CloseAsync(first)).ReadAsync<ClosedPeriodDetails>();
        var moved = await (await CloseAsync(second)).ReadAsync<ClosedPeriodDetails>();
        var again = await (await CloseAsync(second)).ReadAsync<ClosedPeriodDetails>(); // the same day: nothing changes
        var backwards = await CloseAsync(first.AddDays(5));
        var read = await api.LoginAs(ErpRoles.Sales).GetFromJsonAsync<ClosedPeriodDetails>("/api/closed-period", Cancel); // anyone reads it

        Assert.Null(empty!.ClosedThrough);
        Assert.Empty(empty.Moves);
        Assert.Equal(first, closed.ClosedThrough);
        Assert.Equal(second, moved.ClosedThrough);
        await backwards.AssertProblemAsync(HttpStatusCode.Conflict, "closed_period_backwards");
        Assert.Equal(second, again.ClosedThrough);
        Assert.Equal(second, read!.ClosedThrough);
        Assert.Equal([second, first], read.Moves.Select(move => move.ClosedThrough)); // the latest first, once each
        var adminNo = DevelopmentUsers.For(ErpRoles.Admin).EmployeeNo;
        Assert.All(read.Moves, move => Assert.Equal(adminNo, move.ClosedByNo));
    }
}

/// <summary>
/// Which days can be closed around midnight. The answer says the last one, by the server's calendar, so that a browser in
/// another time zone offers the days the API takes.
/// </summary>
public sealed class ClosedPeriodDayTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Rule", "CORE-7")]
    public async Task The_last_day_that_can_be_closed_is_the_servers_yesterday()
    {
        // The same moment, on different days: the two servers' clocks are 26 hours apart.
        var token = await api.TokenAsync(DevelopmentUsers.For(ErpRoles.Admin).UserName, ErpApi.Password);
        await using var west = At(TimeSpan.FromHours(-12));
        await using var east = At(TimeSpan.FromHours(14));

        var inTheWest = await CloseTheLastDayAsync(west, token);
        var inTheEast = await CloseTheLastDayAsync(east, token);

        Assert.InRange(inTheEast.DayNumber - inTheWest.DayNumber, 1, 2);
    }

    /// <summary>Closes the last day the server says can be closed, once the day after it was refused.</summary>
    private static async Task<DateOnly> CloseTheLastDayAsync(WebApplicationFactory<Program> server, string token)
    {
        using var admin = server.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var last = (await admin.GetFromJsonAsync<ClosedPeriodDetails>("/api/closed-period", Cancel))!.LatestClosableDay;

        var tooLate = await admin.PutAsJsonAsync("/api/closed-period", new ClosedPeriodRequest(last.AddDays(1)), Cancel);
        var closed = await (await admin.PutAsJsonAsync("/api/closed-period", new ClosedPeriodRequest(last), Cancel)).ReadAsync<ClosedPeriodDetails>();

        await tooLate.AssertProblemAsync(HttpStatusCode.BadRequest, "closed_period_not_past");
        Assert.Equal((last, last), (closed.ClosedThrough, closed.LatestClosableDay));
        return last;
    }

    private WebApplicationFactory<Program> At(TimeSpan offset) => api.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(new ZonedTime(offset))));

    private sealed class ZonedTime(TimeSpan offset) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("Test", offset, "Test", "Test");
    }
}

/// <summary>Postings after a period is closed: dated in it, refused; dated after it, recorded.</summary>
public sealed class ClosedPeriodPostingTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Pieces = 2; // HM-0002, counted in pieces
    private const int Supplier = 2;

    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);
    private readonly HttpClient purchasing = api.LoginAs(ErpRoles.Purchasing);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private int shelf;

    private Task<HttpResponseMessage> CountAsync(DateOnly? on) =>
        admin.PostWithKeyAsync("/api/stock/adjustments",
            new { locationId = shelf, itemId = Pieces, countedQuantity = 5, countedOn = on, reason = "Stock count" });

    private Task<HttpResponseMessage> OrderAsync(DateOnly on) =>
        purchasing.PostWithKeyAsync("/api/purchase-orders", new { supplierId = Supplier, orderedOn = on, expectedOn = Today.AddDays(10) });

    [Fact]
    [Trait("Rule", "CORE-7")]
    public async Task Nothing_is_posted_on_or_before_the_closed_date()
    {
        shelf = await api.NewShelfAsync(admin); // its own location, so the counts start from nothing
        var closedThrough = Today.AddDays(-20);
        await (await admin.PutAsJsonAsync("/api/closed-period", new ClosedPeriodRequest(closedThrough), Cancel)).ReadAsync<ClosedPeriodDetails>();
        var inThePeriod = await MovementsThroughAsync(closedThrough);

        // Stock goes through IStockPosting; a purchase order's date through the handler's own CORE-7 check.
        var countOnTheDay = await CountAsync(closedThrough);
        var countBefore = await CountAsync(closedThrough.AddDays(-3));
        var orderOnTheDay = await OrderAsync(closedThrough);
        var countAfter = await CountAsync(closedThrough.AddDays(1));
        var countToday = await CountAsync(null);
        var orderAfter = await OrderAsync(closedThrough.AddDays(1));

        var refused = await countOnTheDay.AssertProblemAsync(HttpStatusCode.Conflict, "posting_period_closed");
        Assert.Contains(closedThrough.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), refused.GetProperty("title").GetString(), StringComparison.Ordinal);
        await countBefore.AssertProblemAsync(HttpStatusCode.Conflict, "posting_period_closed");
        await orderOnTheDay.AssertProblemAsync(HttpStatusCode.Conflict, "posting_period_closed");
        Assert.True(countAfter.IsSuccessStatusCode, await countAfter.Content.ReadAsStringAsync(Cancel));
        Assert.True(countToday.IsSuccessStatusCode, await countToday.Content.ReadAsStringAsync(Cancel));
        Assert.Equal(HttpStatusCode.Created, orderAfter.StatusCode);
        Assert.Equal(inThePeriod, await MovementsThroughAsync(closedThrough)); // the refused counts posted nothing
        await api.AssertConsistentAsync();
    }

    private Task<long> MovementsThroughAsync(DateOnly day) =>
        api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_movement WHERE moved_on <= $1", day);
}

/// <summary>
/// A posting that commits while an Admin closes a period: it waits for the close, then checks against the new date.
/// The Admin's side is played here with SQL, holding the lock the close takes, so the moment is exact.
/// </summary>
public sealed class ClosedPeriodRaceTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    [Trait("Rule", "CORE-7")]
    public async Task A_posting_committing_during_a_close_sees_the_new_date()
    {
        var admin = api.LoginAs(ErpRoles.Admin);
        var shelf = await api.NewShelfAsync(admin);
        var day = Today.AddDays(-5);
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using var close = await connection.BeginTransactionAsync(Cancel);
        await RunAsync(connection, close, "SELECT pg_advisory_xact_lock(hashtext($1))", ClosedPeriodLock.Name);
        await RunAsync(connection, close, "INSERT INTO core.closed_period (closed_through, closed_by) VALUES ($1, 1)", day);

        // Dated in the period being closed: before the close commits, nothing closed it yet.
        var count = admin.PostWithKeyAsync("/api/stock/adjustments",
            new { locationId = shelf, itemId = 2, countedQuantity = 5, countedOn = day, reason = "Stock count" });
        await WaitUntilAPostingWaitsAsync(count);
        await close.CommitAsync(Cancel);

        await (await count).AssertProblemAsync(HttpStatusCode.Conflict, "posting_period_closed");
    }

    private static async Task RunAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, object value)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = value });
        await command.ExecuteNonQueryAsync(Cancel);
    }

    /// <summary>Until the request waits for the closed-period lock in this class's database, as it does just before it commits.</summary>
    private async Task WaitUntilAPostingWaitsAsync(Task<HttpResponseMessage> request)
    {
        for (var tries = 0; tries < 200; tries++)
        {
            if (request.IsCompleted)
            {
                Assert.Fail($"The posting finished without waiting for the close: {(int)(await request).StatusCode}.");
            }
            var waiting = await api.QueryAsync<long>(
                """
                SELECT count(*) FROM pg_locks
                WHERE locktype = 'advisory' AND NOT granted
                  AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
                """);
            if (waiting > 0)
            {
                return;
            }
            await Task.Delay(50, Cancel);
        }
        Assert.Fail("The posting never waited for the closed-period lock.");
    }
}

internal static class ClosedPeriodData
{
    /// <summary>A new store location, with no stock in it yet.</summary>
    public static async Task<int> NewShelfAsync(this ErpApi api, HttpClient admin) =>
        (await (await admin.PostAsJsonAsync("/api/stock-locations",
                new LocationRequest($"T-{Random.Shared.Next(100_000_000):D8}", "Closed period shelf", "STORE"), TestContext.Current.CancellationToken))
            .ReadAsync<LocationDetails>()).LocationId;
}
