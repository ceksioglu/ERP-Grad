using Erp.Shared.Contracts.Manufacturing;
using Microsoft.AspNetCore.Mvc;

namespace Erp.IntegrationTests.Manufacturing.TestApi;

/// <summary>Endpoints that exist only in the integration tests: the contracts P2M owns, called the way other modules call them.</summary>
[ApiController]
[Route("test/manufacturing")]
public sealed class ManufacturingTestController(IProductionOrderQueries orders) : ControllerBase
{
    /// <summary>What HR's leave command sees through IProductionOrderQueries (HR-7).</summary>
    [HttpGet("open-orders/{employeeId:int}")]
    public Task<IReadOnlyList<OpenProductionOrder>> OpenOrders(int employeeId, CancellationToken cancellationToken) =>
        orders.OpenOrdersForAsync(employeeId, cancellationToken);
}
