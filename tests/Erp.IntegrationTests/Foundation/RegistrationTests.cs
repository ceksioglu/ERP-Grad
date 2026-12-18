using Erp.Api;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Queries;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Foundation;

/// <summary>What the API host can give a module: every contract (real or a stand-in) and every query class.</summary>
public sealed class RegistrationTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static readonly Type[] Contracts =
    [
        .. typeof(IStockPosting).Assembly.GetTypes()
            .Where(type => type.IsInterface && type.Namespace?.StartsWith("Erp.Shared.Contracts.", StringComparison.Ordinal) == true),
    ];

    [Fact]
    public void Every_contract_can_be_used()
    {
        using var scope = api.Services.CreateScope();

        Assert.Equal(8, Contracts.Length);
        Assert.All(Contracts, contract => Assert.NotNull(scope.ServiceProvider.GetService(contract)));
    }

    [Theory]
    [InlineData(typeof(IStockPosting))]
    [InlineData(typeof(IAdminAccounts))]
    [InlineData(typeof(IShipmentCompletionEligibility))]
    [InlineData(typeof(IEmployees))]
    public void Foundation_contracts_are_real(Type contract)
    {
        using var scope = api.Services.CreateScope();

        var implementation = scope.ServiceProvider.GetRequiredService(contract).GetType();

        Assert.NotEqual("Erp.Shared.Contracts.Fakes", implementation.Namespace);
    }

    [Fact]
    public void Every_query_class_can_be_used()
    {
        using var scope = api.Services.CreateScope();
        var queries = ErpModules.All.SelectMany(module => QueryServices.QueryTypes(module.GetType().Assembly)).ToList();

        Assert.Contains(queries, type => type.Name == "UserQueries");
        Assert.All(queries, type => Assert.NotNull(scope.ServiceProvider.GetService(type)));
    }
}
