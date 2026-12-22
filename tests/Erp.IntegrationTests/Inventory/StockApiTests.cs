using System.Net;
using System.Net.Http.Json;
using Erp.Core.Features.Items;
using Erp.IntegrationTests.Infrastructure;
using Erp.Inventory.Features.Locations;
using Erp.Inventory.Features.Stock;
using Erp.Inventory.Features.Transfers;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Inventory;

/// <summary>
/// Stock counts, transfers and the stock reads, through the API. Each test makes its own locations, so their stock
/// starts at zero. Item 2 (HM-0002) is counted in pieces.
/// </summary>
public sealed class StockApiTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Pieces = 2;

    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private async Task<int> NewLocationAsync() =>
        (await (await admin.PostAsJsonAsync("/api/stock-locations", new LocationRequest($"T-{Random.Shared.Next(100_000_000):D8}", "Test shelf", "STORE"), Cancel))
            .ReadAsync<LocationDetails>()).LocationId;

    private Task<HttpResponseMessage> CountAsync(int location, decimal counted, int daysAgo = 0, HttpClient? client = null, Guid? key = null) =>
        (client ?? production).PostWithKeyAsync("/api/stock/adjustments",
            new { locationId = location, itemId = Pieces, countedQuantity = counted, countedOn = Today.AddDays(-daysAgo), reason = "Stock count" }, key);

    private Task<HttpResponseMessage> TransferAsync(int from, int to, decimal quantity) =>
        production.PostWithKeyAsync("/api/stock/transfers", new { itemId = Pieces, fromLocationId = from, toLocationId = to, quantity });

    private Task<decimal> BalanceAsync(int location) => api.QueryAsync<decimal>(
        "SELECT coalesce(sum(quantity_on_hand), 0) FROM inventory.stock_balance WHERE location_id = $1 AND item_id = $2", location, Pieces);

    [Fact]
    public async Task A_count_posts_the_difference_or_nothing()
    {
        var location = await NewLocationAsync();

        var surplus = await (await CountAsync(location, 7)).ReadAsync<StockCountResult>();
        var shortage = await (await CountAsync(location, 4)).ReadAsync<StockCountResult>();
        var match = await (await CountAsync(location, 4)).ReadAsync<StockCountResult>();

        Assert.Equal(("ADJUSTMENT_IN", 0m, 7m), (surplus.MovementType, surplus.RecordedQuantity, surplus.Difference));
        Assert.Equal(("ADJUSTMENT_OUT", 7m, -3m), (shortage.MovementType, shortage.RecordedQuantity, shortage.Difference));
        Assert.Equal((null, 0m), (match.MovementId, match.Difference));
        Assert.Equal(4m, await BalanceAsync(location));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_count_needs_an_idempotency_key_and_a_retry_posts_once()
    {
        var location = await NewLocationAsync();
        var key = Guid.NewGuid();

        var keyless = await production.PostAsJsonAsync("/api/stock/adjustments", new { locationId = location, itemId = Pieces, countedQuantity = 3, reason = "Stock count" }, Cancel);
        var first = await CountAsync(location, 3, key: key);
        var retry = await CountAsync(location, 3, key: key);

        await keyless.AssertProblemAsync(HttpStatusCode.BadRequest, "idempotency_key_required");
        Assert.Equal((await first.ReadAsync<StockCountResult>()).MovementId, (await retry.ReadAsync<StockCountResult>()).MovementId);
        Assert.Equal("true", retry.Headers.GetValues(IdempotencyKey.ReplayedHeaderName).Single());
        Assert.Equal(3m, await BalanceAsync(location));
    }

    [Theory]
    [InlineData(ErpRoles.Admin, true)]
    [InlineData(ErpRoles.Production, true)]
    [InlineData(ErpRoles.Purchasing, true)]
    [InlineData(ErpRoles.Sales, false)]
    [InlineData(ErpRoles.HR, false)]
    public async Task Admin_production_and_purchasing_count_stock(string role, bool allowed)
    {
        var location = await NewLocationAsync();

        var response = await CountAsync(location, 1, client: api.LoginAs(role));

        if (allowed)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        else
        {
            await response.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }
    }

    [Theory]
    [InlineData(3_000_000_000)]
    [InlineData(-0.4)]
    public async Task A_count_out_of_range_is_invalid(double counted)
    {
        var location = await NewLocationAsync();

        var response = await production.PostWithKeyAsync("/api/stock/adjustments",
            new { locationId = location, itemId = Pieces, countedQuantity = (decimal)counted, reason = "Stock count" });

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
    }

    [Fact]
    public async Task A_count_differing_below_the_third_decimal_matches()
    {
        var location = await NewLocationAsync();
        await production.PostWithKeyAsync("/api/stock/adjustments", new { locationId = location, itemId = 1, countedQuantity = 5m, reason = "Stock count" }); // m³

        var response = await production.PostWithKeyAsync("/api/stock/adjustments", new { locationId = location, itemId = 1, countedQuantity = 5.0004m, reason = "Stock count" });

        var result = await response.ReadAsync<StockCountResult>();
        Assert.Equal((null, 0m), (result.MovementId, result.Difference));
    }

    [Fact]
    [Trait("Rule", "INV-5")]
    public async Task A_backdated_count_shortage_that_later_movements_needed_is_rejected()
    {
        var location = await NewLocationAsync();
        await CountAsync(location, 10, daysAgo: 5); // in 10, 5 days ago
        await CountAsync(location, 2, daysAgo: 1);  // out 8, yesterday
        await CountAsync(location, 12);             // in 10 today

        // 3 days ago there were 10, so counting 0 then takes 10 out, and yesterday's 8 would then be missing.
        var response = await CountAsync(location, 0, daysAgo: 3);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "stock_negative_on_date");
        Assert.Equal(12m, await BalanceAsync(location));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "CORE-6")]
    [Trait("Rule", "CORE-7")]
    public async Task A_count_is_whole_for_pieces_and_not_in_the_future()
    {
        var location = await NewLocationAsync();

        var fraction = await CountAsync(location, 1.5m);
        var tomorrow = await CountAsync(location, 1, daysAgo: -1);

        await fraction.AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        await tomorrow.AssertProblemAsync(HttpStatusCode.BadRequest, "posting_date_in_future");
        Assert.Equal(0m, await BalanceAsync(location));
    }

    [Fact]
    [Trait("Rule", "INV-8")]
    public async Task An_adjustment_is_reversed_through_the_stock_api_but_a_transfer_movement_is_not()
    {
        var (location, from, to) = (await NewLocationAsync(), await NewLocationAsync(), await NewLocationAsync());
        var count = await (await CountAsync(location, 5)).ReadAsync<StockCountResult>();
        await CountAsync(from, 2);
        var transfer = await (await TransferAsync(from, to, 1)).ReadAsync<TransferDetails>();

        var reversed = await production.PostWithKeyAsync($"/api/stock/adjustments/{count.MovementId}/reverse", new { reason = "Counted the wrong shelf" });
        var notAdjustment = await production.PostWithKeyAsync($"/api/stock/adjustments/{transfer.OutMovementId}/reverse", new { reason = "No" });

        var reversal = await reversed.ReadAsync<MovementDetails>();
        Assert.Equal(HttpStatusCode.Created, reversed.StatusCode);
        Assert.Equal($"/api/stock/movements/{reversal.MovementId}", reversed.Headers.Location?.AbsolutePath);
        Assert.Equal(("REVERSAL_OUT", "OUT", count.MovementId), (reversal.MovementType, reversal.Direction, reversal.ReversesMovementId));
        await notAdjustment.AssertProblemAsync(HttpStatusCode.Conflict, "not_an_adjustment");
        Assert.Equal(0m, await BalanceAsync(location));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "CORE-11")]
    public async Task A_serial_numbered_item_isnt_counted_and_its_adjustments_arent_taken_back()
    {
        var location = await NewLocationAsync();
        var item = await (await admin.PostAsJsonAsync("/api/items",
            new ItemRequest($"T-{Random.Shared.Next(1_000_000):D6}", "Oak table", null, "FINISHED_GOOD", "PIECE", false, true, false, false, false, null, null, null, null),
            Cancel)).ReadAsync<ItemDetails>();
        var count = await (await production.PostWithKeyAsync("/api/stock/adjustments",
            new { locationId = location, itemId = item.ItemId, countedQuantity = 2, reason = "Opening stock" })).ReadAsync<StockCountResult>();
        // A count from before the item had serial numbers: the API no longer lets an item with stock change that.
        await api.ExecuteAsync("UPDATE core.item SET is_serialized = TRUE WHERE item_id = $1", item.ItemId);

        var counted = await production.PostWithKeyAsync("/api/stock/adjustments",
            new { locationId = location, itemId = item.ItemId, countedQuantity = 2, reason = "Stock count" });
        var reversed = await production.PostWithKeyAsync($"/api/stock/adjustments/{count.MovementId}/reverse", new { reason = "Counted the wrong shelf" });

        await counted.AssertProblemAsync(HttpStatusCode.Conflict, "item_has_serial_numbers");
        await reversed.AssertProblemAsync(HttpStatusCode.Conflict, "item_has_serial_numbers");
        Assert.Equal(2m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id = $1 AND item_id = $2", location, item.ItemId));

        // Stock without serial numbers fails the consistency check (INV-9) that the other tests here end with.
        await api.ExecuteAsync("UPDATE core.item SET is_serialized = FALSE WHERE item_id = $1", item.ItemId);
    }

    [Fact]
    [Trait("Rule", "INV-8")]
    public async Task A_transfer_moves_stock_and_is_reversed_once()
    {
        var (from, to) = (await NewLocationAsync(), await NewLocationAsync());
        await CountAsync(from, 10);

        var created = await TransferAsync(from, to, 4);
        var transfer = await created.ReadAsync<TransferDetails>();
        var (afterFrom, afterTo) = (await BalanceAsync(from), await BalanceAsync(to));
        var reversed = await (await production.PostWithKeyAsync($"/api/stock/transfers/{transfer.TransferId}/reverse", new { reason = "Wrong truck" }))
            .ReadAsync<TransferDetails>();
        var again = await production.PostWithKeyAsync($"/api/stock/transfers/{transfer.TransferId}/reverse", new { reason = "Again" });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"/api/stock/transfers/{transfer.TransferId}", created.Headers.Location?.AbsolutePath);
        Assert.Equal((4m, Today, false), (transfer.Quantity, transfer.MovedOn, transfer.Reversed));
        Assert.Equal((6m, 4m), (afterFrom, afterTo));
        Assert.True(reversed.Reversed);
        Assert.Equal((10m, 0m), (await BalanceAsync(from), await BalanceAsync(to)));
        await again.AssertProblemAsync(HttpStatusCode.Conflict, "movement_already_reversed");
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Invalid_transfers_are_refused()
    {
        var (from, to, retired) = (await NewLocationAsync(), await NewLocationAsync(), await NewLocationAsync());
        await CountAsync(from, 3);
        await admin.PostAsync($"/api/stock-locations/{retired}/deactivate", null, Cancel);

        var same = await TransferAsync(from, from, 1);
        var tooMuch = await TransferAsync(from, to, 4);
        var toRetired = await TransferAsync(from, retired, 1);

        await same.AssertProblemAsync(HttpStatusCode.BadRequest, "transfer_same_location");
        await tooMuch.AssertProblemAsync(HttpStatusCode.Conflict, "insufficient_stock");
        await toRetired.AssertProblemAsync(HttpStatusCode.Conflict, "location_inactive");
        Assert.Equal(3m, await BalanceAsync(from));
    }

    [Fact]
    [Trait("Rule", "INV-4")]
    public async Task Twenty_transfers_at_once_never_move_more_than_there_is()
    {
        var (from, to) = (await NewLocationAsync(), await NewLocationAsync());
        await CountAsync(from, 10);

        var responses = await Http.ParallelAsync(20, _ => TransferAsync(from, to, 1));

        Assert.Equal(10, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            await refused.AssertProblemAsync(HttpStatusCode.Conflict, "insufficient_stock");
        }
        Assert.Equal((0m, 10m), (await BalanceAsync(from), await BalanceAsync(to)));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Balances_now_and_at_the_end_of_an_earlier_day()
    {
        var (from, to) = (await NewLocationAsync(), await NewLocationAsync());
        await CountAsync(from, 5, daysAgo: 3);
        await TransferAsync(from, to, 2);

        var now = await admin.GetFromJsonAsync<Paged<StockBalanceRow>>($"/api/stock/balances?itemId={Pieces}&pageSize=200", Cancel);
        var yesterday = await admin.GetFromJsonAsync<Paged<StockBalanceRow>>(
            $"/api/stock/balances?itemId={Pieces}&onDate={Today.AddDays(-1):yyyy-MM-dd}&pageSize=200", Cancel);
        var oneLocation = await admin.GetFromJsonAsync<Paged<StockBalanceRow>>($"/api/stock/balances?locationId={to}", Cancel);

        // The locations' codes are random, so look them up rather than rely on their order.
        Assert.Equal((3m, 2m), (now!.Items.Single(row => row.LocationId == from).Quantity, now.Items.Single(row => row.LocationId == to).Quantity));
        Assert.Equal(5m, yesterday!.Items.Single(row => row.LocationId == from).Quantity);
        Assert.DoesNotContain(yesterday.Items, row => row.LocationId == to);
        var row = Assert.Single(oneLocation!.Items);
        Assert.Equal(("HM-0002", "PIECE", "Piece", 2m), (row.ItemCode, row.UnitCode, row.UnitLabel, row.Quantity));
    }

    [Fact]
    public async Task Movements_come_newest_first_with_labels_in_the_callers_language()
    {
        var location = await NewLocationAsync();
        await CountAsync(location, 5, daysAgo: 2);
        await CountAsync(location, 3);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/stock/movements?locationId={location}");
        request.Headers.Add("Accept-Language", "tr-TR");

        var movements = await (await admin.SendAsync(request, Cancel)).ReadAsync<Paged<MovementDetails>>();
        var shortages = await admin.GetFromJsonAsync<Paged<MovementDetails>>($"/api/stock/movements?locationId={location}&movementType=ADJUSTMENT_OUT", Cancel);

        Assert.Equal(["ADJUSTMENT_OUT", "ADJUSTMENT_IN"], movements.Items.Select(movement => movement.MovementType));
        Assert.Equal(["Sayım eksiği", "Sayım fazlası"], movements.Items.Select(movement => movement.MovementTypeLabel));
        Assert.All(movements.Items, movement => Assert.Equal(("PIECE", "Adet"), (movement.UnitCode, movement.UnitLabel)));
        Assert.All(movements.Items, movement => Assert.Equal("E-0003", movement.RecordedByNo));
        Assert.Equal(2m, Assert.Single(shortages!.Items).Quantity);
    }

    [Fact]
    public async Task Items_below_their_reorder_level_are_listed_with_the_shortfall()
    {
        await api.ExecuteAsync("UPDATE core.item SET reorder_level = 100000 WHERE item_code = 'MM-0003'");
        var onHand = await api.QueryAsync<decimal>(
            "SELECT coalesce(sum(b.quantity_on_hand), 0) FROM inventory.stock_balance b JOIN core.item i ON i.item_id = b.item_id WHERE i.item_code = 'MM-0003'");

        var list = await admin.GetFromJsonAsync<Paged<BelowReorderRow>>("/api/stock/below-reorder?pageSize=200", Cancel);

        var row = Assert.Single(list!.Items, item => item.ItemCode == "MM-0003");
        Assert.Equal((100000m, onHand, 100000m - onHand), (row.ReorderLevel, row.OnHand, row.Shortfall));
    }
}
