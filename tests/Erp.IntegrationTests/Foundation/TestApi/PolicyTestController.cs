using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.IntegrationTests.Foundation.TestApi;

/// <summary>One test-only endpoint per policy, answering 204 to whoever the policy lets in.</summary>
[ApiController]
[Route("test/policies")]
public sealed class PolicyTestController : ControllerBase
{
    [HttpPost("admin")]
    [Authorize(Policy = ErpPolicies.Admin)]
    public IActionResult Admin() => NoContent();

    [HttpPost("write-sales")]
    [Authorize(Policy = ErpPolicies.WriteSales)]
    public IActionResult WriteSales() => NoContent();

    [HttpPost("write-purchasing")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public IActionResult WritePurchasing() => NoContent();

    [HttpPost("write-manufacturing")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public IActionResult WriteManufacturing() => NoContent();

    [HttpPost("write-hr")]
    [Authorize(Policy = ErpPolicies.WriteHR)]
    public IActionResult WriteHR() => NoContent();

    [HttpPost("write-inventory")]
    [Authorize(Policy = ErpPolicies.WriteInventory)]
    public IActionResult WriteInventory() => NoContent();

    [HttpPost("read-salaries")]
    [Authorize(Policy = ErpPolicies.ReadSalaries)]
    public IActionResult ReadSalaries() => NoContent();
}
