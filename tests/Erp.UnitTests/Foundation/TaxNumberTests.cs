using Erp.Core.Features.MasterData;

namespace Erp.UnitTests.Foundation;

/// <summary>Turkish tax numbers: VKN for companies (10 digits), TC kimlik no for people (11 digits).</summary>
public sealed class TaxNumberTests
{
    [Theory]
    [InlineData("1234567890", true)]
    [InlineData("0123456789", true)]
    [InlineData("2345678909", true)]
    [InlineData("2345678901", false)] // last digit off
    [InlineData("123456789", false)]  // too short
    [InlineData("12345678901", false)] // too long
    [InlineData("12345678a0", false)]
    public void Vkn(string number, bool valid) => Assert.Equal(valid, TaxNumbers.IsValidVkn(number));

    [Theory]
    [InlineData("12345678950", true)]
    [InlineData("10000000146", true)]
    [InlineData("12345678901", false)] // check digits off
    [InlineData("02345678950", false)] // starts with 0
    [InlineData("1234567895", false)]  // too short
    [InlineData("1234567895x", false)]
    public void Tckn(string number, bool valid) => Assert.Equal(valid, TaxNumbers.IsValidTckn(number));
}
