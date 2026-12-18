using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Invoices;

internal sealed class InvoiceHandler(SalesDbContext db, ICurrentUser user, IPostingRules rules)
    : ICommandHandler<IssueInvoice, InvoiceView>
{
    private sealed record PostedLine(int OrderLineId, decimal QuantityAll, decimal QuantityOnDate);

    public async Task<InvoiceView> HandleAsync(IssueInvoice command, CancellationToken ct)
    {
        var input = command.Input;
        if (string.IsNullOrWhiteSpace(input.InvoiceNo) || input.InvoiceNo.Length > 24
            || input.Lines is not { Length: > 0 and <= 100 }
            || input.Lines.Any(line => line is null || line.Quantity <= 0 || decimal.Round(line.Quantity, 3) != line.Quantity)
            || input.Lines.Select(line => line.OrderLineId).Distinct().Count() != input.Lines.Length)
            throw new ErpException(SalesErrors.InvoiceInvalidLines);
        if (input.IssuedOn == default || input.DueOn < input.IssuedOn)
            throw new ErpException(SalesErrors.InvoiceDate);
        rules.EnsureNotInFuture(input.IssuedOn);
        // Same lock as shipment and order confirmation. Re-check persisted values after waiting.
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM sales.sales_order WHERE order_id = {command.OrderId} FOR NO KEY UPDATE", ct);
        var order = await db.SalesOrders.AsNoTracking().SingleOrDefaultAsync(row => row.OrderId == command.OrderId, ct)
            ?? throw new ErpException(SalesErrors.OrderNotFound);
        if (order.Status != "CONFIRMED")
            throw new ErpException(SalesErrors.InvoiceOrderNotConfirmed);
        if (input.IssuedOn < order.OrderedOn)
            throw new ErpException(SalesErrors.InvoiceDate);

        var lineIds = input.Lines.Select(line => line.OrderLineId).ToArray();
        var lines = await db.SalesOrderLines.AsNoTracking()
            .Where(row => row.OrderId == order.OrderId && lineIds.Contains(row.OrderLineId))
            .Include(row => row.Item).ToDictionaryAsync(row => row.OrderLineId, ct);
        if (lines.Count != lineIds.Length)
            throw new ErpException(SalesErrors.LineNotFound);
        // Shipments have no date column; use their original stock posting's date. Reversed
        // postings are not billable. Read Inventory only; never post or adjust stock here.
        var stockMovements = db.StockMovements.AsNoTracking();
        var posted = await (
            from shipment in db.Shipments.AsNoTracking()
            join movement in stockMovements on shipment.MovementId equals movement.MovementId
            where lineIds.Contains(shipment.OrderLineId)
                && !stockMovements.Any(reversal => reversal.ReversesMovementId == movement.MovementId)
            group new { shipment.Quantity, movement.MovedOn } by shipment.OrderLineId into shipments
            select new PostedLine(shipments.Key, shipments.Sum(row => row.Quantity),
                shipments.Sum(row => row.MovedOn <= input.IssuedOn ? row.Quantity : 0m)))
            .ToDictionaryAsync(row => row.OrderLineId, ct);

        var invoice = new CustomerInvoice
        {
            InvoiceNo = input.InvoiceNo.Trim(),
            OrderId = order.OrderId,
            IssuedOn = input.IssuedOn,
            DueOn = input.DueOn,
            Status = "ISSUED",
            IssuedBy = user.EmployeeId,
        };
        var lineNo = 0;
        foreach (var request in input.Lines)
        {
            var line = lines[request.OrderLineId];
            if (line.Item.IsSerialized)
                throw new ErpException(SalesErrors.InvoiceUnsupportedShipment);
            if (line.ReturnedQuantity > 0)
            {
                // Only relax the historical return guard when those units remain
                // consumed by issued invoices. Never reuse a returned unit just
                // because an older invoice was cancelled.
                var stillBilledReturns = await db.SalesReturns.AsNoTracking()
                    .Where(row => row.OrderLineId == line.OrderLineId && row.CreditNote.CustomerInvoice.Status == "ISSUED")
                    .SumAsync(row => row.Quantity, ct);
                if (stillBilledReturns != line.ReturnedQuantity)
                    throw new ErpException(SalesErrors.InvoiceUnsupportedShipment);
            }
            var quantities = posted.GetValueOrDefault(line.OrderLineId);
            // Returned billed units remain consumed by their original invoice, even if credited.
            var billable = Math.Min(quantities?.QuantityAll ?? 0, line.ShippedQuantity) - line.InvoicedQuantity;
            if (request.Quantity > billable)
                throw new ErpException(SalesErrors.InvoiceOverShipped);
            // Invoices implicitly consume earliest live shipments first; the schema tracks
            // cumulative invoice quantity by sales line, not a shipment-to-invoice link.
            if (request.Quantity > (quantities?.QuantityOnDate ?? 0) - line.InvoicedQuantity)
                throw new ErpException(SalesErrors.InvoiceDate);

            var invoiceLine = new CustomerInvoiceLine
            {
                LineNo = ++lineNo, OrderId = order.OrderId, OrderLineId = line.OrderLineId, ItemId = line.ItemId,
                Quantity = request.Quantity, UnitPrice = line.UnitPrice, TaxRate = line.TaxRate,
            };
            invoice.CustomerInvoiceLines.Add(invoiceLine);
            var totals = InvoiceQueries.ToLineView(invoiceLine);
            invoice.SubtotalAmount += totals.SubtotalAmount;
            invoice.TaxAmount += totals.TaxAmount;
        }

        await rules.EnsureWholeQuantitiesAsync([.. invoice.CustomerInvoiceLines.Select(line => new ItemQuantity(line.ItemId, line.Quantity))], ct);
        foreach (var line in invoice.CustomerInvoiceLines.OrderBy(row => row.OrderLineId))
        {
            var updated = await db.SalesOrderLines
                .Where(row => row.OrderId == order.OrderId && row.OrderLineId == line.OrderLineId
                    && row.InvoicedQuantity + line.Quantity <= row.ShippedQuantity)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.InvoicedQuantity,
                    row => row.InvoicedQuantity + line.Quantity), ct);
            if (updated != 1)
                throw new ErpException(SalesErrors.InvoiceOverShipped);
        }
        db.CustomerInvoices.Add(invoice);
        await db.SaveChangesAsync(ct);
        return InvoiceQueries.ToView(invoice, order.CurrencyCode);
    }
}
