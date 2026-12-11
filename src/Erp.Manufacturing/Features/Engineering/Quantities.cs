using System.Globalization;
using Erp.Manufacturing.Data;

namespace Erp.Manufacturing.Features.Engineering;

/// <summary>Rounding quantities and writing days the same way across planning and production.</summary>
internal static class Quantities
{
    /// <summary>
    /// A quantity rounded up: to whole units where the item's unit has no fractions (CORE-6), else to 3 decimals. Plan
    /// shortages and production orders' required quantities both round this way.
    /// </summary>
    public static decimal RoundUp(decimal quantity, Item item, IReadOnlyDictionary<string, bool> fractions) =>
        fractions.GetValueOrDefault(item.UnitCode) ? Math.Ceiling(quantity * 1000) / 1000 : Math.Ceiling(quantity);

    /// <summary>A day as it appears in error messages: 2027-02-01.</summary>
    public static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
