using System.Net;
using System.Net.Http.Json;
using Erp.Core.Accounts;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Boms;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Npgsql;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>Bills of materials: drafts, lines, revisions, approval and retirement (MFG-1 to MFG-4).</summary>
public sealed class BomTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static readonly DateOnly January = new(2027, 1, 1);

    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // 0001-01-01 is what an empty date looks like when a client sends it anyway.
    [Theory]
    [InlineData("0001-01-01")]
    [InlineData("1999-12-31")]
    public async Task A_BOM_dated_before_2000_is_refused(string date)
    {
        var day = DateOnly.ParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var item = await admin.NewItemAsync();
        var part = await admin.NewItemAsync(manufacturable: false);
        var bom = await production.BomAsync(item.ItemId, [part.ItemId], from: new DateOnly(2000, 1, 1));

        var created = await production.PostAsJsonAsync("/api/boms", new NewBomRequest(item.ItemId, null, day, null), Cancel);
        var changed = await production.PutAsJsonAsync($"/api/boms/{bom.BomId}", new BomRequest(1, day, null), Cancel);
        var copied = await production.NewRevisionAsync(bom.BomId, day);
        var earliest = await (await production.ApproveAsync(bom.BomId)).ReadAsync<BomDetails>(); // 2000 itself is fine

        var problem = await created.AssertProblemAsync(HttpStatusCode.BadRequest, "date_too_early");
        Assert.Contains(date, problem.GetProperty("title").GetString());
        await changed.AssertProblemAsync(HttpStatusCode.BadRequest, "date_too_early");
        await copied.AssertProblemAsync(HttpStatusCode.BadRequest, "date_too_early");
        Assert.Equal(("APPROVED", new DateOnly(2000, 1, 1)), (earliest.Status, earliest.EffectiveFrom));
    }

    [Fact]
    [Trait("Rule", "MFG-3")]
    public async Task Production_drafts_a_BOM_and_approving_it_records_the_approver()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync();
        var screws = await admin.NewItemAsync(manufacturable: false);

        var created = await production.PostAsJsonAsync("/api/boms", new NewBomRequest(table.ItemId, 2, January, null), Cancel);
        var draft = await created.ReadAsync<BomDetails>();
        await (await production.AddLineAsync(draft.BomId, legs.ItemId, 4)).ReadAsync<BomDetails>();
        var withLines = await (await production.PostAsJsonAsync($"/api/boms/{draft.BomId}/lines", new BomLineRequest(screws.ItemId, 0.5m, 5), Cancel))
            .ReadAsync<BomDetails>();
        var approved = await (await production.ApproveAsync(draft.BomId)).ReadAsync<BomDetails>();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"/api/boms/{draft.BomId}", created.Headers.Location?.AbsolutePath);
        Assert.Equal(("A", "DRAFT", "Draft", 2m, January), (draft.Revision, draft.Status, draft.StatusLabel, draft.BaseQuantity, draft.EffectiveFrom));
        Assert.Equal(
            [(1, legs.ItemId, 4m, 0m), (2, screws.ItemId, 0.5m, 5m)],
            withLines.Lines.Select(line => (line.LineNo, line.ComponentItemId, line.QuantityPer, line.ScrapPercent)));
        Assert.Equal(("PIECE", "Piece"), (withLines.Lines[0].UnitCode, withLines.Lines[0].UnitLabel));
        Assert.Equal(("APPROVED", "Approved"), (approved.Status, approved.StatusLabel));
        Assert.Equal(await EmployeeIdAsync(ErpRoles.Production), approved.ApprovedBy);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Statuses_and_units_come_in_the_callers_language()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync();
        var bom = await production.BomAsync(table.ItemId, [legs.ItemId]);

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/boms/{bom.BomId}");
        request.Headers.Add("Accept-Language", "tr-TR");
        var turkish = await (await production.SendAsync(request, Cancel)).ReadAsync<BomDetails>();

        Assert.Equal(("Taslak", "Adet"), (turkish.StatusLabel, turkish.Lines.Single().UnitLabel));
    }

    [Fact]
    public async Task Lists_filter_by_item_status_and_the_day_in_effect()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync();
        var approved = await production.BomAsync(table.ItemId, [legs.ItemId], approve: true, from: January);
        var draft = await production.NewBomAsync(table.ItemId, January);

        var all = await ListAsync($"itemId={table.ItemId}");
        var drafts = await ListAsync($"itemId={table.ItemId}&status=DRAFT");
        var beforeJanuary = await ListAsync($"itemId={table.ItemId}&effectiveOn=2026-12-31");

        Assert.Equal([(approved.BomId, "A", 1), (draft.BomId, "B", 0)], all.Items.Select(bom => (bom.BomId, bom.Revision, bom.LineCount)));
        Assert.Equal([draft.BomId], drafts.Items.Select(bom => bom.BomId));
        Assert.Empty(beforeJanuary.Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await production.GetAsync("/api/boms?status=ACTIVE", Cancel)).StatusCode);
    }

    [Theory]
    [InlineData(ErpRoles.Sales)]
    [InlineData(ErpRoles.Purchasing)]
    [InlineData(ErpRoles.HR)]
    public async Task Only_production_and_admins_write_BOMs(string role)
    {
        var table = await admin.NewItemAsync(consumable: false);
        var client = api.LoginAs(role);

        var write = await client.PostAsJsonAsync("/api/boms", new NewBomRequest(table.ItemId, null, null, null), Cancel);
        var read = await client.GetAsync($"/api/boms?itemId={table.ItemId}", Cancel);
        var byAdmin = await admin.NewBomAsync(table.ItemId);

        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("DRAFT", byAdmin.Status);
    }

    [Fact]
    public async Task A_draft_is_deleted_with_its_lines()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync();
        var bom = await production.BomAsync(table.ItemId, [legs.ItemId]);

        var response = await production.DeleteAsync($"/api/boms/{bom.BomId}", Cancel);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await (await production.GetAsync($"/api/boms/{bom.BomId}", Cancel)).AssertProblemAsync(HttpStatusCode.NotFound, "bom_not_found");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM engineering.bom_line WHERE bom_id = $1", bom.BomId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Drafts_started_at_once_get_different_revisions()
    {
        var table = await admin.NewItemAsync(consumable: false);

        var responses = await Http.ParallelAsync(5, _ => production.PostAsJsonAsync("/api/boms", new NewBomRequest(table.ItemId, null, null, null), Cancel));
        var boms = await Task.WhenAll(responses.Select(response => response.ReadAsync<BomDetails>()));

        Assert.Equal(["A", "B", "C", "D", "E"], boms.Select(bom => bom.Revision).Order());
        await api.AssertConsistentAsync();
    }

    // MFG-1: BOMs are for manufacturable items, and components are consumable.

    [Fact]
    [Trait("Rule", "MFG-1")]
    public async Task BOM_for_a_non_manufacturable_item_is_rejected()
    {
        var bought = await admin.NewItemAsync(manufacturable: false);

        var response = await production.PostAsJsonAsync("/api/boms", new NewBomRequest(bought.ItemId, null, null, null), Cancel);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "item_not_manufacturable");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM engineering.bom WHERE item_id = $1", bought.ItemId));
    }

    [Fact]
    [Trait("Rule", "MFG-1")]
    public async Task Component_that_is_not_consumable_is_rejected()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var chair = await admin.NewItemAsync(consumable: false);
        var bom = await production.NewBomAsync(table.ItemId);

        var response = await production.AddLineAsync(bom.BomId, chair.ItemId);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "component_not_consumable");
        Assert.Empty((await production.GetBomAsync(bom.BomId)).Lines);
    }

    [Fact]
    [Trait("Rule", "MFG-1")]
    public async Task Retired_items_are_rejected_and_approval_checks_the_components_again()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync();
        var top = await admin.NewItemAsync();
        var bom = await production.BomAsync(table.ItemId, [legs.ItemId]);
        await RetireItemAsync(legs.ItemId);
        await RetireItemAsync(top.ItemId);

        var addRetired = await production.AddLineAsync(bom.BomId, top.ItemId);
        var approve = await production.ApproveAsync(bom.BomId);

        await addRetired.AssertProblemAsync(HttpStatusCode.Conflict, "item_inactive");
        await approve.AssertProblemAsync(HttpStatusCode.Conflict, "item_inactive");
        var after = await production.GetBomAsync(bom.BomId);
        Assert.Equal(("DRAFT", 1), (after.Status, after.Lines.Count));
        await api.AssertConsistentAsync();
    }

    // MFG-2: no item can be a component of itself at any depth. Drafts count.

    [Fact]
    [Trait("Rule", "MFG-2")]
    public async Task BOM_lists_its_own_parent()
    {
        var legs = await admin.NewItemAsync();
        var bom = await production.NewBomAsync(legs.ItemId);

        var response = await production.AddLineAsync(bom.BomId, legs.ItemId);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "bom_cycle");
    }

    [Fact]
    [Trait("Rule", "MFG-2")]
    public async Task BOM_cycle_legs_seat_legs()
    {
        var legs = await admin.NewItemAsync();
        var seat = await admin.NewItemAsync();
        await production.BomAsync(legs.ItemId, [seat.ItemId]); // a draft: drafts count
        var seatBom = await production.NewBomAsync(seat.ItemId);

        var response = await production.AddLineAsync(seatBom.BomId, legs.ItemId);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "bom_cycle");
        Assert.Empty((await production.GetBomAsync(seatBom.BomId)).Lines);
    }

    [Fact]
    [Trait("Rule", "MFG-2")]
    public async Task BOM_cycle_three_levels_deep_table_legs_seat_table()
    {
        var table = await admin.NewItemAsync();
        var legs = await admin.NewItemAsync();
        var seat = await admin.NewItemAsync();
        await production.BomAsync(table.ItemId, [legs.ItemId], approve: true);
        await production.BomAsync(legs.ItemId, [seat.ItemId]);
        var seatBom = await production.NewBomAsync(seat.ItemId);

        var response = await production.AddLineAsync(seatBom.BomId, table.ItemId);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "bom_cycle");
    }

    [Fact]
    [Trait("Rule", "MFG-2")]
    public async Task Changing_a_line_to_a_component_that_closes_a_cycle_is_rejected()
    {
        var legs = await admin.NewItemAsync();
        var seat = await admin.NewItemAsync();
        var screws = await admin.NewItemAsync(manufacturable: false);
        await production.BomAsync(legs.ItemId, [seat.ItemId]);
        var seatBom = await production.BomAsync(seat.ItemId, [screws.ItemId]);
        var line = seatBom.Lines.Single();

        var response = await production.PutAsJsonAsync($"/api/boms/{seatBom.BomId}/lines/{line.BomLineId}", new BomLineRequest(legs.ItemId, 1, 0), Cancel);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "bom_cycle");
        Assert.Equal(screws.ItemId, (await production.GetBomAsync(seatBom.BomId)).Lines.Single().ComponentItemId);
    }

    [Fact]
    [Trait("Rule", "MFG-2")]
    public async Task Obsolete_BOMs_do_not_count_but_copying_one_back_does()
    {
        var legs = await admin.NewItemAsync();
        var seat = await admin.NewItemAsync();
        var legsBom = await production.BomAsync(legs.ItemId, [seat.ItemId], approve: true);
        await (await production.MakeObsoleteAsync(legsBom.BomId)).ReadAsync<BomDetails>();

        var seatBom = await production.BomAsync(seat.ItemId, [legs.ItemId]); // legs -> seat no longer counts
        var copy = await production.NewRevisionAsync(legsBom.BomId); // would bring it back

        Assert.Equal(legs.ItemId, seatBom.Lines.Single().ComponentItemId);
        await copy.AssertProblemAsync(HttpStatusCode.Conflict, "bom_cycle");
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-2")]
    public async Task Two_line_changes_at_once_cannot_close_a_cycle_between_them()
    {
        var legs = await admin.NewItemAsync();
        var seat = await admin.NewItemAsync();
        var legsBom = await production.NewBomAsync(legs.ItemId);
        var seatBom = await production.NewBomAsync(seat.ItemId);

        var responses = await AtOnceAsync(
            () => production.AddLineAsync(legsBom.BomId, seat.ItemId),
            () => production.AddLineAsync(seatBom.BomId, legs.ItemId));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        await responses.Single(response => response.StatusCode != HttpStatusCode.Created).AssertProblemAsync(HttpStatusCode.Conflict, "bom_cycle");
        await api.AssertConsistentAsync();
    }

    // MFG-3: approved BOMs have an approver and don't overlap in time.

    [Fact]
    [Trait("Rule", "MFG-3")]
    public async Task Approving_a_revision_ends_the_earlier_one_the_day_before_it_starts()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync();
        var a = await production.BomAsync(table.ItemId, [legs.ItemId], approve: true, from: January);
        var b = await (await production.NewRevisionAsync(a.BomId, new DateOnly(2027, 3, 1))).ReadAsync<BomDetails>();

        var approved = await (await production.ApproveAsync(b.BomId)).ReadAsync<BomDetails>();

        var ended = await production.GetBomAsync(a.BomId);
        Assert.Equal(("APPROVED", (DateOnly?)new DateOnly(2027, 2, 28)), (ended.Status, ended.EffectiveTo));
        Assert.Equal(("APPROVED", (DateOnly?)null), (approved.Status, approved.EffectiveTo));
        Assert.Equal([a.BomId], (await ListAsync($"itemId={table.ItemId}&status=APPROVED&effectiveOn=2027-02-28")).Items.Select(bom => bom.BomId));
        Assert.Equal([b.BomId], (await ListAsync($"itemId={table.ItemId}&status=APPROVED&effectiveOn=2027-03-01")).Items.Select(bom => bom.BomId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-3")]
    public async Task Approved_revisions_of_one_item_cannot_overlap()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync();
        var later = await production.BomAsync(table.ItemId, [legs.ItemId], approve: true, from: new DateOnly(2027, 3, 1));
        var earlier = await production.NewBomAsync(table.ItemId, January, new DateOnly(2027, 12, 31));
        await (await production.AddLineAsync(earlier.BomId, legs.ItemId)).ReadAsync<BomDetails>();

        var response = await production.ApproveAsync(earlier.BomId);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "bom_overlap");
        Assert.Equal("DRAFT", (await production.GetBomAsync(earlier.BomId)).Status);
        Assert.Null((await production.GetBomAsync(later.BomId)).EffectiveTo);
    }

    // MFG-4: an approved BOM can't be edited; a new revision copies it.

    [Fact]
    [Trait("Rule", "MFG-4")]
    public async Task An_approved_BOM_cannot_be_edited()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync();
        var top = await admin.NewItemAsync();
        var bom = await production.BomAsync(table.ItemId, [legs.ItemId], approve: true);
        var line = bom.Lines.Single();

        HttpResponseMessage[] responses =
        [
            await production.AddLineAsync(bom.BomId, top.ItemId),
            await production.PutAsJsonAsync($"/api/boms/{bom.BomId}/lines/{line.BomLineId}", new BomLineRequest(legs.ItemId, 8, 0), Cancel),
            await production.DeleteAsync($"/api/boms/{bom.BomId}/lines/{line.BomLineId}", Cancel),
            await production.PutAsJsonAsync($"/api/boms/{bom.BomId}", new BomRequest(5, January, null), Cancel),
            await production.DeleteAsync($"/api/boms/{bom.BomId}", Cancel),
            await production.ApproveAsync(bom.BomId),
        ];

        foreach (var response in responses)
        {
            await response.AssertProblemAsync(HttpStatusCode.Conflict, "bom_not_draft");
        }
        Assert.Equivalent(bom, await production.GetBomAsync(bom.BomId), strict: true);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-4")]
    public async Task A_new_revision_copies_the_lines_into_a_draft()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync();
        var top = await admin.NewItemAsync();
        var a = await production.BomAsync(table.ItemId, [legs.ItemId, top.ItemId], approve: true, from: January);

        var response = await production.NewRevisionAsync(a.BomId, new DateOnly(2027, 6, 1));
        var b = await response.ReadAsync<BomDetails>();
        var changed = await (await production.PutAsJsonAsync($"/api/boms/{b.BomId}/lines/{b.Lines[0].BomLineId}", new BomLineRequest(legs.ItemId, 6, 2), Cancel))
            .ReadAsync<BomDetails>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(("B", "DRAFT", new DateOnly(2027, 6, 1), (int?)null), (b.Revision, b.Status, b.EffectiveFrom, b.ApprovedBy));
        Assert.Equal(Lines(a), Lines(b));
        Assert.Equal((6m, 2m), (changed.Lines[0].QuantityPer, changed.Lines[0].ScrapPercent));
        Assert.Equal(Lines(a), Lines(await production.GetBomAsync(a.BomId))); // the approved revision stays as it was
        await api.AssertConsistentAsync();
    }

    // MFG-9, checked again when a BOM ends or is retired. MFG-9 itself is tested with production orders (M3).

    [Fact]
    public async Task A_revision_an_unfinished_production_order_needs_is_neither_ended_nor_retired()
    {
        // Sample data: production order UE-2026-0004 is PLANNED, starts on 16 Nov 2026 and uses revision A of MM-0002's BOM.
        var a = await SampleBomAsync("MM-0002");
        var tooEarly = await (await production.NewRevisionAsync(a, new DateOnly(2026, 11, 1))).ReadAsync<BomDetails>();

        var approve = await production.ApproveAsync(tooEarly.BomId);
        var retire = await production.MakeObsoleteAsync(a);
        var later = await (await production.NewRevisionAsync(a, new DateOnly(2026, 11, 17))).ReadAsync<BomDetails>();
        var approveLater = await production.ApproveAsync(later.BomId); // the order starts while A is still in effect

        await approve.AssertProblemAsync(HttpStatusCode.Conflict, "bom_in_use");
        await retire.AssertProblemAsync(HttpStatusCode.Conflict, "bom_in_use");
        Assert.Equal("APPROVED", (await approveLater.ReadAsync<BomDetails>()).Status);
        Assert.Equal(new DateOnly(2026, 11, 16), (await production.GetBomAsync(a)).EffectiveTo);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_revision_only_finished_production_orders_used_can_be_retired()
    {
        // Sample data: only UE-2026-0001, which is COMPLETED, uses revision A of YM-0001's BOM.
        var a = await SampleBomAsync("YM-0001");

        var retired = await (await production.MakeObsoleteAsync(a)).ReadAsync<BomDetails>();
        var again = await production.MakeObsoleteAsync(a);

        Assert.Equal(("OBSOLETE", "Obsolete"), (retired.Status, retired.StatusLabel));
        await again.AssertProblemAsync(HttpStatusCode.Conflict, "bom_not_approved");
        await api.AssertConsistentAsync();
    }

    private static IEnumerable<(int, int, decimal, decimal)> Lines(BomDetails bom) =>
        bom.Lines.Select(line => (line.LineNo, line.ComponentItemId, line.QuantityPer, line.ScrapPercent));

    private async Task<Paged<BomSummary>> ListAsync(string query) =>
        (await production.GetFromJsonAsync<Paged<BomSummary>>($"/api/boms?{query}", Cancel))!;

    private Task<int> SampleBomAsync(string itemCode) =>
        api.QueryAsync<int>("SELECT bom_id FROM engineering.bom JOIN core.item USING (item_id) WHERE item_code = $1 AND revision = 'A'", itemCode);

    private Task<int> EmployeeIdAsync(string role) =>
        api.QueryAsync<int>("SELECT employee_id FROM core.employee WHERE employee_no = $1", DevelopmentUsers.For(role).EmployeeNo);

    private async Task RetireItemAsync(int itemId) =>
        await (await admin.PostAsync($"/api/items/{itemId}/deactivate", null, Cancel)).ReadAsync<object>();

    /// <summary>
    /// Makes line changes that would otherwise race really run at the same moment: the test holds the BOM graph lock
    /// (BomGraph.LockGraphAsync) while they start, so both wait inside their commands, then lets them go.
    /// </summary>
    private async Task<HttpResponseMessage[]> AtOnceAsync(params Func<Task<HttpResponseMessage>>[] sends)
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using var hold = await connection.BeginTransactionAsync(Cancel);
        await using (var lockGraph = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext('engineering.bom graph'))", connection, hold))
        {
            await lockGraph.ExecuteNonQueryAsync(Cancel);
        }

        var requests = sends.Select(send => send()).ToList();
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (await api.QueryAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") < requests.Count)
        {
            if (DateTime.UtcNow > deadline || requests.Any(request => request.IsCompleted))
            {
                Assert.Fail("Not every request waited for the BOM graph lock: " +
                            string.Join(", ", requests.Where(request => request.IsCompleted).Select(request => (int)request.Result.StatusCode)));
            }
            await Task.Delay(20, Cancel);
        }
        await hold.CommitAsync(Cancel);
        return await Task.WhenAll(requests);
    }
}
