using System.Globalization;
using Erp.Manufacturing.Errors;
using Erp.Shared.Errors;

namespace Erp.Manufacturing.Features.Engineering;

/// <summary>The first day a BOM or a plan can start on.</summary>
internal static class EarliestDay
{
    private static readonly DateOnly Earliest = new(2000, 1, 1);

    /// <summary>
    /// 400 date_too_early before 2000. Such a date is a mistake, usually an empty one sent as 0001-01-01, and P2M counts
    /// days back from these dates (the day an earlier revision ends, a lead time of up to ten years).
    /// </summary>
    public static void EnsureNotBefore(DateOnly day)
    {
        if (day < Earliest)
        {
            throw new ErpException(ManufacturingErrors.DateTooEarly, Text(day), Text(Earliest));
        }
    }

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
