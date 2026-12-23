using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Adjustments;

internal sealed class RefundReversalHandler(SalesDbContext db, ICurrentUser user, IPostingRules rules)
    : ICommandHandler<ReverseCustomerRefund, RefundReceipt>
{
    public async Task<RefundReceipt> HandleAsync(ReverseCustomerRefund command, CancellationToken ct)
    {
        var input = command.Input;
        if (string.IsNullOrWhiteSpace(input.PaymentNo) || input.PaymentNo.Length > 32
            || input.PaidOn is not DateOnly day || day == default)
            throw new ErpException(SalesErrors.AdjustmentInvalid);
        rules.EnsureNotInFuture(day);

        await db.Database.ExecuteSqlAsync($"""
            SELECT 1 FROM sales.customer_invoice
            WHERE invoice_id = {command.InvoiceId} AND order_id = {command.OrderId}
            FOR NO KEY UPDATE
            """, ct);
        var invoice = await db.CustomerInvoices.AsNoTracking().Include(row => row.Order)
            .SingleOrDefaultAsync(row => row.InvoiceId == command.InvoiceId && row.OrderId == command.OrderId, ct)
            ?? throw new ErpException(SalesErrors.InvoiceNotFound);
        var original = await db.CustomerPayments.AsNoTracking()
            .SingleOrDefaultAsync(row => row.InvoiceId == command.InvoiceId && row.PaymentId == command.RefundId
                && row.PaymentType == "REFUND" && row.ReversesPaymentId == null, ct)
            ?? throw new ErpException(SalesErrors.PaymentNotFound);
        if (day < original.PaidOn)
            throw new ErpException(SalesErrors.AdjustmentDate);
        if (invoice.Status != "ISSUED" || invoice.RefundedAmount < original.Amount
            || await db.CustomerPayments.AnyAsync(row => row.ReversesPaymentId == original.PaymentId, ct))
            throw new ErpException(SalesErrors.PaymentReversalUnavailable);

        var reversal = new CustomerPayment
        {
            PaymentNo = input.PaymentNo.Trim(),
            InvoiceId = invoice.InvoiceId,
            PaymentType = original.PaymentType,
            PaidOn = day,
            Amount = original.Amount,
            RecordedBy = user.EmployeeId,
            ReversesPaymentId = original.PaymentId,
        };
        db.CustomerPayments.Add(reversal);
        await db.CustomerInvoices.Where(row => row.InvoiceId == invoice.InvoiceId)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.RefundedAmount,
                row => row.RefundedAmount - original.Amount), ct);
        await db.SaveChangesAsync(ct);
        return AdjustmentHandlers.ToRefund(reversal, invoice.Order.CurrencyCode,
            invoice.RefundedAmount - original.Amount, AdjustmentHandlers.Balance(invoice) - original.Amount);
    }
}
