using System.ComponentModel.DataAnnotations;

namespace Erp.Shared.Validation;

/// <summary>
/// Like [EmailAddress], but an empty or blank value counts as none, the way a form sends an empty field.
/// Turn blanks into null before saving (Input.OrNull).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class OptionalEmailAttribute : ValidationAttribute
{
    private static readonly EmailAddressAttribute Email = new();

    public override bool IsValid(object? value) =>
        value is null || (value is string text && (string.IsNullOrWhiteSpace(text) || Email.IsValid(text.Trim())));
}

/// <summary>Cleaning optional text from requests.</summary>
public static class Input
{
    /// <summary>The text without surrounding spaces, or null if it's empty or blank.</summary>
    public static string? OrNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
