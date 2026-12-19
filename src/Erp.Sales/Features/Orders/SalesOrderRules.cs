namespace Erp.Sales.Features.Orders;

/// <summary>
/// Pure rules for draft order changes. A write handler must lock the order
/// and read its current state inside the same transaction before using these rules.
/// </summary>
public static class SalesOrderRules
{
    public enum Status { Draft, Confirmed, Cancelled }

    public enum Rejection
    {
        MustStartAsDraft,
        OrderIsNotDraft,
        EmptyOrder,
        LineBelongsToAnotherOrder,
        ItemIsInactive,
        ItemIsNotSellable
    }

    public static Rejection? CheckCreate(Status requestedStatus) =>
        requestedStatus == Status.Draft ? null : Rejection.MustStartAsDraft;

    // The same guard applies to header edits, deletion, and draft line mutations.
    public static Rejection? CheckEdit(Status currentStatus) =>
        currentStatus == Status.Draft ? null : Rejection.OrderIsNotDraft;

    public static Rejection? CheckLineChange(
        Status currentStatus, int orderId, int? existingLineOrderId, bool isActive, bool isSellable)
    {
        if (CheckEdit(currentStatus) is { } rejection)
            return rejection;
        if (existingLineOrderId is int owner && owner != orderId)
            return Rejection.LineBelongsToAnotherOrder;
        if (!isActive)
            return Rejection.ItemIsInactive;
        return isSellable ? null : Rejection.ItemIsNotSellable;
    }

    // Deleting a line must still be possible when its item became inactive.
    public static Rejection? CheckLineRemoval(Status currentStatus, int orderId, int existingLineOrderId)
    {
        if (CheckEdit(currentStatus) is { } rejection)
            return rejection;
        return orderId == existingLineOrderId ? null : Rejection.LineBelongsToAnotherOrder;
    }

    public static Rejection? CheckConfirmation(Status currentStatus, bool hasLines)
    {
        if (CheckEdit(currentStatus) is { } rejection)
            return rejection;
        return hasLines ? null : Rejection.EmptyOrder;
    }
}
