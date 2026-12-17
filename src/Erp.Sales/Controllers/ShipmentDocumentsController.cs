using Erp.Sales.Features.Orders;
using Erp.Shared.Commands;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Sales.Controllers;

[ApiController]
[Route("api/sales-orders/{orderId:int}/shipment-documents")]
public sealed class ShipmentDocumentsController(ICommandRunner commands, ShipmentDocumentQueries queries, ICurrentUser user) : ControllerBase
{
    [HttpGet("{documentId:int}")]
    public Task<ShipmentDocumentView> Get(int orderId, int documentId, CancellationToken ct)
    {
        _ = user.EmployeeId;
        return queries.GetAsync(orderId, documentId, ct);
    }

    [HttpPost, Authorize(Policy = ErpPolicies.WriteSales), RequiresIdempotencyKey]
    public async Task<ActionResult<ShipmentDocumentView>> Prepare(int orderId, PrepareShipmentInput input, CancellationToken ct)
    {
        var document = await commands.ExecuteAsync(new PrepareShipment(orderId, input), ct);
        return CreatedAtAction(nameof(Get), new { orderId, documentId = document.DocumentId }, document);
    }

    [HttpPost("{documentId:int}/completion"), Authorize(Policy = ErpPolicies.WriteSales), RequiresIdempotencyKey]
    public Task<ShipmentDocumentView> Complete(int orderId, int documentId, CompleteShipmentInput input, CancellationToken ct) =>
        commands.ExecuteAsync(new CompleteShipment(orderId, documentId, input), ct);

    [HttpPost("{documentId:int}/responsibility"), Authorize(Policy = ErpPolicies.WriteSales), RequiresIdempotencyKey]
    public Task<ShipmentDocumentView> Reassign(int orderId, int documentId, ReassignShipmentInput input, CancellationToken ct) =>
        commands.ExecuteAsync(new ReassignShipment(orderId, documentId, input), ct);
}
