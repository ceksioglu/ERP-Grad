using System.Globalization;
using Erp.Manufacturing.Data;

namespace Erp.Manufacturing.Features.Engineering;

/// <summary>Rounding quantities and writing days the same way across planning and production.</summary>
internal static class Quantities
{
    /// <summary>
    /// What making a quantity takes of one BOM line's component, scrap included, rounded up (backend-rules.md,
    /// "Calculations"). Plans and production orders both use it, so a plan buys what one order for its whole line needs.
    /// </summary>
    public static decimal RequiredFor(decimal quantity, BomLine part, decimal baseQuantity, Item component, IReadOnlyDictionary<string, bool> fractions) =>
        RoundUp(ExactlyFor(quantity, part, baseQuantity), component, fractions);

    /// <summary>
    /// What an order takes of a component when other orders of its plan line already took some: what's left of the need of
    /// all of them together, so the line's orders don't each round up and end up needing more than the plan bought. Never
    /// more than the order would take alone, and never less than that need rounded down, or than one unit: it still has
    /// to be made.
    /// </summary>
    /// <param name="quantity">What the order makes.</param>
    /// <param name="othersMake">What the line's other orders with the same BOM make.</param>
    /// <param name="othersRequire">What they require of the component.</param>
    /// <param name="part">The component's BOM line.</param>
    /// <param name="baseQuantity">The BOM's base quantity.</param>
    /// <param name="component">The component.</param>
    /// <param name="fractions">Which units have fractions.</param>
    public static decimal RequiredForNext(
        decimal quantity, decimal othersMake, decimal othersRequire, BomLine part, decimal baseQuantity, Item component, IReadOnlyDictionary<string, bool> fractions)
    {
        var alone = RequiredFor(quantity, part, baseQuantity, component, fractions);
        var step = fractions.GetValueOrDefault(component.UnitCode) ? 0.001m : 1m;
        var least = Math.Max(step, Math.Floor(ExactlyFor(quantity, part, baseQuantity) / step) * step);
        return Math.Clamp(RequiredFor(othersMake + quantity, part, baseQuantity, component, fractions) - othersRequire, least, alone);
    }

    // Divides last: 2 / 3 x 3 comes out a hair over 2 and would round up to 3.
    private static decimal ExactlyFor(decimal quantity, BomLine part, decimal baseQuantity) =>
        quantity * part.QuantityPer * (1 + part.ScrapPercent / 100) / baseQuantity;

    /// <summary>
    /// A quantity rounded up: to whole units where the item's unit has no fractions (CORE-6), else to 3 decimals. Plan
    /// shortages and production orders' required quantities both round this way.
    /// </summary>
    public static decimal RoundUp(decimal quantity, Item item, IReadOnlyDictionary<string, bool> fractions) =>
        fractions.GetValueOrDefault(item.UnitCode) ? Math.Ceiling(quantity * 1000) / 1000 : Math.Ceiling(quantity);

    /// <summary>A day as it appears in error messages: 2027-02-01.</summary>
    public static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
