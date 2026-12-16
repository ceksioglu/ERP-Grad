using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Resources;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Invoices;

public sealed class InvoiceQueries(SalesDbContext db, ICurrentUser user)
{
    public async Task<Paged<InvoiceHistoryItem>> ListAsync(int orderId, PageRequest paging, CancellationToken ct)
    {
        _ = user.EmployeeId;
        if (!await db.SalesOrders.AnyAsync(row => row.OrderId == orderId, ct))
            throw new ErpException(SalesErrors.OrderNotFound);

        var page = await db.CustomerInvoices.AsNoTracking()
            .Where(row => row.OrderId == orderId)
            .OrderByDescending(row => row.InvoiceId)
            .Select(row => new
            {
                row.InvoiceId, row.InvoiceNo, row.OrderId, row.IssuedOn, row.DueOn, row.Order.CurrencyCode,
                TotalAmount = row.SubtotalAmount + row.TaxAmount,
                row.PaidAmount,
                BalanceDue = row.SubtotalAmount + row.TaxAmount - row.CreditedAmount - row.PaidAmount + row.RefundedAmount,
                row.Status
            })
            .ToPageAsync(paging, ct);

        return new Paged<InvoiceHistoryItem>(
            [.. page.Items.Select(row => new InvoiceHistoryItem(row.InvoiceId, row.InvoiceNo, row.OrderId, row.IssuedOn,
                row.DueOn, row.CurrencyCode, row.TotalAmount, row.PaidAmount, row.BalanceDue, row.Status,
                Labels.Get("customer_invoice_status", row.Status)))], page.Page, page.PageSize, page.Total);
    }

    public async Task<InvoiceView> GetAsync(int orderId, int invoiceId, CancellationToken ct)
    {
        _ = user.EmployeeId;
        var invoice = await db.CustomerInvoices.AsNoTracking()
            .Include(row => row.Order).Include(row => row.CustomerInvoiceLines)
            .SingleOrDefaultAsync(row => row.OrderId == orderId && row.InvoiceId == invoiceId, ct)
            ?? throw new ErpException(SalesErrors.InvoiceNotFound);
        return ToView(invoice, invoice.Order.CurrencyCode);
    }

    internal static InvoiceView ToView(CustomerInvoice invoice, string currency) =>
        new(invoice.InvoiceId, invoice.InvoiceNo, invoice.OrderId, invoice.IssuedOn, invoice.DueOn, currency,
            invoice.SubtotalAmount, invoice.TaxAmount, invoice.SubtotalAmount + invoice.TaxAmount, invoice.Status,
            Labels.Get("customer_invoice_status", invoice.Status),
            [.. invoice.CustomerInvoiceLines.OrderBy(row => row.LineNo).Select(ToLineView)], invoice.PaidAmount,
            invoice.SubtotalAmount + invoice.TaxAmount - invoice.CreditedAmount - invoice.PaidAmount + invoice.RefundedAmount);

    internal static InvoiceLineView ToLineView(CustomerInvoiceLine row)
    {
        // PostgreSQL ROUND(numeric, 2) rounds a midpoint away from zero, not to even.
        var subtotal = decimal.Round(row.Quantity * row.UnitPrice, 2, MidpointRounding.AwayFromZero);
        var tax = decimal.Round(subtotal * row.TaxRate / 100, 2, MidpointRounding.AwayFromZero);
        return new(row.LineNo, row.OrderLineId, row.ItemId, row.Quantity, row.UnitPrice, row.TaxRate, subtotal, tax);
    }
}
