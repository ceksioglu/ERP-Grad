using Erp.Shared.Contracts.Fakes;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Contracts.Purchasing;
using Erp.Shared.Contracts.Sales;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.UnitTests.Foundation;

/// <summary>Stand-ins for contracts nobody has built yet: they change nothing, answer empty and record the call.</summary>
public sealed class ContractFakeTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static ServiceProvider Services(Action<IServiceCollection>? modules = null)
    {
        var services = new ServiceCollection().AddLogging();
        modules?.Invoke(services);
        return services.AddContractFakes().BuildServiceProvider();
    }

    [Fact]
    public void A_modules_own_registration_replaces_the_stand_in()
    {
        using var services = Services(modules => modules.AddScoped<ISalesPlanning, RealSalesPlanning>());
        using var scope = services.CreateScope();

        Assert.IsType<RealSalesPlanning>(scope.ServiceProvider.GetRequiredService<ISalesPlanning>());
        Assert.IsType<FakeItemUnits>(scope.ServiceProvider.GetRequiredService<IItemUnits>()); // still a stand-in
    }

    [Fact]
    public async Task Stand_ins_record_each_call_and_answer_empty()
    {
        using var services = Services();
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        ShortageLine[] shortages = [new(7, 2.5m)];

        await provider.GetRequiredService<ISalesPlanning>().AddPlannedQuantityAsync(11, 3m, Cancel);
        var requisition = await provider.GetRequiredService<IRequisitionService>().CreateForShortagesAsync(5, shortages, new DateOnly(2026, 12, 31), Cancel);
        await provider.GetRequiredService<IRequisitionService>().WithdrawForPlanAsync(5, "PP-2026-0005", Cancel);
        await provider.GetRequiredService<IItemUnits>().MarkShippedAsync(9, 4, ["SN-1"], Cancel);
        var orders = await provider.GetRequiredService<IProductionOrderQueries>().OpenOrdersForAsync(3, Cancel);

        Assert.Equal(0, requisition);
        Assert.Empty(orders);
        var log = provider.GetRequiredService<ContractCallLog>();
        Assert.Equal([11, 3m], Assert.Single(log.CallsTo<ISalesPlanning>("AddPlannedQuantityAsync")).Arguments);
        Assert.Equal([5, shortages, new DateOnly(2026, 12, 31)], Assert.Single(log.CallsTo<IRequisitionService>("CreateForShortagesAsync")).Arguments);
        Assert.Equal([5, "PP-2026-0005"], Assert.Single(log.CallsTo<IRequisitionService>("WithdrawForPlanAsync")).Arguments);
        Assert.Equal(9, Assert.Single(log.CallsTo<IItemUnits>("MarkShippedAsync")).Arguments[0]);
        Assert.Equal([3], Assert.Single(log.CallsTo<IProductionOrderQueries>("OpenOrdersForAsync")).Arguments);
        Assert.Equal(5, log.Calls.Count);
    }

    private sealed class RealSalesPlanning : ISalesPlanning
    {
        public Task AddPlannedQuantityAsync(int orderLineId, decimal quantity, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
