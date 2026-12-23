using System.Globalization;
using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Purchasing.Features.Common;
using Erp.Purchasing.Features.Invoices;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Payments;

internal sealed class PaymentHandlers(PurchasingDbContext db, ICurrentUser user, TimeProvider time, IPostingRules rules, PaymentQueries queries,
    InvoiceQueries invoiceQueries)
    : ICommandHandler<RecordPayment, PaymentDetails>,
      ICommandHandler<ReversePayment, PaymentDetails>
{
    public async Task<PaymentDetails> HandleAsync(RecordPayment command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        var type = request.PaymentType ?? "PAYMENT";
        var paidOn = request.PaidOn!.Value;
        var allocations = request.Allocations!;
        rules.EnsureNotInFuture(paidOn); // CORE-7
        Money.EnsureCents([request.Amount, .. allocations.Select(a => a.Amount)]);
        var allocated = allocations.Sum(a => a.Amount);
        if (allocated > request.Amount)
        {
            throw new ErpException(PurchasingErrors.AllocationExceedsPayment); // PUR-15
        }
        if (type == "REFUND" && allocated != request.Amount)
        {
            // PUR-19: a refund gives back an overpayment, so every lira of it belongs to an invoice that was overpaid.
            throw new ErpException(PurchasingErrors.RefundNotAllocated,
                request.Amount.ToString(CultureInfo.InvariantCulture), allocated.ToString(CultureInfo.InvariantCulture));
        }
        if (allocated != request.Amount)
        {
            // PUR-15: allocations are only made here and a payment never changes afterwards, so money left unassigned
            // could never lower any invoice. A payment goes to invoices in full.
            throw new ErpException(PurchasingErrors.PaymentNotAllocated,
                request.Amount.ToString(CultureInfo.InvariantCulture), allocated.ToString(CultureInfo.InvariantCulture));
        }
        if (allocations.GroupBy(a => a.InvoiceId).FirstOrDefault(g => g.Count() > 1) is { } repeated)
        {
            throw new ErpException(PurchasingErrors.PaymentInvoiceRepeated, repeated.Key!.Value);
        }
        if (!await db.Suppliers.AnyAsync(s => s.SupplierId == request.SupplierId, cancellationToken))
        {
            throw new ErpException(PurchasingErrors.SupplierNotFound, request.SupplierId!.Value);
        }

        // Lock the invoices in id order, so two payments for the same invoices take turns instead of overpaying (PUR-15).
        var invoices = new Dictionary<int, SupplierInvoice>();
        foreach (var invoiceId in allocations.Select(a => a.InvoiceId!.Value).Order())
        {
            invoices[invoiceId] = await db.SupplierInvoices
                .FromSql($"SELECT * FROM purchasing.supplier_invoice WHERE invoice_id = {invoiceId} FOR NO KEY UPDATE")
                .AsNoTracking()
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new ErpException(PurchasingErrors.InvoiceNotFound, invoiceId);
        }
        // Their orders FOR SHARE, so a credit note reversal can't change what the orders are billed for until this commits.
        foreach (var orderId in invoices.Values.Select(i => i.OrderId).Distinct().Order())
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM purchasing.purchase_order WHERE order_id = {orderId} FOR SHARE", cancellationToken);
        }
        foreach (var allocation in allocations)
        {
            var invoice = invoices[allocation.InvoiceId!.Value];
            if (invoice.SupplierId != request.SupplierId || invoice.CurrencyCode != request.CurrencyCode)
            {
                throw new ErpException(PurchasingErrors.PaymentSupplierMismatch); // PUR-14
            }
            if (paidOn < invoice.IssuedOn)
            {
                throw new ErpException(PurchasingErrors.PaymentBeforeInvoice, Day(paidOn), invoice.InvoiceNo); // PUR-14
            }
            var total = invoice.SubtotalAmount + invoice.TaxAmount;
            if (type == "PAYMENT")
            {
                if (invoice.Status == "DISPUTED")
                {
                    throw new ErpException(PurchasingErrors.InvoiceDisputed, invoice.InvoiceNo); // PUR-13
                }
                if (invoice.Status != "APPROVED")
                {
                    throw new ErpException(PurchasingErrors.InvoiceNotApproved); // PUR-13
                }
                // PUR-12: returned goods not yet credited, or a reversed credit note, can leave the order billed for more
                // than was kept. Only approved invoices count here: one nobody approved yet doesn't hold up this one.
                // A free line (0 on the order and the invoice) is owed nothing, so a returned free item holds nothing up.
                var match = await invoiceQueries.MatchAsync(invoice.InvoiceId, cancellationToken, approvedOnly: true);
                var overbilled = match.Lines
                    .Where(l => l.OrderLineBilledQuantity > l.OrderLineKeptQuantity && !(l.OrderPrice == 0 && l.InvoicePrice == 0))
                    .Select(l => string.Create(CultureInfo.InvariantCulture, $"{l.ItemCode} billed {l.OrderLineBilledQuantity} vs kept {l.OrderLineKeptQuantity}"))
                    .Distinct()
                    .ToList();
                if (overbilled.Count > 0)
                {
                    throw new ErpException(PurchasingErrors.InvoiceOrderLineOverbilled, invoice.InvoiceNo, string.Join("; ", overbilled));
                }
                // PUR-12: an invoice approved because a credit note corrected its price isn't paid once that note is reversed.
                var overpriced = match.Lines.Where(l => !l.PriceMatched)
                    .Select(l => string.Create(CultureInfo.InvariantCulture, $"line {l.LineNo} ({l.ItemCode}) {InvoiceHandlers.DescribePrice(match, l)}"))
                    .ToList();
                if (overpriced.Count > 0)
                {
                    throw new ErpException(PurchasingErrors.ThreeWayMatchFailed, invoice.InvoiceNo, string.Join("; ", overpriced));
                }
                var due = InvoiceQueries.BalanceDue(total, invoice.CreditedAmount, invoice.PaidAmount, invoice.RefundedAmount);
                if (allocation.Amount > due)
                {
                    throw new ErpException(PurchasingErrors.PaymentExceedsBalance); // PUR-15, PUR-19
                }
                await db.SupplierInvoices.Where(i => i.InvoiceId == invoice.InvoiceId)
                    .ExecuteUpdateAsync(set => set.SetProperty(i => i.PaidAmount, i => i.PaidAmount + allocation.Amount), cancellationToken);
            }
            else
            {
                var overpaid = invoice.PaidAmount + invoice.CreditedAmount - total - invoice.RefundedAmount;
                if (allocation.Amount > overpaid)
                {
                    throw new ErpException(PurchasingErrors.RefundExceedsOverpaid); // PUR-19
                }
                await db.SupplierInvoices.Where(i => i.InvoiceId == invoice.InvoiceId)
                    .ExecuteUpdateAsync(set => set.SetProperty(i => i.RefundedAmount, i => i.RefundedAmount + allocation.Amount), cancellationToken);
            }
        }

        var payment = new SupplierPayment
        {
            PaymentNo = await db.NextNumberAsync(NumberSeries.Payment, paidOn, cancellationToken),
            SupplierId = request.SupplierId!.Value,
            PaymentType = type,
            PaidOn = paidOn,
            PaymentMethod = request.PaymentMethod!,
            BankReference = request.BankReference,
            CurrencyCode = request.CurrencyCode!,
            Amount = request.Amount,
            AllocatedAmount = allocated,
            RecordedBy = user.EmployeeId,
        };
        db.SupplierPayments.Add(payment);
        await db.SaveChangesAsync(cancellationToken);
        foreach (var allocation in allocations)
        {
            db.SupplierPaymentAllocations.Add(new SupplierPaymentAllocation
            {
                PaymentId = payment.PaymentId,
                InvoiceId = allocation.InvoiceId!.Value,
                SupplierId = payment.SupplierId,
                CurrencyCode = payment.CurrencyCode,
                Amount = allocation.Amount,
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(payment.PaymentId, cancellationToken);
    }

    public async Task<PaymentDetails> HandleAsync(ReversePayment command, CancellationToken cancellationToken)
    {
        var original = await db.SupplierPayments
            .FromSql($"SELECT * FROM purchasing.supplier_payment WHERE payment_id = {command.PaymentId} FOR NO KEY UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.PaymentNotFound, command.PaymentId);
        if (original.ReversesPaymentId is not null)
        {
            throw new ErpException(PurchasingErrors.PaymentReversalFinal, original.PaymentNo);
        }
        if (await db.SupplierPayments.AnyAsync(p => p.ReversesPaymentId == original.PaymentId, cancellationToken))
        {
            throw new ErpException(PurchasingErrors.PaymentAlreadyReversed); // the unique key catches a race
        }
        // PUR-16: take each allocation off its invoice, in SQL, invoices in id order.
        var allocations = await db.SupplierPaymentAllocations.AsNoTracking()
            .Where(a => a.PaymentId == original.PaymentId)
            .OrderBy(a => a.InvoiceId)
            .ToListAsync(cancellationToken);
        foreach (var allocation in allocations)
        {
            var invoice = db.SupplierInvoices.Where(i => i.InvoiceId == allocation.InvoiceId);
            if (original.PaymentType == "PAYMENT")
            {
                // A refund only gives back an overpayment: taking the payment back first would leave it unexplained.
                var current = await db.SupplierInvoices
                    .FromSql($"SELECT * FROM purchasing.supplier_invoice WHERE invoice_id = {allocation.InvoiceId} FOR NO KEY UPDATE")
                    .AsNoTracking()
                    .SingleAsync(cancellationToken);
                if (current.RefundedAmount > Math.Max(current.PaidAmount - allocation.Amount + current.CreditedAmount - current.SubtotalAmount - current.TaxAmount, 0))
                {
                    throw new ErpException(PurchasingErrors.ReversalLeavesRefund, current.InvoiceNo);
                }
                await invoice.ExecuteUpdateAsync(set => set.SetProperty(i => i.PaidAmount, i => i.PaidAmount - allocation.Amount), cancellationToken);
            }
            else
            {
                await invoice.ExecuteUpdateAsync(set => set.SetProperty(i => i.RefundedAmount, i => i.RefundedAmount - allocation.Amount), cancellationToken);
            }
        }
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var reversal = new SupplierPayment
        {
            PaymentNo = await db.NextNumberAsync(NumberSeries.Payment, today, cancellationToken),
            SupplierId = original.SupplierId,
            PaymentType = original.PaymentType,
            PaidOn = today,
            PaymentMethod = original.PaymentMethod,
            BankReference = original.BankReference,
            CurrencyCode = original.CurrencyCode,
            Amount = original.Amount,
            AllocatedAmount = 0,
            RecordedBy = user.EmployeeId,
            ReversesPaymentId = original.PaymentId,
        };
        db.SupplierPayments.Add(reversal);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(reversal.PaymentId, cancellationToken);
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
