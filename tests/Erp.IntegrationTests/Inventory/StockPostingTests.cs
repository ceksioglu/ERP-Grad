using System.Net;
using System.Net.Http.Json;
using Erp.Inventory.Posting;
using Erp.IntegrationTests.Foundation.TestApi;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Users;
using Npgsql;

namespace Erp.IntegrationTests.Inventory;

/// <summary>
/// IStockPosting, called from a command the way every cycle will (POST /test/stock). Each test uses new locations,
/// so their balances start empty. Adjustments and reversals need no source document, so the consistency checks pass.
/// </summary>
public sealed class StockPostingTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production); // employee 3

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static StockMovementRequest In(int location, int item, decimal quantity) =>
        new(StockMovementType.AdjustmentIn, location, item, quantity, Today, "Stock count");

    private static StockMovementRequest Out(int location, int item, decimal quantity) =>
        new(StockMovementType.AdjustmentOut, location, item, quantity, Today, "Stock count");

    private Task<HttpResponseMessage> PostAsync(params StockMovementRequest[] movements) =>
        production.PostAsJsonAsync("/test/stock", new PostStock(movements), Cancel);

    private async Task<int> NewLocationAsync() => await api.QueryAsync<int>(
        "INSERT INTO inventory.stock_location (location_code, location_name, location_type) VALUES ($1, 'Test shelf', 'STORE') RETURNING location_id",
        $"T{Random.Shared.Next(1_000_000_000):D9}");

    private Task<int> ItemAsync(int nth) => api.QueryAsync<int>("SELECT item_id FROM core.item ORDER BY item_id OFFSET $1 LIMIT 1", nth);

    private Task<decimal> BalanceAsync(int location, int item) => api.QueryAsync<decimal>(
        "SELECT coalesce(sum(quantity_on_hand), 0) FROM inventory.stock_balance WHERE location_id = $1 AND item_id = $2", location, item);

    [Fact]
    public async Task Movements_are_written_by_location_then_item_and_their_ids_come_back_in_the_callers_order()
    {
        var (first, second) = (await NewLocationAsync(), await NewLocationAsync());
        var (low, high) = (await ItemAsync(0), await ItemAsync(1));
        StockMovementRequest[] movements = [In(second, high, 5), In(first, high, 3), In(second, low, 4), In(first, low, 2)];

        var ids = await (await PostAsync(movements)).ReadAsync<int[]>();

        for (var i = 0; i < movements.Length; i++)
        {
            var row = await api.QueryAsync<string>(
                "SELECT location_id || '/' || item_id || '/' || quantity::numeric(12,0) FROM inventory.stock_movement WHERE movement_id = $1", ids[i]);
            Assert.Equal($"{movements[i].LocationId}/{movements[i].ItemId}/{movements[i].Quantity}", row);
        }
        // Identity values grow in the order rows are written: first/low, first/high, second/low, second/high.
        Assert.Equal([ids[3], ids[1], ids[2], ids[0]], ids.Order());
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Balances_follow_the_movements_and_the_caller_is_recorded()
    {
        var location = await NewLocationAsync();
        var item = await ItemAsync(0);

        var added = await (await PostAsync(In(location, item, 10))).ReadAsync<int[]>();
        var taken = await (await PostAsync(Out(location, item, 4))).ReadAsync<int[]>();

        Assert.Equal(6m, await BalanceAsync(location, item));
        Assert.Equal(3, await api.QueryAsync<int>("SELECT recorded_by FROM inventory.stock_movement WHERE movement_id = $1", added[0]));
        Assert.Equal(3, await api.QueryAsync<int>("SELECT recorded_by FROM inventory.stock_movement WHERE movement_id = $1", taken[0]));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "INV-4")]
    public async Task Taking_more_than_is_on_hand_is_refused_and_saves_nothing()
    {
        var location = await NewLocationAsync();
        var (item, other) = (await ItemAsync(0), await ItemAsync(1));
        await PostAsync(In(location, item, 5));
        var movements = await api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_movement");

        // The other item comes first in the batch and is written first: it must be rolled back too.
        var response = await PostAsync(In(location, other, 7), Out(location, item, 6));

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "insufficient_stock");
        Assert.Equal(movements, await api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_movement"));
        Assert.Equal(5m, await BalanceAsync(location, item));
        Assert.Equal(0m, await BalanceAsync(location, other));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "INV-4")]
    public async Task Twenty_takes_at_once_never_take_more_than_there_is()
    {
        var location = await NewLocationAsync();
        var item = await ItemAsync(0);
        await PostAsync(In(location, item, 10));

        var responses = await Http.ParallelAsync(20, _ => PostAsync(Out(location, item, 1)));

        Assert.Equal(10, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
        foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.OK))
        {
            await refused.AssertProblemAsync(HttpStatusCode.Conflict, "insufficient_stock");
        }
        Assert.Equal(0m, await BalanceAsync(location, item));
        await api.AssertConsistentAsync();
    }

    public static TheoryData<StockMovementType, decimal, string?, string> Invalid() => new()
    {
        { StockMovementType.AdjustmentIn, 0, "Stock count", "quantity_must_be_positive" },
        { StockMovementType.AdjustmentIn, -1, "Stock count", "quantity_must_be_positive" },
        { StockMovementType.AdjustmentIn, 1, null, "reason_required" },
        { StockMovementType.AdjustmentOut, 1, null, "reason_required" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    [Trait("Rule", "INV-1")]
    public async Task Invalid_movement_is_refused(StockMovementType type, decimal quantity, string? reason, string code)
    {
        var location = await NewLocationAsync();

        var response = await PostAsync(new StockMovementRequest(type, location, await ItemAsync(0), quantity, Today, reason));

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, code);
    }

    [Fact]
    [Trait("Rule", "INV-8")]
    public async Task A_movement_is_reversed_once()
    {
        var location = await NewLocationAsync();
        var item = await ItemAsync(0);
        var original = (await (await PostAsync(In(location, item, 5))).ReadAsync<int[]>())[0];
        var reversal = new StockMovementRequest(StockMovementType.ReversalOut, location, item, 5, Today, "Counted twice", original);

        var first = await PostAsync(reversal);
        var second = await PostAsync(reversal);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await second.AssertProblemAsync(HttpStatusCode.Conflict, "movement_already_reversed");
        Assert.Equal(0m, await BalanceAsync(location, item));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Every_movement_type_has_its_code_in_the_database()
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using var command = new NpgsqlCommand("SELECT movement_type FROM inventory.movement_type", connection);
        var codes = new List<string>();
        await using (var rows = await command.ExecuteReaderAsync(Cancel))
        {
            while (await rows.ReadAsync(Cancel))
            {
                codes.Add(rows.GetString(0));
            }
        }

        Assert.Equal(Enum.GetValues<StockMovementType>().Order(), StockPosting.Codes.Keys.Order());
        Assert.Equal(codes.Order(), StockPosting.Codes.Values.Order());
    }
}
