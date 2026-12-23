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
    /// PUR-12: whether a line's net amount at the invoice price is close enough to its amount at the order price: apart by
    /// no more than the lower of 1.00 TRY and 0.5% of quantity times order price. The limit is in lira and there are no
    /// exchange rates, so in another currency the amounts must be the same.
    /// </summary>
    public static bool PriceWithinTolerance(decimal quantity, decimal orderPrice, decimal invoicePrice, string currencyCode)
    {
        var allowed = currencyCode == "TRY" ? Math.Min(1.00m, quantity * orderPrice * 0.005m) : 0m;
        return Math.Abs(Net(quantity, invoicePrice) - Net(quantity, orderPrice)) <= allowed;
    }

    /// <summary>
    /// Amounts are stored to the cent, and the database would round a finer one without saying so, leaving running
    /// totals that no longer add up: 400 purchasing_amount_too_precise instead.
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
