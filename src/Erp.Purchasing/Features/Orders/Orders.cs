using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;
using Erp.Shared.Resources;

namespace Erp.Purchasing.Features.Orders;

/// <param name="ItemId">What to order: an active, purchasable item (PUR-1). Leave it out to take the requisition line's item.</param>
/// <param name="Quantity">How much, in the item's unit; whole for items counted in pieces (CORE-6).</param>
/// <param name="UnitPrice">Price per unit before tax. Leave it out to use the supplier's price list.</param>
/// <param name="RequisitionLineId">The approved requisition line this covers, if any. Its item must be the same (PUR-2).</param>
public sealed record OrderLineRequest(
    int? ItemId,
    [Range(typeof(decimal), "0.001", "999999999.999")] decimal Quantity,
    [Range(typeof(decimal), "0", "9999999999.99")] decimal? UnitPrice = null,
    int? RequisitionLineId = null);

/// <param name="SupplierId">An active supplier (CORE-3).</param>
/// <param name="ExpectedOn">When the goods should arrive: on or after the order date.</param>
/// <param name="OrderedOn">The order date, today by default; not in the future.</param>
/// <param name="CurrencyCode">TRY by default.</param>
/// <param name="PaymentTermsDays">Days to pay; the supplier's terms by default, else 30.</param>
/// <param name="ShippingAddress">Where to deliver.</param>
/// <param name="Notes">Free text.</param>
/// <param name="Lines">The lines, optional: they can be added to the draft later.</param>
public sealed record OrderRequest(
    [Required] int? SupplierId,
    [Required] DateOnly? ExpectedOn,
    DateOnly? OrderedOn = null,
    [RegularExpression("^[A-Z]{3}$")] string? CurrencyCode = null,
    [Range(0, 3650)] int? PaymentTermsDays = null,
    [StringLength(500)] string? ShippingAddress = null,
    [StringLength(2000)] string? Notes = null,
    IReadOnlyList<OrderLineRequest>? Lines = null);

/// <param name="RequisitionLineId">A line of the requisition that isn't on an order yet.</param>
/// <param name="UnitPrice">Price per unit before tax. Leave it out to use the supplier's price list.</param>
public sealed record RequisitionLineToOrder(
    [Required] int? RequisitionLineId,
    [Range(typeof(decimal), "0", "9999999999.99")] decimal? UnitPrice = null);

/// <param name="SupplierId">An active supplier (CORE-3).</param>
/// <param name="ExpectedOn">When the goods should arrive; the requisition's required-by date by default.</param>
/// <param name="CurrencyCode">TRY by default.</param>
/// <param name="PaymentTermsDays">Days to pay; the supplier's terms by default, else 30.</param>
/// <param name="ShippingAddress">Where to deliver.</param>
/// <param name="Lines">
/// The requisition's lines to order from this supplier. Leave it out to order every line that isn't on an order yet, at
/// the supplier's list prices.
/// </param>
public sealed record OrderFromRequisitionRequest(
    [Required] int? SupplierId,
    DateOnly? ExpectedOn = null,
    [RegularExpression("^[A-Z]{3}$")] string? CurrencyCode = null,
    [Range(0, 3650)] int? PaymentTermsDays = null,
    [StringLength(500)] string? ShippingAddress = null,
    [MinLength(1)] IReadOnlyList<RequisitionLineToOrder>? Lines = null);

/// <param name="Quantity">The new quantity.</param>
/// <param name="UnitPrice">The new price per unit before tax: required, so leaving it out can't make the line free. 0 is allowed.</param>
public sealed record OrderLineChange(
    [Range(typeof(decimal), "0.001", "999999999.999")] decimal Quantity,
    [Required, Range(typeof(decimal), "0", "9999999999.99")] decimal? UnitPrice);

public sealed record OrderLineDetails(
    int OrderLineId, int LineNo, int? RequisitionLineId, int ItemId, string ItemCode, string ItemName,
    decimal Quantity, decimal UnitPrice, decimal ReceivedQuantity, decimal OpenQuantity, decimal NetAmount);

public sealed record OrderDetails(
    int OrderId, string OrderNo, int SupplierId, string SupplierName, DateOnly OrderedOn, DateOnly ExpectedOn,
    int PaymentTermsDays, string CurrencyCode, string Status, int CreatedBy, int? ApprovedBy, string? ShippingAddress,
    string? Notes, decimal NetAmount, IReadOnlyList<OrderLineDetails> Lines)
{
    /// <summary>Status in the caller's language.</summary>
    public string StatusLabel => Labels.Get("purchase_order_status", Status);
}

public sealed record OrderSummary(int OrderId, string OrderNo, int SupplierId, string SupplierName, DateOnly OrderedOn, DateOnly ExpectedOn, string CurrencyCode, string Status)
{
    /// <summary>Status in the caller's language.</summary>
    public string StatusLabel => Labels.Get("purchase_order_status", Status);
}

/// <summary>Creates a DRAFT purchase order, created by the caller.</summary>
public sealed record CreateOrder(OrderRequest Request) : ICreateCommand<OrderDetails>;

/// <summary>
/// Orders an approved requisition's lines from one supplier: the chosen ones, or every line not yet ordered. The
/// requisition closes once all its lines are ordered, so the rest can go to other suppliers.
/// </summary>
public sealed record CreateOrderFromRequisition(int RequisitionId, OrderFromRequisitionRequest Request) : ICreateCommand<OrderDetails>;

/// <summary>Adds a line to a draft order.</summary>
public sealed record AddOrderLine(int OrderId, OrderLineRequest Line) : ICreateCommand<OrderDetails>;

/// <summary>Changes a draft order's line.</summary>
public sealed record ChangeOrderLine(int OrderId, int OrderLineId, OrderLineChange Change) : ICommand<OrderDetails>;

/// <summary>Removes a line from a draft order.</summary>
public sealed record RemoveOrderLine(int OrderId, int OrderLineId) : ICommand<OrderDetails>;

/// <summary>What a status change does to a purchase order.</summary>
public enum OrderAction
{
    /// <summary>DRAFT to APPROVED, with the caller as approver (PUR-3). Supplier and items are checked again.</summary>
    Approve,

    /// <summary>APPROVED to SENT: the supplier has it.</summary>
    Send,

    /// <summary>To CANCELLED, from DRAFT, APPROVED or SENT, while nothing has been received.</summary>
    Cancel,

    /// <summary>APPROVED or SENT to CLOSED: nothing more will be received.</summary>
    Close,
}

/// <summary>Moves a purchase order through its life.</summary>
public sealed record ChangeOrderStatus(int OrderId, OrderAction Action) : ICommand<OrderDetails>;
