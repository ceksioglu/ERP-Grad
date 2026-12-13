using Erp.Manufacturing.Data;
using Erp.Manufacturing.Features.Plans;

namespace Erp.UnitTests.Manufacturing;

/// <summary>A plan's shortage of a component, when its needs and its own production fall on different days.</summary>
public sealed class ShortageTests
{
    private static DateOnly February(int day) => new(2027, 2, day);

    private static Shortage? ShortageOf((decimal, int)[] needs, decimal stock, params (decimal Quantity, int Finish)[] made) =>
        PlanExplosion.ShortageOf(
            [.. needs.Select(need => (need.Item1, February(need.Item2)))], stock,
            made.Select(line => new ProductionPlanLine { PlannedQuantity = line.Quantity, PlannedFinishDate = February(line.Finish) }));

    [Fact]
    public void Production_counts_from_the_day_after_it_finishes()
    {
        Assert.Null(ShortageOf([(10, 5)], 3, (8, 4)));
        Assert.Equal(new Shortage(7, February(5)), ShortageOf([(10, 5)], 3, (8, 5)));
        Assert.Equal(new Shortage(7, February(5)), ShortageOf([(10, 5)], 3, (8, 20)));
    }

    [Fact]
    public void The_day_the_most_is_missing_gives_the_quantity_and_the_first_short_day_the_date()
    {
        // 10 needed on the 5th and 10 on the 15th.
        Assert.Equal(new Shortage(18, February(5)), ShortageOf([(10, 5), (10, 15)], 2));
        Assert.Equal(new Shortage(8, February(5)), ShortageOf([(10, 5), (10, 15)], 2, (50, 10))); // plenty later, but 8 short on the 5th
        Assert.Equal(new Shortage(13, February(5)), ShortageOf([(10, 15), (10, 5)], 2, (5, 10))); // 8 short on the 5th, 13 on the 15th
    }

    [Fact]
    public void Days_the_stock_covers_are_not_short() => Assert.Equal(new Shortage(8, February(15)), ShortageOf([(10, 5), (10, 15)], 12));

    [Fact]
    public void Exactly_enough_is_enough() => Assert.Null(ShortageOf([(10, 5), (10, 15)], 12, (8, 14)));

    /// <summary>The point of the calculation: that much, ready the day before, is enough for every day, and any less isn't.</summary>
    [Fact]
    public void Supplying_the_shortage_by_its_first_day_leaves_none()
    {
        var random = new Random(20261213); // the same 500 plans every run
        for (var plan = 0; plan < 500; plan++)
        {
            (decimal, int)[] needs = [.. Enumerable.Range(0, random.Next(1, 6)).Select(_ => ((decimal)random.Next(1, 40), random.Next(2, 28)))];
            (decimal, int)[] made = [.. Enumerable.Range(0, random.Next(0, 4)).Select(_ => ((decimal)random.Next(1, 40), random.Next(1, 28)))];
            var stock = random.Next(0, 60);
            if (ShortageOf(needs, stock, made) is not { } shortage)
            {
                continue;
            }

            Assert.Null(ShortageOf(needs, stock, [.. made, (shortage.Quantity, shortage.From.Day - 1)]));
            Assert.NotNull(ShortageOf(needs, stock, [.. made, (shortage.Quantity - 0.001m, shortage.From.Day - 1)]));
            Assert.NotNull(ShortageOf(needs, stock, [.. made, (shortage.Quantity, shortage.From.Day)])); // a day later is too late
        }
    }

    [Fact]
    public void Needs_on_one_day_add_up() => Assert.Equal(new Shortage(4, February(5)), ShortageOf([(3, 5), (3, 5)], 2));
}
