using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Resources;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Invoices;

public sealed class InvoiceQueries(SalesDbContext db, ICurrentUser user)
{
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
            [.. invoice.CustomerInvoiceLines.OrderBy(row => row.LineNo).Select(ToLineView)]);

    internal static InvoiceLineView ToLineView(CustomerInvoiceLine row)
    {
        // PostgreSQL ROUND(numeric, 2) rounds a midpoint away from zero, not to even.
        var subtotal = decimal.Round(row.Quantity * row.UnitPrice, 2, MidpointRounding.AwayFromZero);
        var tax = decimal.Round(subtotal * row.TaxRate / 100, 2, MidpointRounding.AwayFromZero);
        return new(row.LineNo, row.OrderLineId, row.ItemId, row.Quantity, row.UnitPrice, row.TaxRate, subtotal, tax);
    }
}
