using Erp.Shared.Resources;
using Microsoft.AspNetCore.Http;

namespace Erp.Shared.Errors;

/// <summary>Errors that belong to no single module. Their texts are in SharedMessages.resx.</summary>
public static class SharedErrors
{
    private static ErpError Error(string code, int status) => new(code, status, typeof(SharedMessages));

    public static readonly ErpError Unauthorized = Error("unauthorized", StatusCodes.Status401Unauthorized);

    /// <summary>CORE-2, HR-9: the caller's employee is inactive, on leave, suspended or gone.</summary>
    public static readonly ErpError EmployeeNotActive = Error("employee_not_active", StatusCodes.Status403Forbidden);

    public static readonly ErpError IdempotencyKeyRequired = Error("idempotency_key_required", StatusCodes.Status400BadRequest);
    public static readonly ErpError IdempotencyKeyInvalid = Error("idempotency_key_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError IdempotencyKeyConflict = Error("idempotency_key_conflict", StatusCodes.Status409Conflict);
    public static readonly ErpError IdempotencyKeyNotSupported = Error("idempotency_key_not_supported", StatusCodes.Status400BadRequest);

    /// <summary>CORE-7: a posting date after today. Argument: the date.</summary>
    public static readonly ErpError PostingDateInFuture = Error("posting_date_in_future", StatusCodes.Status400BadRequest);

    /// <summary>CORE-7 (P-9): a posting date in a closed period. Arguments: the date, the closed-period date.</summary>
    public static readonly ErpError PostingPeriodClosed = Error("posting_period_closed", StatusCodes.Status409Conflict);

    /// <summary>CORE-6: a fraction of an item counted in whole units. Arguments: item code, unit code, quantity.</summary>
    public static readonly ErpError FractionalQuantity = Error("fractional_quantity", StatusCodes.Status400BadRequest);

    /// <summary>A quantity with more decimals than are stored. Arguments: item code, decimals stored, quantity.</summary>
    public static readonly ErpError QuantityTooPrecise = Error("quantity_too_precise", StatusCodes.Status400BadRequest);

    /// <summary>A posted record was changed or deleted (backend-rules.md rule 4).</summary>
    public static readonly ErpError RecordIsFinal = Error("record_is_final", StatusCodes.Status409Conflict);

    // Used when a constraint has no entry in the catalogue. Each logs a warning, so the entry gets added.
    public static readonly ErpError AlreadyExists = Error("already_exists", StatusCodes.Status409Conflict);
    public static readonly ErpError InvalidReference = Error("invalid_reference", StatusCodes.Status409Conflict);
    public static readonly ErpError ConstraintViolation = Error("constraint_violation", StatusCodes.Status409Conflict);

    /// <summary>Constraint entries that belong to no module.</summary>
    public static readonly ConstraintErrors Constraints = new(
        new Dictionary<string, ErpError>
        {
            // Raised by core.block_change(), so it comes without a schema.
            ["posted_records_are_final"] = RecordIsFinal,
        },
        Unmapped:
        [
            // Only the command runner writes api.idempotency_key; a failure there is a bug (500).
            "api.idempotency_request_hash_is_sha256",
            "api.idempotency_response_is_success",
        ]);
}
