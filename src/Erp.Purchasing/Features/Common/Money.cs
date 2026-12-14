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
