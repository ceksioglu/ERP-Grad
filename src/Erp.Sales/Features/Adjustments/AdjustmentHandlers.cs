using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Adjustments;

internal sealed class AdjustmentHandlers(SalesDbContext db, ICurrentUser user, IPostingRules rules, IStockPosting stock, IItemUnits itemUnits)
    : ICommandHandler<RecordCustomerReturn, CreditPostingReceipt>,
      ICommandHandler<IssueCreditNote, CreditPostingReceipt>,
      ICommandHandler<RecordRefund, RefundReceipt>,
      ICommandHandler<ReverseUnbilledShipment, ShipmentReversalView>
{
    public async Task<CreditPostingReceipt> HandleAsync(RecordCustomerReturn command, CancellationToken ct)
    {
        var input = command.Input;
        if (input.Lines is not { Length: > 0 and <= 100 }
            || input.Lines.Any(line => line is null || line.OrderLineId <= 0 || line.LocationId <= 0
                || line.Quantity <= 0 || line.Quantity > 999_999_999.999m || decimal.Round(line.Quantity, 3) != line.Quantity)
            || input.Lines.Select(line => line.OrderLineId).Distinct().Count() != input.Lines.Length)
            throw new ErpException(SalesErrors.AdjustmentInvalid);
        ValidateCredit(input.CreditNoteNo, input.Reason, input.ReturnedOn);
        var day = input.ReturnedOn!.Value;
        var employee = user.EmployeeId;

        // Shipment and billing serialize on the order. Then acquire the same invoice lock
        // used by payment/reversal so credit, stock and financial postings use one snapshot.
        await LockOrderAsync(command.OrderId, ct);
        var invoice = await LockInvoiceAsync(command.OrderId, command.InvoiceId, ct);
        RequireIssuedInvoice(invoice, day);
        var requests = input.Lines.OrderBy(line => line.OrderLineId).ToArray();
        var lineIds = requests.Select(line => line.OrderLineId).ToArray();
        var billed = await db.CustomerInvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == invoice.InvoiceId && lineIds.Contains(line.OrderLineId))
            .ToDictionaryAsync(line => line.OrderLineId, ct);
        var ordered = await db.SalesOrderLines.AsNoTracking()
            .Where(line => line.OrderId == command.OrderId && lineIds.Contains(line.OrderLineId))
            .ToDictionaryAsync(line => line.OrderLineId, ct);
        var alreadyCredited = await db.SalesReturns.AsNoTracking()
            .Where(row => row.CreditNote.InvoiceId == invoice.InvoiceId && lineIds.Contains(row.OrderLineId))
            .GroupBy(row => row.OrderLineId).Select(rows => new { Id = rows.Key, Quantity = rows.Sum(row => row.Quantity) })
            .ToDictionaryAsync(row => row.Id, row => row.Quantity, ct);
        decimal subtotal = 0, tax = 0;
        var movements = new List<StockMovementRequest>(requests.Length);
        foreach (var request in requests)
        {
            if (!billed.TryGetValue(request.OrderLineId, out var bill)
                || !ordered.TryGetValue(request.OrderLineId, out var line))
                throw new ErpException(SalesErrors.ReturnLineNotBilled);
            var oldQty = alreadyCredited.GetValueOrDefault(line.OrderLineId);
            if (request.Quantity > bill.Quantity - oldQty
                || request.Quantity > line.ShippedQuantity - line.ReturnedQuantity)
                throw new ErpException(SalesErrors.ReturnOverQuantity);
            // Match cumulative billed subtotal/VAT rounding, even if a fractional line
            // is returned in pieces. Each new credit is the difference from prior credits.
            var before = NominalReturnCredit(oldQty, bill.UnitPrice, bill.TaxRate);
            var after = NominalReturnCredit(oldQty + request.Quantity, bill.UnitPrice, bill.TaxRate);
            subtotal += after.Subtotal - before.Subtotal;
            tax += after.Tax - before.Tax;
            movements.Add(new(StockMovementType.SaleReturn, request.LocationId, line.ItemId, request.Quantity, day));
        }

        // Earlier financial-only credits are invoice-wide, not allocated to items. Preserve the
        // physical return and cap its nominal billed credit separately to the remaining net and VAT.
        // A zero-valued note still records which invoice and stock return were corrected.
        var room = await CreditRoomAsync(invoice, ct);
        subtotal = Math.Min(subtotal, Math.Max(0, room.Subtotal));
        tax = Math.Min(tax, Math.Max(0, room.Tax));
        EnsureWithinCreditRoom(invoice, subtotal, tax, room);
        var note = NewCredit(invoice, input.CreditNoteNo, input.Reason, day, subtotal, tax, employee);
        var ids = await stock.PostAsync(movements, ct);
        var returns = new List<SalesReturn>(requests.Length);
        for (var i = 0; i < requests.Length; i++)
        {
            var request = requests[i];
            var line = ordered[request.OrderLineId];
            returns.Add(new SalesReturn
            {
                OrderId = command.OrderId, OrderLineId = line.OrderLineId, ItemId = line.ItemId,
                LocationId = request.LocationId, Quantity = request.Quantity,
                MovementId = ids[i], MovementType = "SALE_RETURN",
            });
            var updated = await db.SalesOrderLines.Where(row => row.OrderId == command.OrderId
                    && row.OrderLineId == request.OrderLineId && row.ReturnedQuantity + request.Quantity <= row.ShippedQuantity)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.ReturnedQuantity, row => row.ReturnedQuantity + request.Quantity), ct);
            if (updated != 1)
                throw new ErpException(SalesErrors.ReturnOverQuantity);
        }
        returns.ForEach(note.SalesReturns.Add);
        var receipt = await SaveCreditAsync(invoice, note, ct);
        // SAL-16: exactly the units named come back. Also for ordinary items, which take no serial numbers.
        for (var i = 0; i < requests.Length; i++)
            await itemUnits.MarkReturnedAsync(returns[i].ReturnId, requests[i].SerialNumbers ?? [], ct);
        return receipt;
    }

    public async Task<CreditPostingReceipt> HandleAsync(IssueCreditNote command, CancellationToken ct)
    {
        var input = command.Input;
        ValidateCredit(input.CreditNoteNo, input.Reason, input.IssuedOn);
        if (input.SubtotalAmount is not decimal subtotal || input.TaxAmount is not decimal tax
            || !Money(subtotal) || !Money(tax) || subtotal + tax == 0)
            throw new ErpException(SalesErrors.AdjustmentInvalid);
        var day = input.IssuedOn!.Value;
        var invoice = await LockInvoiceAsync(command.OrderId, command.InvoiceId, ct);
        RequireIssuedInvoice(invoice, day);
        EnsureWithinCreditRoom(invoice, subtotal, tax, await CreditRoomAsync(invoice, ct));
        var note = NewCredit(invoice, input.CreditNoteNo, input.Reason, day, subtotal, tax, user.EmployeeId);
        return await SaveCreditAsync(invoice, note, ct);
    }

    public async Task<RefundReceipt> HandleAsync(RecordRefund command, CancellationToken ct)
    {
        var input = command.Input;
        if (string.IsNullOrWhiteSpace(input.PaymentNo) || input.PaymentNo.Length > 32
            || input.PaidOn is not DateOnly day || day == default
            || input.Amount is not decimal amount || amount == 0 || !Money(amount))
            throw new ErpException(SalesErrors.AdjustmentInvalid);
        rules.EnsureNotInFuture(day);

        var invoice = await LockInvoiceAsync(command.OrderId, command.InvoiceId, ct);
        if (day < invoice.IssuedOn)
            throw new ErpException(SalesErrors.AdjustmentDate);
        var overpaid = -Balance(invoice);
        if (amount > overpaid)
            throw new ErpException(SalesErrors.RefundOverpaid);
        // Refuse to backdate a refund past the ledger entries that established its
        // available balance. The invoice row lock also serializes against reversals.
        var latestNote = await db.CreditNotes.Where(row => row.InvoiceId == invoice.InvoiceId)
            .MaxAsync(row => (DateOnly?)row.IssuedOn, ct);
        var latestPayment = await db.CustomerPayments.Where(row => row.InvoiceId == invoice.InvoiceId)
            .MaxAsync(row => (DateOnly?)row.PaidOn, ct);
        if (latestNote > day || latestPayment > day)
            throw new ErpException(SalesErrors.AdjustmentDate);

        var refund = new CustomerPayment
        {
            PaymentNo = input.PaymentNo.Trim(), InvoiceId = invoice.InvoiceId, PaymentType = "REFUND",
            PaidOn = day, Amount = amount, RecordedBy = user.EmployeeId,
        };
        db.CustomerPayments.Add(refund);
        await db.CustomerInvoices.Where(row => row.InvoiceId == invoice.InvoiceId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.RefundedAmount, row => row.RefundedAmount + amount), ct);
        await db.SaveChangesAsync(ct);
        return ToRefund(refund, invoice.Order.CurrencyCode, invoice.RefundedAmount + amount, Balance(invoice) + amount);
    }

    public async Task<ShipmentReversalView> HandleAsync(ReverseUnbilledShipment command, CancellationToken ct)
    {
        if (!ValidReason(command.Input.Reason))
            throw new ErpException(SalesErrors.AdjustmentInvalid);
        await LockOrderAsync(command.OrderId, ct);
        var shipment = await db.Shipments.AsNoTracking().Include(row => row.SalesOrderLine)
            .SingleOrDefaultAsync(row => row.ShipmentId == command.ShipmentId && row.SalesOrderLine.OrderId == command.OrderId, ct)
            ?? throw new ErpException(SalesErrors.ShipmentNotFound);
        var line = shipment.SalesOrderLine;
        // Invoice lines do not identify individual shipments. Do not guess which
        // shipment an invoice consumed when this sales line has already been billed.
        if (line.InvoicedQuantity > 0 || line.ReturnedQuantity > 0
            || await db.CustomerInvoiceLines.AnyAsync(row => row.OrderLineId == line.OrderLineId, ct))
            throw new ErpException(SalesErrors.ShipmentAlreadyBilled);
        var reversalId = await stock.ReverseAsync(shipment.MovementId, command.Input.Reason.Trim(), ct);
        await itemUnits.UndoShipmentAsync(shipment.ShipmentId, ct); // SAL-16: the same units go back in stock
        var updated = await db.SalesOrderLines.Where(row => row.OrderLineId == line.OrderLineId
                && row.ShippedQuantity >= shipment.Quantity)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.ShippedQuantity, row => row.ShippedQuantity - shipment.Quantity), ct);
        if (updated != 1)
            throw new ErpException(SalesErrors.ReturnOverQuantity);
        return new(shipment.ShipmentId, reversalId, line.OrderLineId, shipment.Quantity);
    }

    private async Task LockOrderAsync(int orderId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.sales_order WHERE order_id = {orderId} FOR NO KEY UPDATE", ct);
    }

    private async Task<CustomerInvoice> LockInvoiceAsync(int orderId, int invoiceId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"""
            SELECT 1 FROM sales.customer_invoice WHERE invoice_id = {invoiceId} AND order_id = {orderId}
            FOR NO KEY UPDATE
            """, ct);
        return await db.CustomerInvoices.AsNoTracking().Include(row => row.Order)
            .SingleOrDefaultAsync(row => row.OrderId == orderId && row.InvoiceId == invoiceId, ct)
            ?? throw new ErpException(SalesErrors.InvoiceNotFound);
    }

    private void ValidateCredit(string number, string reason, DateOnly? day)
    {
        if (string.IsNullOrWhiteSpace(number) || number.Length > 24 || !ValidReason(reason)
            || day is not DateOnly date || date == default)
            throw new ErpException(SalesErrors.AdjustmentInvalid);
        rules.EnsureNotInFuture(date);
    }

    private static void RequireIssuedInvoice(CustomerInvoice invoice, DateOnly day)
    {
        if (invoice.Status != "ISSUED")
            throw new ErpException(SalesErrors.PaymentInvoiceNotIssued);
        if (day < invoice.IssuedOn)
            throw new ErpException(SalesErrors.AdjustmentDate);
    }

    private async Task<(decimal Subtotal, decimal Tax)> CreditRoomAsync(CustomerInvoice invoice, CancellationToken ct)
    {
        var notes = db.CreditNotes.AsNoTracking().Where(row => row.InvoiceId == invoice.InvoiceId
            && row.ReversesCreditNoteId == null
            && !db.CreditNotes.Any(reversal => reversal.ReversesCreditNoteId == row.CreditNoteId));
        var previousSubtotal = await notes.SumAsync(row => row.SubtotalAmount, ct);
        var previousTax = await notes.SumAsync(row => row.TaxAmount, ct);
        return (invoice.SubtotalAmount - previousSubtotal, invoice.TaxAmount - previousTax);
    }

    private static void EnsureWithinCreditRoom(CustomerInvoice invoice, decimal subtotal, decimal tax,
        (decimal Subtotal, decimal Tax) room)
    {
        if (subtotal + tax > Total(invoice) - invoice.CreditedAmount || subtotal > room.Subtotal || tax > room.Tax)
            throw new ErpException(SalesErrors.CreditOverInvoice);
    }

    private async Task<CreditPostingReceipt> SaveCreditAsync(CustomerInvoice invoice, CreditNote note, CancellationToken ct)
    {
        var amount = note.SubtotalAmount + note.TaxAmount;
        db.CreditNotes.Add(note);
        await db.CustomerInvoices.Where(row => row.InvoiceId == invoice.InvoiceId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.CreditedAmount, row => row.CreditedAmount + amount), ct);
        await db.SaveChangesAsync(ct);
        return new(ToCredit(note, invoice.Order.CurrencyCode), invoice.CreditedAmount + amount, Balance(invoice) - amount);
    }

    private static CreditNote NewCredit(CustomerInvoice invoice, string no, string reason, DateOnly day,
        decimal subtotal, decimal tax, int employeeId) => new()
    {
        CreditNoteNo = no.Trim(), Reason = reason.Trim(), IssuedOn = day, OrderId = invoice.OrderId,
        InvoiceId = invoice.InvoiceId, SubtotalAmount = subtotal, TaxAmount = tax, IssuedBy = employeeId,
    };

    internal static CreditNoteView ToCredit(CreditNote row, string currency) => new(row.CreditNoteId, row.CreditNoteNo,
        row.InvoiceId, row.IssuedOn, row.Reason, row.SubtotalAmount, row.TaxAmount, currency,
        [.. row.SalesReturns.OrderBy(r => r.ReturnId).Select(r => new ReturnLineView(r.ReturnId, r.OrderLineId, r.LocationId, r.Quantity, r.MovementId))], row.ReversesCreditNoteId);
    internal static RefundReceipt ToRefund(CustomerPayment refund, string currency, decimal totalRefunded, decimal balance)
        => new(refund.PaymentId, refund.PaymentNo, refund.InvoiceId, refund.PaidOn, refund.Amount, currency, totalRefunded, balance, refund.ReversesPaymentId);
    internal static decimal Balance(CustomerInvoice i) => Total(i) - i.CreditedAmount - i.PaidAmount + i.RefundedAmount;
    private static decimal Total(CustomerInvoice i) => i.SubtotalAmount + i.TaxAmount;
    private static bool ValidReason(string reason) => !string.IsNullOrWhiteSpace(reason) && reason.Length <= 500;
    private static bool Money(decimal amount) => amount >= 0 && amount <= 99_999_999_999_999_999_999.99m && Round(amount) == amount;
    internal static (decimal Subtotal, decimal Tax) NominalReturnCredit(decimal quantity, decimal price, decimal taxRate)
    {
        var subtotal = Round(quantity * price);
        return (subtotal, Round(subtotal * taxRate / 100));
    }

    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
