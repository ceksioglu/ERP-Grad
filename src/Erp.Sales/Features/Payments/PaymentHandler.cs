using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Payments;

internal sealed class PaymentHandler(SalesDbContext db, ICurrentUser user, IPostingRules rules)
    : ICommandHandler<RecordPayment, PaymentReceipt>
{
    public async Task<PaymentReceipt> HandleAsync(RecordPayment command, CancellationToken ct)
    {
        var input = command.Input;
        if (string.IsNullOrWhiteSpace(input.PaymentNo) || input.PaymentNo.Length > 32
            || input.Amount <= 0m || decimal.Round(input.Amount, 2) != input.Amount)
            throw new ErpException(SalesErrors.PaymentInvalid);
        if (input.PaidOn == default)
            throw new ErpException(SalesErrors.PaymentDate);
        rules.EnsureNotInFuture(input.PaidOn);

        // All postings affecting invoice balance must serialize on this row; read the
        // totals after the lock, then save its change and the payment in one transaction.
        await db.Database.ExecuteSqlAsync($"""
            SELECT 1 FROM sales.customer_invoice
            WHERE invoice_id = {command.InvoiceId} AND order_id = {command.OrderId}
            FOR NO KEY UPDATE
            """, ct);
        var invoice = await db.CustomerInvoices.AsNoTracking().Include(row => row.Order)
            .SingleOrDefaultAsync(row => row.OrderId == command.OrderId && row.InvoiceId == command.InvoiceId, ct)
            ?? throw new ErpException(SalesErrors.InvoiceNotFound);
        if (invoice.Status != "ISSUED")
            throw new ErpException(SalesErrors.PaymentInvoiceNotIssued);
        if (input.PaidOn < invoice.IssuedOn)
            throw new ErpException(SalesErrors.PaymentDate);

        var invoiceTotal = invoice.SubtotalAmount + invoice.TaxAmount;
        var balanceDue = invoiceTotal - invoice.CreditedAmount - invoice.PaidAmount + invoice.RefundedAmount;
        if (input.Amount > balanceDue)
            throw new ErpException(SalesErrors.PaymentOverBalance);

        var payment = new CustomerPayment
        {
            PaymentNo = input.PaymentNo.Trim(),
            InvoiceId = invoice.InvoiceId,
            PaymentType = "PAYMENT",
            PaidOn = input.PaidOn,
            Amount = input.Amount,
            RecordedBy = user.EmployeeId,
        };
        db.CustomerPayments.Add(payment);
        await db.CustomerInvoices.Where(row => row.InvoiceId == invoice.InvoiceId && row.OrderId == command.OrderId)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.PaidAmount, row => row.PaidAmount + input.Amount), ct);
        await db.SaveChangesAsync(ct);

        return new(PaymentQueries.ToView(payment, invoice.Order.CurrencyCode),
            invoiceTotal, invoice.PaidAmount + input.Amount, balanceDue - input.Amount);
    }
}
