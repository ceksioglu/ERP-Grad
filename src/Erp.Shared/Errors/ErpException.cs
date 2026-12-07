namespace Erp.Shared.Errors;

/// <summary>
/// Thrown by a handler when a business rule fails. The command runner rolls back, and the API answers with
/// ProblemDetails: the error's status and code, and its message in the caller's language.
/// </summary>
/// <example><c>throw new ErpException(ManufacturingErrors.IssueExceedsRequirement, lineNo, remaining);</c></example>
public sealed class ErpException(ErpError error, params object[] arguments)
    : Exception($"{error.Code} ({error.Status})")
{
    public ErpError Error { get; } = error;

    /// <summary>Fills the {0}, {1}, ... placeholders in the message.</summary>
    public IReadOnlyList<object> Arguments { get; } = arguments;
}
