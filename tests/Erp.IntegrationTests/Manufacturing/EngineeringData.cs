using System.Net;
using System.Net.Http.Json;
using Erp.Core.Features.Items;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Boms;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>
/// Engineering test data, made through the API. Each test makes its own items, so the BOMs one test builds can't
/// close or break a cycle in another's: tests in a class share their database and run in any order.
/// </summary>
internal static class EngineeringData
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static string NewCode() => $"T-{Random.Shared.Next(100_000_000):D8}";

    /// <summary>A new item, made by an Admin. By default a part that's both made and used up in production.</summary>
    public static async Task<ItemDetails> NewItemAsync(this HttpClient admin, bool manufacturable = true, bool consumable = true)
    {
        var response = await admin.PostAsJsonAsync("/api/items", new ItemRequest(
            NewCode(), "Test part", null, "SEMI_FINISHED", "PIECE",
            IsPurchasable: !manufacturable && !consumable, // every item needs a role (CORE-1)
            manufacturable, consumable, IsSellable: false, IsSerialized: false, null, null, null, null), Cancel);
        return await response.ReadAsync<ItemDetails>();
    }

    /// <summary>A new draft BOM for the item.</summary>
    public static async Task<BomDetails> NewBomAsync(this HttpClient client, int itemId, DateOnly? from = null, DateOnly? to = null)
    {
        var response = await client.PostAsJsonAsync("/api/boms", new NewBomRequest(itemId, null, from, to), Cancel);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<BomDetails>();
    }

    public static Task<HttpResponseMessage> AddLineAsync(this HttpClient client, int bomId, int componentId, decimal quantity = 1m) =>
        client.PostAsJsonAsync($"/api/boms/{bomId}/lines", new BomLineRequest(componentId, quantity, 0), Cancel);

    public static Task<HttpResponseMessage> ApproveAsync(this HttpClient client, int bomId) =>
        client.PostWithKeyAsync($"/api/boms/{bomId}/approve", new { });

    public static Task<HttpResponseMessage> MakeObsoleteAsync(this HttpClient client, int bomId) =>
        client.PostWithKeyAsync($"/api/boms/{bomId}/obsolete", new { });

    public static Task<HttpResponseMessage> NewRevisionAsync(this HttpClient client, int bomId, DateOnly? from = null, DateOnly? to = null) =>
        client.PostAsJsonAsync($"/api/boms/{bomId}/revisions", new RevisionRequest(from, to), Cancel);

    public static async Task<BomDetails> GetBomAsync(this HttpClient client, int bomId) =>
        await (await client.GetAsync($"/api/boms/{bomId}", Cancel)).ReadAsync<BomDetails>();

    /// <summary>A BOM for the parent with one line per component, approved if asked.</summary>
    public static async Task<BomDetails> BomAsync(this HttpClient client, int parentId, int[] components, bool approve = false, DateOnly? from = null)
    {
        var bom = await client.NewBomAsync(parentId, from);
        foreach (var component in components)
        {
            await (await client.AddLineAsync(bom.BomId, component)).ReadAsync<BomDetails>();
        }
        return approve ? await (await client.ApproveAsync(bom.BomId)).ReadAsync<BomDetails>() : await client.GetBomAsync(bom.BomId);
    }
}
