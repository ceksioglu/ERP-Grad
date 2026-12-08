namespace Erp.Shared.Errors;

/// <summary>
/// One kind of error the API can return: a stable English <see cref="Code"/>, an HTTP status, and the
/// message file holding its text. The message key is the code itself, in English (X.resx) and Turkish (X.tr.resx).
/// Declare errors as static fields of a module's errors class, for example ManufacturingErrors.IssueExceedsRequirement.
/// </summary>
/// <param name="Code">Stable, English, snake_case: issue_exceeds_requirement. Clients may rely on it; never rename one.</param>
/// <param name="Status">400 for invalid input, 404 for not found, 409 for business rules and state conflicts.</param>
/// <param name="Messages">The marker class of the message file, for example typeof(Erp.Manufacturing.Resources.Messages).</param>
public sealed record ErpError(string Code, int Status, Type Messages);
