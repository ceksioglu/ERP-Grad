using Erp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.FileProviders;

namespace Erp.IntegrationTests.Purchasing;

/// <summary>
/// Opening a Purchasing screen by its address, or refreshing it, gives the React app. An API route at the same address
/// would win over it, as the old demo pages did.
/// </summary>
public sealed class ScreenAddressTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Every_Purchasing_screen_opens_by_its_address(string environment)
    {
        var webRoot = Directory.CreateTempSubdirectory("erp-web-purchasing-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "index.html"), "<title>ERP-Grad app</title>", Cancel);
            using var files = new PhysicalFileProvider(webRoot.FullName);
            using var withApp = api.WithWebHostBuilder(builder => builder.UseEnvironment(environment).ConfigureServices((context, _) =>
                context.HostingEnvironment.WebRootFileProvider = files));
            using var browser = withApp.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            string[] screens = ["requisitions", "orders", "receipts", "invoices", "payments", "returns"];

            foreach (var address in screens.SelectMany(screen => new[] { $"/purchasing/{screen}", $"/purchasing/{screen}/new", $"/purchasing/{screen}/1" })
                .Append("/purchasing"))
            {
                using var response = await browser.GetAsync(address, Cancel);

                Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}");
                Assert.Contains("ERP-Grad app", await response.Content.ReadAsStringAsync(Cancel));
            }
        }
        finally
        {
            webRoot.Delete(recursive: true);
        }
    }
}
