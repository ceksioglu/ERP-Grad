using Erp.Sales.Features.Invoices;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Sales.Controllers;

[ApiController]
[Route("api/sales-orders/{orderId:int}/invoices")]
public sealed class SalesInvoicesController(ICommandRunner commands, InvoiceQueries queries) : ControllerBase
{
    /// <summary>Lists invoices and their current balances for one sales order.</summary>
    [HttpGet]
    public Task<Paged<InvoiceHistoryItem>> List(int orderId, [FromQuery] PageRequest paging, CancellationToken ct) =>
        queries.ListAsync(orderId, paging, ct);

    /// <summary>Reads one sales invoice and its current balance.</summary>
    [HttpGet("{invoiceId:int}")]
    public Task<InvoiceView> Get(int orderId, int invoiceId, CancellationToken ct) => queries.GetAsync(orderId, invoiceId, ct);

    /// <summary>Issues a customer invoice against posted shipments.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<InvoiceView>> Issue(int orderId, InvoiceInput input, CancellationToken ct)
    {
        var invoice = await commands.ExecuteAsync(new IssueInvoice(orderId, input), ct);
        return CreatedAtAction(nameof(Get), new { orderId, invoiceId = invoice.InvoiceId }, invoice);
    }
}
