using Erp.Manufacturing.Features.Engineering;

namespace Erp.UnitTests.Manufacturing;

/// <summary>Revision codes of BOMs and routings count like spreadsheet columns.</summary>
public sealed class RevisionTests
{
    [Theory]
    [InlineData("A", "B")]
    [InlineData("Y", "Z")]
    [InlineData("Z", "AA")]
    [InlineData("AZ", "BA")]
    [InlineData("ZZ", "AAA")]
    public void Next(string revision, string next) => Assert.Equal(next, Revisions.Next(revision));

    [Fact]
    public void The_first_revision_is_A() => Assert.Equal("A", Revisions.NextAfter([]));

    [Fact]
    public void Longer_codes_come_later_and_codes_that_are_not_letters_are_skipped() =>
        Assert.Equal("AB", Revisions.NextAfter(["B", "Z", "AA", "2", "a", ""]));
}
