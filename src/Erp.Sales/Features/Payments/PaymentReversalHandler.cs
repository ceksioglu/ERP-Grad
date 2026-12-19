using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Payments;


internal sealed class PaymentReversalHandler(SalesDbContext db, ICurrentUser user, IPostingRules rules)
    : ICommandHandler<ReversePayment, PaymentReceipt>
{
    public async Task<PaymentReceipt> HandleAsync(ReversePayment command, CancellationToken ct)
    {
        var input = command.Input;
        if (string.IsNullOrWhiteSpace(input.PaymentNo) || input.PaymentNo.Length > 32)
            throw new ErpException(SalesErrors.PaymentInvalid);
        if (input.PaidOn == default)
            throw new ErpException(SalesErrors.PaymentDate);
        rules.EnsureNotInFuture(input.PaidOn);

        await db.Database.ExecuteSqlAsync($"""
            SELECT 1 FROM sales.customer_invoice
            WHERE invoice_id = {command.InvoiceId} AND order_id = {command.OrderId}
            FOR NO KEY UPDATE
            """, ct);
        var invoice = await db.CustomerInvoices.AsNoTracking().Include(row => row.Order)
            .SingleOrDefaultAsync(row => row.OrderId == command.OrderId && row.InvoiceId == command.InvoiceId, ct)
            ?? throw new ErpException(SalesErrors.InvoiceNotFound);
        var original = await db.CustomerPayments.AsNoTracking()
            .SingleOrDefaultAsync(row => row.InvoiceId == command.InvoiceId && row.PaymentId == command.PaymentId
                && row.PaymentType == "PAYMENT" && row.ReversesPaymentId == null, ct)
            ?? throw new ErpException(SalesErrors.PaymentNotFound);
        if (input.PaidOn < original.PaidOn)
            throw new ErpException(SalesErrors.PaymentDate);

        var total = invoice.SubtotalAmount + invoice.TaxAmount;
        var paid = invoice.PaidAmount - original.Amount;
        if (paid < 0 || invoice.RefundedAmount > Math.Max(0m, paid + invoice.CreditedAmount - total)
            || await db.CustomerPayments.AnyAsync(row => row.ReversesPaymentId == original.PaymentId, ct))
            throw new ErpException(SalesErrors.PaymentReversalUnavailable);

        var reversal = new CustomerPayment
        {
            PaymentNo = input.PaymentNo.Trim(),
            InvoiceId = invoice.InvoiceId,
            PaymentType = original.PaymentType,
            PaidOn = input.PaidOn,
            Amount = original.Amount,
            RecordedBy = user.EmployeeId,
            ReversesPaymentId = original.PaymentId,
        };
        db.CustomerPayments.Add(reversal);
        await db.CustomerInvoices.Where(row => row.InvoiceId == invoice.InvoiceId && row.OrderId == command.OrderId)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.PaidAmount, row => row.PaidAmount - original.Amount), ct);
        await db.SaveChangesAsync(ct);

        return new(PaymentQueries.ToView(reversal, invoice.Order.CurrencyCode),
            total, paid, total - invoice.CreditedAmount - paid + invoice.RefundedAmount);
    }
}
