using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Erp.Shared.Commands;
using Erp.Shared.Resources;

namespace Erp.Sales.Features.Orders;

public sealed record NewOrder(
    [Required, StringLength(24)] string OrderNo,
    [Range(1, int.MaxValue)] int CustomerId,
    DateOnly OrderedOn,
    [Required, RegularExpression("^[A-Z]{3}$")] string CurrencyCode);

public sealed record OrderLineInput(
    [Range(1, int.MaxValue)] int ItemId,
    [Range(typeof(decimal), "0.001", "999999999.999")] decimal Quantity,
    [Required, Range(typeof(decimal), "0", "9999999999.99")] decimal? UnitPrice,
    [Required, Range(typeof(decimal), "0", "100")] decimal? TaxRate);

public sealed record OrderHeader(int OrderId, string OrderNo, int CustomerId, DateOnly OrderedOn, string CurrencyCode, string Status)
{
    public string StatusLabel => Labels.Get("sales_order_status", Status);
}
public sealed record OrderLineView(int OrderLineId, int OrderId, int LineNo, int ItemId, decimal Quantity, decimal UnitPrice, decimal TaxRate)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrderLineProgress? Progress { get; init; }
}

public sealed record OrderLineProgress(decimal OrderedQuantity, decimal ShippedQuantity,
    decimal RemainingToShipQuantity, decimal AvailableToInvoiceQuantity, bool CanShip, bool CanInvoice,
    bool IsSerialized, DateOnly ShipmentDate, DateOnly InvoiceAsOfDate);

public sealed record OrderDetail(
    int OrderId, string OrderNo, int CustomerId, DateOnly OrderedOn, string CurrencyCode, string Status,
    IReadOnlyList<OrderLineView> Lines)
{
    public string StatusLabel => Labels.Get("sales_order_status", Status);
}

public sealed record CreateOrder(NewOrder Input) : ICreateCommand<OrderHeader>;
public sealed record AddOrderLine(int OrderId, OrderLineInput Input) : ICreateCommand<OrderLineView>;
public sealed record EditOrderLine(int OrderId, int OrderLineId, OrderLineInput Input) : ICommand<OrderLineView>;
public sealed record RemoveOrderLine(int OrderId, int OrderLineId) : ICommand<OrderLineView>;
public sealed record ConfirmOrder(int OrderId) : ICommand<OrderHeader>;
public sealed record CancelOrder(int OrderId) : ICommand<OrderHeader>;

public sealed record PrepareShipmentInput(
    [Range(1, int.MaxValue)] int OrderLineId,
    [Range(1, int.MaxValue)] int LocationId,
    [Range(1, int.MaxValue)] int ResponsibleEmployeeId,
    [Range(typeof(decimal), "0.001", "999999999.999")] decimal Quantity);
public sealed record CompleteShipmentInput(
    [Range(typeof(decimal), "0.001", "999999999.999")] decimal Quantity,
    DateOnly ShippedOn,
    // SAL-16: one for each unit of a serial-numbered item; none for others. Left out of the JSON when it's missing, so a
    // shipment sent before this field existed can still be retried: its request keeps the same hash.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? SerialNumbers = null);
public sealed record PrepareShipment(int OrderId, PrepareShipmentInput Input) : ICreateCommand<ShipmentDocumentView>;
public sealed record CompleteShipment(int OrderId, int DocumentId, CompleteShipmentInput Input) : ICommand<ShipmentDocumentView>;

public sealed class ShipmentDocumentView
{
    public int DocumentId { get; init; }
    public string ShipmentNumber => $"SHP-{DocumentId:D8}";
    public int OrderId { get; init; }
    public int OrderLineId { get; init; }
    public int LocationId { get; init; }
    public decimal PreparedQuantity { get; init; }
    public int CreatedBy { get; init; }
    public int ResponsibleEmployeeId { get; init; }
    public int? ShipmentId { get; init; }
    public bool IsReversed { get; init; }
    public decimal? ActualQuantity { get; init; }
    public int? CompletedBy { get; init; }
    public DateOnly? CompletedOn { get; init; }
}

public sealed record ReassignShipmentInput([Range(1, int.MaxValue)] int ResponsibleEmployeeId);
public sealed record ReassignShipment(int OrderId, int DocumentId, ReassignShipmentInput Input) : ICommand<ShipmentDocumentView>;
