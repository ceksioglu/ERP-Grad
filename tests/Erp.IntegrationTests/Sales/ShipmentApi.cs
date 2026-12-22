using System.Net;
using Erp.IntegrationTests.Infrastructure;
using Erp.Sales.Features.Orders;

namespace Erp.IntegrationTests.Sales;

internal static class ShipmentApi
{
    internal const int SeededSalesEmployee = 2;

    internal static string Documents(int orderId) => $"/api/sales-orders/{orderId}/shipment-documents";

    internal static async Task<ShipmentDocumentView> PrepareAsync(
        HttpClient client, int orderId, int lineId, int locationId, decimal quantity)
    {
        using var response = await client.PostWithKeyAsync(Documents(orderId),
            new PrepareShipmentInput(lineId, locationId, SeededSalesEmployee, quantity));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<ShipmentDocumentView>();
    }

    internal static Task<HttpResponseMessage> CompleteAsync(
        HttpClient client, ShipmentDocumentView document, decimal quantity, DateOnly shippedOn, Guid? key = null,
        IReadOnlyList<string>? serials = null) =>
        client.PostWithKeyAsync($"{Documents(document.OrderId)}/{document.DocumentId}/completion",
            new CompleteShipmentInput(quantity, shippedOn, serials), key);

    internal static async Task<ShipmentDocumentView> ShipAsync(
        HttpClient client, int orderId, int lineId, int locationId, decimal quantity, DateOnly shippedOn)
    {
        var prepared = await PrepareAsync(client, orderId, lineId, locationId, quantity);
        using var response = await CompleteAsync(client, prepared, quantity, shippedOn);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var completed = await response.ReadAsync<ShipmentDocumentView>();
        Assert.NotNull(completed.ShipmentId);
        return completed;
    }
}
