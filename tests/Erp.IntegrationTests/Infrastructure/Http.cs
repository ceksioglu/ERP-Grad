using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Shared.Commands;

namespace Erp.IntegrationTests.Infrastructure;

/// <summary>Request and response helpers for rule tests.</summary>
public static class Http
{
    /// <summary>POSTs JSON with an Idempotency-Key header: a new one unless <paramref name="key"/> is given.</summary>
    public static async Task<HttpResponseMessage> PostWithKeyAsync(this HttpClient client, string url, object body, Guid? key = null, string? language = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add(IdempotencyKey.HeaderName, (key ?? Guid.NewGuid()).ToString());
        if (language is not null)
        {
            request.Headers.Add("Accept-Language", language);
        }
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Sends <paramref name="count"/> requests at the same moment, to test that limits hold under load
    /// (like database/tests/concurrency-test.sh). The function gets the request's number, 1 to count.
    /// </summary>
    public static async Task<HttpResponseMessage[]> ParallelAsync(int count, Func<int, Task<HttpResponseMessage>> send)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(1, count).Select(async number =>
        {
            await start.Task;
            return await send(number);
        }).ToList();
        start.SetResult();
        return await Task.WhenAll(requests);
    }

    /// <summary>Checks an error response: its status and code. Returns the ProblemDetails for more checks.</summary>
    public static async Task<JsonElement> AssertProblemAsync(this HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, $"Expected {(int)status} {code}, got {(int)response.StatusCode}: {body}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonDocument.Parse(body).RootElement;
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"Expected success, got {(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, JsonSerializerOptions.Web)!;
    }
}
