using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Foundation.TestApi;
using Erp.IntegrationTests.Infrastructure;
using Erp.Inventory.Posting;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Users;
using Npgsql;

namespace Erp.IntegrationTests.Inventory;

/// <summary>
/// IStockPosting, called from a command the way every cycle will (POST /test/stock and /test/stock/{id}/reverse).
/// Each test uses new locations, so their balances start empty. Adjustments and reversals need no source document,
/// so the consistency checks pass. Item 1 (HM-0001) is counted in m³, item 2 (HM-0002) in pieces.
/// </summary>
public sealed class StockPostingTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int CubicMetres = 1;
    private const int Pieces = 2;

    private readonly HttpClient production = api.LoginAs(ErpRoles.Production); // employee 3

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static StockMovementRequest In(int location, int item, decimal quantity, int daysAgo = 0) =>
        new(StockMovementType.AdjustmentIn, location, item, quantity, Today.AddDays(-daysAgo), "Stock count");

    private static StockMovementRequest Out(int location, int item, decimal quantity, int daysAgo = 0) =>
        new(StockMovementType.AdjustmentOut, location, item, quantity, Today.AddDays(-daysAgo), "Stock count");

    private Task<HttpResponseMessage> PostAsync(params StockMovementRequest[] movements) =>
        production.PostAsJsonAsync("/test/stock", new PostStock(movements), Cancel);

    private Task<HttpResponseMessage> ReverseAsync(int movementId, string reason = "Counted twice") =>
        production.PostAsJsonAsync($"/test/stock/{movementId}/reverse", new ReverseStock(movementId, reason), Cancel);

    private async Task<int> PostedAsync(StockMovementRequest movement) => (await (await PostAsync(movement)).ReadAsync<int[]>())[0];

    private async Task<int> NewLocationAsync() => await api.QueryAsync<int>(
        "INSERT INTO inventory.stock_location (location_code, location_name, location_type) VALUES ($1, 'Test shelf', 'STORE') RETURNING location_id",
        $"T{Random.Shared.Next(1_000_000_000):D9}");

    private Task<decimal> BalanceAsync(int location, int item) => api.QueryAsync<decimal>(
        "SELECT coalesce(sum(quantity_on_hand), 0) FROM inventory.stock_balance WHERE location_id = $1 AND item_id = $2", location, item);

    private Task<long> MovementCountAsync() => api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_movement");

    [Fact]
    public async Task Movements_are_written_by_location_then_item_and_their_ids_come_back_in_the_callers_order()
    {
        var (first, second) = (await NewLocationAsync(), await NewLocationAsync());
        StockMovementRequest[] movements = [In(second, Pieces, 5), In(first, Pieces, 3), In(second, CubicMetres, 4), In(first, CubicMetres, 2)];

        var ids = await (await PostAsync(movements)).ReadAsync<int[]>();

        for (var i = 0; i < movements.Length; i++)
        {
            var row = await api.QueryAsync<string>(
                "SELECT location_id || '/' || item_id || '/' || quantity::numeric(12,0) FROM inventory.stock_movement WHERE movement_id = $1", ids[i]);
            Assert.Equal($"{movements[i].LocationId}/{movements[i].ItemId}/{movements[i].Quantity}", row);
        }
        // Identity values grow in the order rows are written: first/item 1, first/item 2, second/item 1, second/item 2.
        Assert.Equal([ids[3], ids[1], ids[2], ids[0]], ids.Order());
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "INV-3")]
    public async Task Balances_follow_the_movements_which_keep_the_callers_date_and_employee()
    {
        var location = await NewLocationAsync();

        var added = await PostedAsync(In(location, Pieces, 10, daysAgo: 3));
        var taken = await PostedAsync(Out(location, Pieces, 4));

        Assert.Equal(6m, await BalanceAsync(location, Pieces));
        Assert.Equal(3, await api.QueryAsync<int>("SELECT recorded_by FROM inventory.stock_movement WHERE movement_id = $1", added));
        Assert.Equal(3, await api.QueryAsync<int>("SELECT recorded_by FROM inventory.stock_movement WHERE movement_id = $1", taken));
        Assert.Equal(Today.AddDays(-3), DateOnly.FromDateTime(await api.QueryAsync<DateTime>("SELECT moved_on::timestamp FROM inventory.stock_movement WHERE movement_id = $1", added)));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "INV-4")]
    public async Task Taking_more_than_is_on_hand_is_refused_and_saves_nothing()
    {
        var location = await NewLocationAsync();
        await PostAsync(In(location, Pieces, 5));
        var movements = await MovementCountAsync();

        // The other item comes first in the batch and is written first: it must be rolled back too.
        var response = await PostAsync(In(location, CubicMetres, 7), Out(location, Pieces, 6));

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "insufficient_stock");
        Assert.Equal(movements, await MovementCountAsync());
        Assert.Equal(5m, await BalanceAsync(location, Pieces));
        Assert.Equal(0m, await BalanceAsync(location, CubicMetres));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "INV-4")]
    public async Task Twenty_takes_at_once_never_take_more_than_there_is()
    {
        var location = await NewLocationAsync();
        await PostAsync(In(location, Pieces, 10));

        var responses = await Http.ParallelAsync(20, _ => PostAsync(Out(location, Pieces, 1)));

        Assert.Equal(10, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
        foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.OK))
        {
            await refused.AssertProblemAsync(HttpStatusCode.Conflict, "insufficient_stock");
        }
        Assert.Equal(0m, await BalanceAsync(location, Pieces));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "INV-5")]
    public async Task Issue_dated_before_receipt_is_rejected()
    {
        var location = await NewLocationAsync();
        await PostAsync(In(location, Pieces, 5));

        // Today's total would be 2, but yesterday the location had nothing.
        var response = await PostAsync(Out(location, Pieces, 3, daysAgo: 1));

        var problem = await response.AssertProblemAsync(HttpStatusCode.Conflict, "stock_negative_on_date");
        Assert.Contains(Today.AddDays(-1).ToString("yyyy-MM-dd"), problem.GetProperty("title").GetString());
        Assert.Equal(5m, await BalanceAsync(location, Pieces));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "INV-5")]
    public async Task Backdated_issue_breaks_later_stock_and_is_rejected()
    {
        var location = await NewLocationAsync();
        await PostAsync(In(location, Pieces, 5, daysAgo: 10));
        await PostAsync(Out(location, Pieces, 4, daysAgo: 2)); // leaves 1
        await PostAsync(In(location, Pieces, 10)); // 11 today

        // 5 days ago there were 5, and today there would be 9, but 2 days ago only 3 would be left for the 4 taken then.
        var response = await PostAsync(Out(location, Pieces, 2, daysAgo: 5));

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "stock_negative_on_date");
        Assert.Equal(11m, await BalanceAsync(location, Pieces));
    }

    [Fact]
    [Trait("Rule", "INV-5")]
    public async Task Backdated_issue_that_every_later_day_can_afford_is_posted()
    {
        var location = await NewLocationAsync();
        await PostAsync(In(location, Pieces, 5, daysAgo: 10));
        await PostAsync(Out(location, Pieces, 2, daysAgo: 2));

        var response = await PostAsync(Out(location, Pieces, 3, daysAgo: 5));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0m, await BalanceAsync(location, Pieces));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "CORE-7")]
    public async Task Movement_dated_in_the_future_is_rejected()
    {
        var location = await NewLocationAsync();

        var response = await PostAsync(In(location, Pieces, 1, daysAgo: -1));

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "posting_date_in_future");
    }

    [Fact]
    [Trait("Rule", "CORE-6")]
    public async Task Fractions_are_refused_for_items_counted_in_pieces_only()
    {
        var location = await NewLocationAsync();

        var pieces = await PostAsync(In(location, Pieces, 1.5m));
        var cubicMetres = await PostAsync(In(location, CubicMetres, 1.5m));

        var problem = await pieces.AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        Assert.Contains("HM-0002", problem.GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.OK, cubicMetres.StatusCode);
        Assert.Equal(1.5m, await BalanceAsync(location, CubicMetres));
    }

    [Fact]
    public async Task Quantities_finer_than_the_three_decimals_stored_are_refused_not_rounded()
    {
        var location = await NewLocationAsync();

        var tooFine = await PostAsync(In(location, CubicMetres, 1), In(location, CubicMetres, 1.0004m));
        var pieces = await PostAsync(In(location, Pieces, 1.0004m)); // counted whole: that's the reason to give
        Assert.Equal(0m, await BalanceAsync(location, CubicMetres)); // the 1 posted with it isn't saved either
        var stored = await PostedAsync(In(location, CubicMetres, 1.2340m)); // a zero at the end changes nothing

        var problem = await tooFine.AssertProblemAsync(HttpStatusCode.BadRequest, "quantity_too_precise");
        Assert.Contains("HM-0001", problem.GetProperty("title").GetString());
        await pieces.AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        Assert.Equal(1.234m, await api.QueryAsync<decimal>("SELECT quantity FROM inventory.stock_movement WHERE movement_id = $1", stored));
        Assert.Equal(1.234m, await BalanceAsync(location, CubicMetres));
    }

    [Fact]
    [Trait("Rule", "CORE-6")]
    public async Task A_fraction_waits_for_a_unit_change_in_progress_and_is_then_refused()
    {
        var location = await NewLocationAsync();
        var item = await api.QueryAsync<int>(
            "INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_purchasable) VALUES ($1, 'Glue', 'CONSUMABLE', 'KG', true) RETURNING item_id",
            $"T-{Random.Shared.Next(1_000_000):D6}");

        // An Admin's unit change from KG to PIECE, not yet committed, as UpdateItem holds it.
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using var change = await connection.BeginTransactionAsync(Cancel);
        foreach (var sql in new[] { "SELECT 1 FROM core.item WHERE item_id = $1 FOR UPDATE", "UPDATE core.item SET unit_code = 'PIECE' WHERE item_id = $1" })
        {
            await using var command = new NpgsqlCommand(sql, connection, change);
            command.Parameters.Add(new NpgsqlParameter { Value = item });
            await command.ExecuteNonQueryAsync(Cancel);
        }
        var posting = PostAsync(In(location, item, 2.5m));
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (await api.QueryAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") < 1)
        {
            Assert.False(posting.IsCompleted || DateTime.UtcNow > deadline, "The posting didn't wait for the unit change.");
            await Task.Delay(20, Cancel);
        }
        await change.CommitAsync(Cancel);

        await (await posting).AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        Assert.Equal(0m, await BalanceAsync(location, item));
    }

    [Fact]
    public async Task Stock_cant_move_at_an_inactive_location()
    {
        var location = await NewLocationAsync();
        await api.ExecuteAsync("UPDATE inventory.stock_location SET is_active = false WHERE location_id = $1", location);

        var response = await PostAsync(In(location, Pieces, 1));

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "location_inactive");
    }

    public static TheoryData<StockMovementType, decimal, string?, string> Invalid() => new()
    {
        { StockMovementType.AdjustmentIn, 0, "Stock count", "quantity_must_be_positive" },
        { StockMovementType.AdjustmentIn, -1, "Stock count", "quantity_must_be_positive" },
        { StockMovementType.AdjustmentIn, 1, null, "reason_required" },
        { StockMovementType.AdjustmentOut, 1, " ", "reason_required" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    [Trait("Rule", "INV-1")]
    public async Task Invalid_movement_is_refused(StockMovementType type, decimal quantity, string? reason, string code)
    {
        var location = await NewLocationAsync();

        var response = await PostAsync(new StockMovementRequest(type, location, Pieces, quantity, Today, reason));

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, code);
    }

    [Theory]
    [InlineData(StockMovementType.Receipt)]
    [InlineData(StockMovementType.TransferIn)]
    [Trait("Rule", "INV-2")]
    public async Task Receipt_without_source_document_is_rejected(StockMovementType type)
    {
        var location = await NewLocationAsync();
        var movements = await MovementCountAsync();

        var response = await PostAsync(new StockMovementRequest(type, location, Pieces, 1, Today));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode); // a module forgot its document: a bug
        Assert.Equal(movements, await MovementCountAsync());
        Assert.Equal(0m, await BalanceAsync(location, Pieces));
    }

    [Fact]
    [Trait("Rule", "INV-2")]
    public async Task Every_table_that_points_at_a_movement_is_a_known_document()
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using var command = new NpgsqlCommand(
            """
            SELECT n.nspname || '.' || t.relname, a.attname
            FROM pg_constraint c
            JOIN pg_class t ON t.oid = c.conrelid JOIN pg_namespace n ON n.oid = t.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = c.conkey[1]
            WHERE c.contype = 'f' AND c.confrelid = 'inventory.stock_movement'::regclass AND c.conrelid <> c.confrelid
            """,
            connection);
        var pointers = new List<(string, string)>();
        await using (var rows = await command.ExecuteReaderAsync(Cancel))
        {
            while (await rows.ReadAsync(Cancel))
            {
                pointers.Add((rows.GetString(0), rows.GetString(1)));
            }
        }

        Assert.Equal(
            pointers.Distinct().Order(),
            StockPosting.Documents.Select(document => (document.Table, document.Column)).Distinct().Order());
    }

    [Fact]
    [Trait("Rule", "INV-8")]
    public async Task A_movement_is_reversed_once_and_a_reversal_never()
    {
        var location = await NewLocationAsync();
        var original = await PostedAsync(In(location, Pieces, 5));

        var reversal = await (await ReverseAsync(original)).ReadAsync<int>();
        var again = await ReverseAsync(original);
        var ofReversal = await ReverseAsync(reversal);

        Assert.Equal("REVERSAL_OUT/5/" + original, await api.QueryAsync<string>(
            "SELECT movement_type || '/' || quantity::numeric(12,0) || '/' || reverses_movement_id FROM inventory.stock_movement WHERE movement_id = $1", reversal));
        await again.AssertProblemAsync(HttpStatusCode.Conflict, "movement_already_reversed");
        await ofReversal.AssertProblemAsync(HttpStatusCode.Conflict, "reversal_cannot_be_reversed");
        Assert.Equal(0m, await BalanceAsync(location, Pieces));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "INV-8")]
    public async Task Reversing_stock_that_went_out_puts_it_back()
    {
        var location = await NewLocationAsync();
        await PostAsync(In(location, Pieces, 5));
        var taken = await PostedAsync(Out(location, Pieces, 2));

        var reversal = await (await ReverseAsync(taken)).ReadAsync<int>();

        Assert.Equal("REVERSAL_IN", await api.QueryAsync<string>("SELECT movement_type FROM inventory.stock_movement WHERE movement_id = $1", reversal));
        Assert.Equal(5m, await BalanceAsync(location, Pieces));
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(99_999_999, "Counted twice", HttpStatusCode.NotFound, "movement_not_found")]
    [InlineData(0, " ", HttpStatusCode.BadRequest, "reason_required")]
    public async Task Invalid_reversal_is_refused(int movementId, string reason, HttpStatusCode status, string code)
    {
        var response = await ReverseAsync(movementId == 0 ? await PostedAsync(In(await NewLocationAsync(), Pieces, 1)) : movementId, reason);

        await response.AssertProblemAsync(status, code);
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
