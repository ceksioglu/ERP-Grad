using System.Collections.Concurrent;
using Erp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Foundation;

/// <summary>
/// The OpenAPI document names each type's schema by the type's short name, and keeps one schema per name. Two request
/// or response types with the same short name in different modules, such as a ReceiptRequest in Purchasing and in
/// Manufacturing, become one schema without a warning: one endpoint is then described with the other's fields, and so
/// are the web app's generated types (npm run api:types). So every type the document describes needs a name no other
/// type has. The test asks the document's own naming, so it sees exactly the types and names the document uses.
/// </summary>
public sealed class OpenApiSchemaNameTests(ErpApi api) : IClassFixture<ErpApi>
{
    /// <summary>Clashes already on main whose fix is on its way. Remove a line once its fix reaches main.</summary>
    private static readonly HashSet<string> KnownClashes =
    [
        "ReceiptRequest", // Purchasing's becomes GoodsReceiptRequest in #88 (5b2dc1f), through cycle/p2p
    ];

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_type_in_the_OpenApi_document_has_a_schema_name_of_its_own()
    {
        var typesByName = await SchemaNamesAsync();

        var clashes = typesByName
            .Where(name => name.Value.Count > 1 && !KnownClashes.Contains(name.Key))
            .OrderBy(name => name.Key, StringComparer.Ordinal)
            .Select(name => $"{name.Key}: {string.Join(", ", name.Value.Select(type => type.FullName).Order(StringComparer.Ordinal))}")
            .ToList();
        Assert.True(clashes.Count == 0,
            "These types share an OpenAPI schema name, so the document describes them as one type. Rename one of each, "
            + $"with a name that says which it is (GoodsReceiptRequest, ProductionReceiptRequest):{Environment.NewLine}"
            + string.Join(Environment.NewLine, clashes));
    }

    [Fact]
    public async Task The_check_sees_every_type_in_the_document()
    {
        var typesByName = await SchemaNamesAsync();

        Assert.Contains("UserDetails", typesByName.Keys);
        Assert.Contains("PagedOfUserDetails", typesByName.Keys); // a generic type gets its arguments in its name
        Assert.True(typesByName.Count > 100, $"Only {typesByName.Count} schemas were named.");
    }

    /// <summary>Builds the document once, with the default naming wrapped to note which types got each name.</summary>
    private async Task<IReadOnlyDictionary<string, IReadOnlySet<Type>>> SchemaNamesAsync()
    {
        var named = new ConcurrentDictionary<string, ConcurrentDictionary<Type, byte>>(StringComparer.Ordinal);
        await using var host = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigureAll<OpenApiOptions>(options =>
            {
                var name = options.CreateSchemaReferenceId;
                options.CreateSchemaReferenceId = type =>
                {
                    var id = name(type);
                    if (id is not null)
                    {
                        named.GetOrAdd(id, _ => new ConcurrentDictionary<Type, byte>()).TryAdd(type.Type, 0);
                    }
                    return id;
                };
            })));

        var response = await host.CreateClient().GetAsync("/openapi/v1.json", Cancel);

        response.EnsureSuccessStatusCode();
        return named.ToDictionary(pair => pair.Key, IReadOnlySet<Type> (pair) => pair.Value.Keys.ToHashSet(), StringComparer.Ordinal);
    }
}
