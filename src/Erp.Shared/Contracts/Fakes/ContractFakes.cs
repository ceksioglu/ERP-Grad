using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Contracts.Purchasing;
using Erp.Shared.Contracts.Sales;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Erp.Shared.Contracts.Fakes;

/// <summary>
/// Stand-ins for the contracts whose owners haven't built them yet, so callers can be written and tested now.
/// A stand-in changes nothing, returns an empty answer, records the call in <see cref="ContractCallLog"/> and logs
/// a warning that names the owner. When an owner registers the real one in their module, it replaces the stand-in.
/// </summary>
public static class ContractFakes
{
    /// <summary>Called once by the API host, after every module: a contract a module registered keeps its real one.</summary>
    public static IServiceCollection AddContractFakes(this IServiceCollection services)
    {
        services.TryAddSingleton<ContractCallLog>();
        services.TryAddScoped<ISalesPlanning, FakeSalesPlanning>();
        services.TryAddScoped<IRequisitionService, FakeRequisitionService>();
        services.TryAddScoped<IItemUnits, FakeItemUnits>();
        services.TryAddScoped<IProductionOrderQueries, FakeProductionOrderQueries>();
        return services;
    }
}

/// <summary>Records and logs a call to a stand-in.</summary>
internal abstract class Fake<TContract>(ContractCallLog log, ILogger logger, string owner)
{
    protected void Record(string method, params object?[] arguments)
    {
        log.Add(new ContractCall(typeof(TContract), method, arguments));
        logger.LogWarning("{Contract}.{Method} is a stand-in until {Owner} registers the real one; nothing was changed.",
            typeof(TContract).Name, method, owner);
    }
}

internal sealed class FakeSalesPlanning(ContractCallLog log, ILogger<FakeSalesPlanning> logger)
    : Fake<ISalesPlanning>(log, logger, "gmgunel (Sales)"), ISalesPlanning
{
    public Task AddPlannedQuantityAsync(int orderLineId, decimal quantity, CancellationToken cancellationToken)
    {
        Record(nameof(AddPlannedQuantityAsync), orderLineId, quantity);
        return Task.CompletedTask;
    }
}

internal sealed class FakeRequisitionService(ContractCallLog log, ILogger<FakeRequisitionService> logger)
    : Fake<IRequisitionService>(log, logger, "ceksioglu (Purchasing)"), IRequisitionService
{
    /// <summary>Returns 0: no requisition was made.</summary>
    public Task<int> CreateForShortagesAsync(int productionPlanId, IReadOnlyList<ShortageLine> lines, DateOnly requiredBy, CancellationToken cancellationToken)
    {
        Record(nameof(CreateForShortagesAsync), productionPlanId, lines, requiredBy);
        return Task.FromResult(0);
    }

    public Task WithdrawForPlanAsync(int productionPlanId, string planNo, CancellationToken cancellationToken)
    {
        Record(nameof(WithdrawForPlanAsync), productionPlanId, planNo);
        return Task.CompletedTask;
    }
}

internal sealed class FakeItemUnits(ContractCallLog log, ILogger<FakeItemUnits> logger)
    : Fake<IItemUnits>(log, logger, "ceksioglu (Manufacturing)"), IItemUnits
{
    public Task MarkShippedAsync(int shipmentId, int itemId, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken)
    {
        Record(nameof(MarkShippedAsync), shipmentId, itemId, serialNumbers);
        return Task.CompletedTask;
    }

    public Task UndoShipmentAsync(int shipmentId, CancellationToken cancellationToken)
    {
        Record(nameof(UndoShipmentAsync), shipmentId);
        return Task.CompletedTask;
    }

    public Task MarkReturnedAsync(int returnId, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken)
    {
        Record(nameof(MarkReturnedAsync), returnId, serialNumbers);
        return Task.CompletedTask;
    }

    public Task MoveAsync(int transferId, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken)
    {
        Record(nameof(MoveAsync), transferId, serialNumbers);
        return Task.CompletedTask;
    }

    public Task UndoMoveAsync(int transferId, CancellationToken cancellationToken)
    {
        Record(nameof(UndoMoveAsync), transferId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeProductionOrderQueries(ContractCallLog log, ILogger<FakeProductionOrderQueries> logger)
    : Fake<IProductionOrderQueries>(log, logger, "ceksioglu (Manufacturing)"), IProductionOrderQueries
{
    public Task<string?> FindSalesCancellationBlockAsync(int salesOrderId, CancellationToken cancellationToken)
        => throw new InvalidOperationException("Sales cancellation requires real Manufacturing queries.");

    /// <summary>Returns no orders.</summary>
    public Task<IReadOnlyList<OpenProductionOrder>> OpenOrdersForAsync(int employeeId, CancellationToken cancellationToken)
    {
        Record(nameof(OpenOrdersForAsync), employeeId);
        return Task.FromResult<IReadOnlyList<OpenProductionOrder>>([]);
    }
}
