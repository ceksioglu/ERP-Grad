using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Api.Controllers;
using Erp.Core.Accounts;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.FileProviders;

namespace Erp.IntegrationTests.Foundation;

/// <summary>The host starts, loads every module, and answers in the caller's language.</summary>
public sealed class ApiHostTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient client = api.Anonymous();
    private readonly HttpClient signedIn = api.LoginAs(ErpRoles.Sales);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task<HttpResponseMessage> Get(string path, string? language = null, HttpClient? caller = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (language is not null)
        {
            request.Headers.Add("Accept-Language", language);
        }
        return await (caller ?? client).SendAsync(request, Cancel);
    }

    [Fact]
    public async Task Health_check_reports_healthy_with_the_database_reachable()
    {
        var response = await Get("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(Cancel));
    }

    [Fact]
    public async Task System_lists_every_module()
    {
        var info = await client.GetFromJsonAsync<SystemInfo>("/api/system", Cancel);

        Assert.Equal(["Core", "Inventory", "Manufacturing", "Sales", "Purchasing", "HR"], info!.Modules);
    }

    [Theory]
    [InlineData(null, "en-US", "The ERP-Grad API is running.")]
    [InlineData("en-US", "en-US", "The ERP-Grad API is running.")]
    [InlineData("tr-TR", "tr-TR", "ERP-Grad API çalışıyor.")]
    [InlineData("tr", "tr", "ERP-Grad API çalışıyor.")]
    [InlineData("tr-TR,tr;q=0.9,en-US;q=0.8", "tr-TR", "ERP-Grad API çalışıyor.")]
    [InlineData("de-DE", "en-US", "The ERP-Grad API is running.")]
    public async Task System_answers_in_the_requested_language(string? acceptLanguage, string language, string message)
    {
        var info = await (await Get("/api/system", acceptLanguage)).Content.ReadFromJsonAsync<SystemInfo>(Cancel);

        Assert.Equal(language, info!.Language);
        Assert.Equal(message, info.Message);
    }

    [Theory]
    [InlineData("en-US", "The resource was not found.")]
    [InlineData("tr-TR", "Kaynak bulunamadı.")]
    public async Task Unknown_route_returns_translated_problem_details_with_a_code(string language, string title)
    {
        var response = await Get("/api/does-not-exist", language, signedIn);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancel));
        Assert.Equal("not_found", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(title, problem.RootElement.GetProperty("title").GetString());
        Assert.Equal(404, problem.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Wrong_method_returns_problem_details_with_a_code()
    {
        var response = await signedIn.DeleteAsync("/api/system", Cancel);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancel));
        Assert.Equal("method_not_allowed", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Anonymous_caller_learns_nothing_about_routes()
    {
        var unknown = await Get("/api/does-not-exist");
        var wrongMethod = await client.DeleteAsync("/api/system", Cancel);

        await unknown.AssertProblemAsync(HttpStatusCode.Unauthorized, "unauthorized");
        await wrongMethod.AssertProblemAsync(HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Fact]
    public async Task OpenApi_document_offers_Accept_Language_on_every_operation()
    {
        using var document = JsonDocument.Parse(await (await Get("/openapi/v1.json")).Content.ReadAsStringAsync(Cancel));

        Assert.Equal("ERP-Grad API", document.RootElement.GetProperty("info").GetProperty("title").GetString());
        var operations = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .ToList();
        Assert.NotEmpty(operations);
        Assert.All(operations, operation => Assert.Contains(
            operation.Value.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "Accept-Language"
                         && parameter.GetProperty("in").GetString() == "header"));
    }

    [Fact]
    public async Task OpenApi_document_shows_the_Idempotency_Key_header_on_writes()
    {
        using var document = JsonDocument.Parse(await (await Get("/openapi/v1.json")).Content.ReadAsStringAsync(Cancel));
        var paths = document.RootElement.GetProperty("paths");

        JsonElement? KeyHeader(string path, string method) =>
            paths.GetProperty(path).GetProperty(method).GetProperty("parameters").EnumerateArray()
                .Cast<JsonElement?>().FirstOrDefault(parameter => parameter!.Value.GetProperty("name").GetString() == "Idempotency-Key");

        static bool Required(JsonElement? parameter) => parameter!.Value.TryGetProperty("required", out var required) && required.GetBoolean();

        Assert.True(Required(KeyHeader("/test/posted-departments", "post")));
        Assert.False(Required(KeyHeader("/test/departments", "post"))); // optional: OpenAPI leaves "required" out
        Assert.Null(KeyHeader("/api/system", "get"));
        Assert.Null(KeyHeader("/api/auth/login", "post")); // requests with a password take no key
        Assert.Null(KeyHeader("/api/users", "post"));
    }

    [Fact]
    public async Task OpenApi_document_declares_the_bearer_token_on_every_signed_in_operation()
    {
        using var document = JsonDocument.Parse(await (await Get("/openapi/v1.json")).Content.ReadAsStringAsync(Cancel));
        var root = document.RootElement;

        bool Secured(string path, string method) => root.GetProperty("paths").GetProperty(path).GetProperty(method).TryGetProperty("security", out _);

        Assert.Equal("bearer", root.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer").GetProperty("scheme").GetString());
        Assert.False(Secured("/api/auth/login", "post"));
        Assert.False(Secured("/api/system", "get"));
        Assert.True(Secured("/api/auth/me", "get"));
        Assert.True(Secured("/api/users", "post"));
        Assert.True(Secured("/test/departments", "post"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("dG9vIHNob3J0")] // base64, but only 9 bytes
    [InlineData("not base64!")]
    public void Api_refuses_to_start_without_a_usable_signing_key(string key)
    {
        using var broken = api.WithWebHostBuilder(builder => builder.UseSetting("Jwt:SigningKey", key));

        var problem = Assert.ThrowsAny<Exception>(() => broken.CreateClient());

        Assert.Contains("Jwt:SigningKey", problem.ToString());
    }

    [Fact]
    public async Task Swagger_UI_is_served_and_the_root_redirects_to_it()
    {
        using var apiOnly = api.WithWebHostBuilder(builder => builder.ConfigureServices((context, _) =>
            context.HostingEnvironment.WebRootFileProvider = new NullFileProvider()));
        using var apiClient = apiOnly.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        var page = await Get("/swagger/index.html", caller: apiClient);
        var root = await Get("/", caller: apiClient);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, root.StatusCode);
        Assert.Equal("/swagger", root.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Serves_the_built_app_and_its_pages_but_never_for_an_unknown_api_address()
    {
        var webRoot = Directory.CreateTempSubdirectory("erp-web-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "index.html"), "<title>ERP-Grad app</title>", Cancel);
            Directory.CreateDirectory(Path.Combine(webRoot.FullName, "assets"));
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "assets", "app.js"), "export {};", Cancel);
            using var files = new PhysicalFileProvider(webRoot.FullName);
            using var withApp = api.WithWebHostBuilder(builder => builder.ConfigureServices((context, _) =>
                context.HostingEnvironment.WebRootFileProvider = files));
            using var anonymous = withApp.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            using var withToken = withApp.CreateClient();
            var token = await api.TokenAsync(DevelopmentUsers.For(ErpRoles.Sales).UserName, ErpApi.Password);
            withToken.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            // The app and its pages, before signing in: the app signs in through the API.
            foreach (var page in new[] { "/", "/manufacturing/work-centers/12", "/sign-in?returnTo=%2F", "/apiary" })
            {
                var response = await anonymous.GetAsync(page, Cancel);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
                Assert.Contains("ERP-Grad app", await response.Content.ReadAsStringAsync(Cancel));
            }
            using var headRequest = new HttpRequestMessage(HttpMethod.Head, "/manufacturing/work-centers/12");
            using var head = await anonymous.SendAsync(headRequest, Cancel);
            Assert.Equal(HttpStatusCode.OK, head.StatusCode);
            Assert.Empty(await head.Content.ReadAsStringAsync(Cancel));
            var script = await anonymous.GetAsync("/assets/app.js", Cancel);
            Assert.Equal(HttpStatusCode.OK, script.StatusCode);
            Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);

            // The API answers as before: its own errors, never the app.
            Assert.Equal(HttpStatusCode.NotFound, (await withToken.GetAsync("/assets/missing.js", Cancel)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/auth/me", Cancel)).StatusCode);
            var unknown = await withToken.GetAsync("/api/does-not-exist", Cancel);
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal("application/problem+json", unknown.Content.Headers.ContentType?.MediaType);
            await (await withToken.GetAsync("/API", Cancel)).AssertProblemAsync(HttpStatusCode.NotFound, "not_found");
            await (await withToken.DeleteAsync("/api/does-not-exist", Cancel)).AssertProblemAsync(HttpStatusCode.NotFound, "not_found");
            await (await withToken.DeleteAsync("/api/system", Cancel))
                .AssertProblemAsync(HttpStatusCode.MethodNotAllowed, "method_not_allowed");
            await (await anonymous.DeleteAsync("/api/system", Cancel))
                .AssertProblemAsync(HttpStatusCode.Unauthorized, "unauthorized");
            Assert.Equal("Healthy", await (await anonymous.GetAsync("/health", Cancel)).Content.ReadAsStringAsync(Cancel));
            Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/openapi/v1.json", Cancel)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/swagger/index.html", Cancel)).StatusCode);
            foreach (var swaggerPath in new[] { "/swagger", "/swagger/" })
            {
                using var swaggerStart = await anonymous.GetAsync(swaggerPath, Cancel);
                Assert.InRange((int)swaggerStart.StatusCode, 300, 399);
                Assert.EndsWith("index.html", swaggerStart.Headers.Location?.OriginalString);
            }
        }
        finally
        {
            webRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Rebuilt_shell_revalidates_without_restarting_the_host()
    {
        var webRoot = Directory.CreateTempSubdirectory("erp-web-rebuild-");
        try
        {
            var indexPath = Path.Combine(webRoot.FullName, "index.html");
            var assets = Directory.CreateDirectory(Path.Combine(webRoot.FullName, "assets"));
            var oldAsset = Path.Combine(assets.FullName, "app-old.js");
            var newAsset = Path.Combine(assets.FullName, "app-new.js");
            var oldStamp = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var newStamp = oldStamp.AddSeconds(10);
            const string oldHtml = "<script type=\"module\" src=\"/assets/app-old.js\"></script>";
            const string newHtml = "<script type=\"module\" src=\"/assets/app-new.js\"></script>";
            var pages = new[] { "/", "/manufacturing/work-centers/12" };

            await File.WriteAllTextAsync(indexPath, oldHtml, Cancel);
            File.SetLastWriteTimeUtc(indexPath, oldStamp.UtcDateTime);
            await File.WriteAllTextAsync(oldAsset, "export const version = 'old';", Cancel);

            using var files = new PhysicalFileProvider(webRoot.FullName);
            using var withApp = api.WithWebHostBuilder(builder => builder.ConfigureServices((context, _) =>
                context.HostingEnvironment.WebRootFileProvider = files));
            using var client = withApp.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            using var withToken = withApp.CreateClient();
            var token = await api.TokenAsync(DevelopmentUsers.For(ErpRoles.Sales).UserName, ErpApi.Password);
            withToken.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            foreach (var page in pages)
            {
                using var initial = await client.GetAsync(page, Cancel);
                Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
                Assert.Equal(oldStamp, initial.Content.Headers.LastModified);
                Assert.Equal(oldHtml, await initial.Content.ReadAsStringAsync(Cancel));
            }
            using var initialAsset = await client.GetAsync("/assets/app-old.js", Cancel);
            Assert.Equal(HttpStatusCode.OK, initialAsset.StatusCode);

            // Match Vite's replacement of the output while this API host is still running.
            File.Delete(indexPath);
            File.Delete(oldAsset);
            await File.WriteAllTextAsync(newAsset, "export const version = 'new';", Cancel);
            await File.WriteAllTextAsync(indexPath, newHtml, Cancel);
            File.SetLastWriteTimeUtc(indexPath, newStamp.UtcDateTime);

            foreach (var page in pages)
            {
                using var stale = new HttpRequestMessage(HttpMethod.Get, page);
                stale.Headers.IfModifiedSince = oldStamp;
                using var refreshed = await client.SendAsync(stale, Cancel);
                Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
                Assert.Equal(newStamp, refreshed.Content.Headers.LastModified);
                Assert.Equal(newHtml, await refreshed.Content.ReadAsStringAsync(Cancel));

                using var current = new HttpRequestMessage(HttpMethod.Get, page);
                current.Headers.IfModifiedSince = newStamp;
                using var unchanged = await client.SendAsync(current, Cancel);
                Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
                Assert.Empty(await unchanged.Content.ReadAsStringAsync(Cancel));

                using var headRequest = new HttpRequestMessage(HttpMethod.Head, page);
                headRequest.Headers.IfModifiedSince = oldStamp;
                using var head = await client.SendAsync(headRequest, Cancel);
                Assert.Equal(HttpStatusCode.OK, head.StatusCode);
                Assert.Equal(newStamp, head.Content.Headers.LastModified);
                Assert.Empty(await head.Content.ReadAsStringAsync(Cancel));
            }

            using var oldScript = await withToken.GetAsync("/assets/app-old.js", Cancel);
            Assert.Equal(HttpStatusCode.NotFound, oldScript.StatusCode);
            using var newScript = await client.GetAsync("/assets/app-new.js", Cancel);
            Assert.Equal(HttpStatusCode.OK, newScript.StatusCode);
            Assert.Contains("'new'", await newScript.Content.ReadAsStringAsync(Cancel));
        }
        finally
        {
            webRoot.Delete(recursive: true);
        }
    }
}
