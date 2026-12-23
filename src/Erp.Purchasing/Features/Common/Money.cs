using System.Globalization;
using Erp.Purchasing.Errors;
using Erp.Shared.Errors;

namespace Erp.Purchasing.Features.Common;

/// <summary>How invoice amounts are rounded, the same way database/tests/consistency-checks.sql adds them up.</summary>
internal static class Money
{
    /// <summary>Net amount of a line: quantity times price, to the cent.</summary>
    public static decimal Net(decimal quantity, decimal unitPrice) => Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// PUR-12: how far a line's net amount at the invoice price can be from its amount at the order price: the lower of
    /// 1.00 TRY and 0.5% of quantity times order price. The limit is in lira and there are no exchange rates, so in
    /// another currency the amounts must be the same.
    /// </summary>
    public static decimal PriceTolerance(decimal quantity, decimal orderPrice, string currencyCode) =>
        currencyCode == "TRY" ? Math.Min(1.00m, quantity * orderPrice * 0.005m) : 0m;

    /// <summary>
    /// Amounts, prices and VAT rates are stored with two decimals, and the database would round a finer one without
    /// saying so: running totals would no longer add up, and 10,000 pieces at 0.125 would be ordered at 0.13. 400
    /// purchasing_amount_too_precise instead.
    /// </summary>
    public static void EnsureCents(params decimal[] amounts)
    {
        foreach (var amount in amounts)
        {
            if (amount != decimal.Round(amount, 2))
            {
                throw new ErpException(PurchasingErrors.AmountTooPrecise, amount.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    /// <summary>Tax on a line's net amount, to the cent.</summary>
    public static decimal Tax(decimal net, decimal taxRate) => Math.Round(net * taxRate / 100, 2, MidpointRounding.AwayFromZero);
}
