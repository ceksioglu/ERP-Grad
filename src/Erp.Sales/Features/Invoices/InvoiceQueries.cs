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
        var returned = await db.SalesReturns.AsNoTracking().Where(row => row.CreditNote.InvoiceId == invoiceId)
            .GroupBy(row => row.OrderLineId).Select(rows => new { rows.Key, Quantity = rows.Sum(row => row.Quantity) })
            .ToDictionaryAsync(row => row.Key, row => row.Quantity, ct);
        return ToView(invoice, invoice.Order.CurrencyCode, returned);
    }

    // returned: what came back of each order line on this invoice; nothing on a new one.
    internal static InvoiceView ToView(CustomerInvoice invoice, string currency, IReadOnlyDictionary<int, decimal>? returned = null) =>
        new(invoice.InvoiceId, invoice.InvoiceNo, invoice.OrderId, invoice.IssuedOn, invoice.DueOn, currency,
            invoice.SubtotalAmount, invoice.TaxAmount, invoice.SubtotalAmount + invoice.TaxAmount, invoice.Status,
            Labels.Get("customer_invoice_status", invoice.Status),
            [.. invoice.CustomerInvoiceLines.OrderBy(row => row.LineNo).Select(row => ToLineView(row, returned?.GetValueOrDefault(row.OrderLineId) ?? 0))], invoice.PaidAmount,
            invoice.SubtotalAmount + invoice.TaxAmount - invoice.CreditedAmount - invoice.PaidAmount + invoice.RefundedAmount,
            invoice.CreditedAmount, invoice.RefundedAmount);

    internal static InvoiceLineView ToLineView(CustomerInvoiceLine row, decimal returned = 0)
    {
        // PostgreSQL ROUND(numeric, 2) rounds a midpoint away from zero, not to even.
        var subtotal = decimal.Round(row.Quantity * row.UnitPrice, 2, MidpointRounding.AwayFromZero);
        var tax = decimal.Round(subtotal * row.TaxRate / 100, 2, MidpointRounding.AwayFromZero);
        return new(row.LineNo, row.OrderLineId, row.ItemId, row.Quantity, row.UnitPrice, row.TaxRate, subtotal, tax, returned);
    }
}
