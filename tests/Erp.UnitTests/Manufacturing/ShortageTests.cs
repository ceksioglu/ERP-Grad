using Erp.Manufacturing.Data;
using Erp.Manufacturing.Features.Plans;

namespace Erp.UnitTests.Manufacturing;

/// <summary>A plan's shortage of a component, when its needs and its own production fall on different days.</summary>
public sealed class ShortageTests
{
    private static DateOnly February(int day) => new(2027, 2, day);

    private static decimal Shortage((decimal, int)[] needs, decimal stock, params (decimal Quantity, int Finish)[] made) =>
        PlanExplosion.Shortage(
            [.. needs.Select(need => (need.Item1, February(need.Item2)))], stock,
            made.Select(line => new ProductionPlanLine { PlannedQuantity = line.Quantity, PlannedFinishDate = February(line.Finish) }));

    [Fact]
    public void Production_counts_from_the_day_after_it_finishes()
    {
        Assert.Equal(-1m, Shortage([(10, 5)], 3, (8, 4)));
        Assert.Equal(7m, Shortage([(10, 5)], 3, (8, 5)));
        Assert.Equal(7m, Shortage([(10, 5)], 3, (8, 20)));
    }

    [Fact]
    public void The_day_the_most_is_missing_decides()
    {
        // 10 needed on the 5th and 10 on the 15th, 2 in stock.
        Assert.Equal(18m, Shortage([(10, 5), (10, 15)], 2));
        Assert.Equal(8m, Shortage([(10, 5), (10, 15)], 2, (50, 10))); // plenty later, but 8 short on the 5th
        Assert.Equal(13m, Shortage([(10, 15), (10, 5)], 2, (5, 10))); // 8 short on the 5th, 13 on the 15th
    }

    [Fact]
    public void Needs_on_one_day_add_up() => Assert.Equal(4m, Shortage([(3, 5), (3, 5)], 2));
}
