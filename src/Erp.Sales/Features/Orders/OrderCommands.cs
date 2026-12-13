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
    [Range(typeof(decimal), "0", "9999999999.99")] decimal UnitPrice,
    [Range(typeof(decimal), "0", "100")] decimal TaxRate);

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

public sealed record ShipmentInput(
    [Range(1, int.MaxValue)] int OrderLineId,
    [Range(1, int.MaxValue)] int LocationId,
    [Range(typeof(decimal), "0.001", "999999999.999")] decimal Quantity,
    DateOnly ShippedOn);

public sealed record ShipmentView(int ShipmentId, int MovementId, int OrderLineId, int LocationId, decimal Quantity);
public sealed record PostShipment(int OrderId, ShipmentInput Input) : ICreateCommand<ShipmentView>;
