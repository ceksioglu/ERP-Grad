namespace Erp.Shared.Queries;

/// <summary>Text search on list endpoints.</summary>
public static class Search
{
    /// <summary>The escape character of <see cref="Contains"/> patterns; pass it to EF.Functions.ILike.</summary>
    public const string Escape = "\\";

    /// <summary>
    /// An ILIKE pattern that finds <paramref name="text"/> anywhere, taken literally: % and _ in it aren't wildcards.
    /// Use it as <c>EF.Functions.ILike(column, pattern, Search.Escape)</c>; null if there's nothing to search for.
    /// </summary>
    public static string? Contains(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? null
            : "%" + text.Trim().Replace(Escape, Escape + Escape, StringComparison.Ordinal)
                  .Replace("%", Escape + "%", StringComparison.Ordinal)
                  .Replace("_", Escape + "_", StringComparison.Ordinal) + "%";
}
