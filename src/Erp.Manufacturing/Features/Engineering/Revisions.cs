namespace Erp.Manufacturing.Features.Engineering;

/// <summary>Revision codes of BOMs and routings: A, B, … Z, then AA, AB and so on, like spreadsheet columns.</summary>
internal static class Revisions
{
    /// <summary>The revision after the highest one an item already has, or A for its first. Codes that aren't letters are skipped.</summary>
    public static string NextAfter(IEnumerable<string> used) =>
        used.Where(revision => revision.Length > 0 && revision.All(letter => letter is >= 'A' and <= 'Z'))
            .OrderBy(revision => revision.Length)
            .ThenBy(revision => revision, StringComparer.Ordinal)
            .LastOrDefault() is { } last
            ? Next(last)
            : "A";

    /// <summary>A to B, Z to AA, AZ to BA.</summary>
    public static string Next(string revision)
    {
        var letters = revision.ToCharArray();
        for (var i = letters.Length - 1; i >= 0; i--)
        {
            if (letters[i] != 'Z')
            {
                letters[i]++;
                return new string(letters);
            }
            letters[i] = 'A';
        }
        return "A" + new string(letters);
    }
}
