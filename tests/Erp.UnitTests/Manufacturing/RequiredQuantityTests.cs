using Erp.Manufacturing.Data;
using Erp.Manufacturing.Features.Engineering;

namespace Erp.UnitTests.Manufacturing;

/// <summary>How a component's need is rounded for a plan line and shared between its production orders (MFG-15).</summary>
public sealed class RequiredQuantityTests
{
    private static readonly Dictionary<string, bool> Fractions = new() { ["PIECE"] = false, ["M3"] = true };
    private static readonly Item Panel = new() { UnitCode = "PIECE" };
    private static readonly Item Wood = new() { UnitCode = "M3" };

    [Fact]
    public void A_need_that_comes_out_whole_stays_whole() =>
        Assert.Equal(2m, Quantities.RequiredFor(2, new BomLine { QuantityPer = 3 }, 3, Panel, Fractions));

    [Fact]
    public void Splitting_a_line_never_needs_more_than_the_whole_line_unless_an_order_would_get_nothing()
    {
        foreach (var item in new[] { Panel, Wood })
        {
            foreach (var per in new[] { 0.0037m, 0.3m, 1m, 1.5m, 4m })
            {
                foreach (var scrap in new[] { 0m, 3m, 5m, 12.5m })
                {
                    var part = new BomLine { QuantityPer = per, ScrapPercent = scrap };
                    foreach (var size in new[] { 1, 3, 7 })
                    {
                        var (made, required, least) = (0m, 0m, item == Wood ? 0.001m : 1m);
                        var forced = false;
                        while (made < 42)
                        {
                            var alone = Quantities.RequiredFor(size, part, 1, item, Fractions);
                            var next = Quantities.RequiredForNext(size, made, required, part, 1, item, Fractions);
                            Assert.InRange(next, least, alone);
                            Assert.True(next > alone - (2 * least), "more than a unit under its own need");
                            forced |= required + next > Quantities.RequiredFor(made + size, part, 1, item, Fractions);
                            (made, required) = (made + size, required + next);
                        }
                        var whole = Quantities.RequiredFor(made, part, 1, item, Fractions);
                        Assert.True(required >= whole, $"{required} doesn't cover {whole}");
                        Assert.True(required == whole || forced && size * per * (1 + scrap / 100) < least, $"{required} instead of {whole}");
                    }
                }
            }
        }
    }
}
