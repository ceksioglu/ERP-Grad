using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Resources;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Payments;

public sealed class PaymentQueries(SalesDbContext db, ICurrentUser user)
{
    public async Task<Paged<PaymentHistoryItem>> ListAsync(int orderId, int invoiceId, PageRequest paging, CancellationToken ct)
    {
        _ = user.EmployeeId;
        if (!await db.CustomerInvoices.AnyAsync(row => row.InvoiceId == invoiceId && row.OrderId == orderId, ct))
            throw new ErpException(SalesErrors.InvoiceNotFound);

        var page = await db.CustomerPayments.AsNoTracking()
            .Where(row => row.InvoiceId == invoiceId && row.Invoice.OrderId == orderId)
            .OrderByDescending(row => row.PaymentId)
            .Select(row => new
            {
                row.PaymentId, row.PaymentNo, row.InvoiceId, row.PaidOn, row.Amount, row.Invoice.Order.CurrencyCode,
                row.PaymentType, row.ReversesPaymentId
            })
            .ToPageAsync(paging, ct);

        return new Paged<PaymentHistoryItem>(
            [.. page.Items.Select(row => new PaymentHistoryItem(row.PaymentId, row.PaymentNo, row.InvoiceId, row.PaidOn,
                row.Amount, row.CurrencyCode, row.PaymentType, row.ReversesPaymentId,
                Labels.Get("customer_payment_type", row.PaymentType)))], page.Page, page.PageSize, page.Total);
    }

    public async Task<PaymentView> GetAsync(int orderId, int invoiceId, int paymentId, CancellationToken ct)
    {
        _ = user.EmployeeId;
        return await db.CustomerPayments.AsNoTracking()
            .Where(row => row.PaymentId == paymentId && row.InvoiceId == invoiceId
                && row.Invoice.OrderId == orderId && row.PaymentType == "PAYMENT")
            .Select(row => new PaymentView(row.PaymentId, row.PaymentNo, row.InvoiceId, row.PaidOn,
                row.Amount, row.Invoice.Order.CurrencyCode, row.ReversesPaymentId))
            .SingleOrDefaultAsync(ct) ?? throw new ErpException(SalesErrors.PaymentNotFound);
    }

    internal static PaymentView ToView(CustomerPayment row, string currency) =>
        new(row.PaymentId, row.PaymentNo, row.InvoiceId, row.PaidOn, row.Amount, currency, row.ReversesPaymentId);
}
