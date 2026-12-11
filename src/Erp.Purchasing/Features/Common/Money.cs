namespace Erp.Purchasing.Features.Common;

/// <summary>How invoice amounts are rounded, the same way database/tests/consistency-checks.sql adds them up.</summary>
internal static class Money
{
    /// <summary>Net amount of a line: quantity times price, to the cent.</summary>
    public static decimal Net(decimal quantity, decimal unitPrice) => Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);

    /// <summary>Tax on a line's net amount, to the cent.</summary>
    public static decimal Tax(decimal net, decimal taxRate) => Math.Round(net * taxRate / 100, 2, MidpointRounding.AwayFromZero);
}
