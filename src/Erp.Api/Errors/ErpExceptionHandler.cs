using Erp.Shared.Errors;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.Localization;
using Npgsql;

namespace Erp.Api.Errors;

/// <summary>
/// Answers business errors (<see cref="ErpException"/>) and database constraint violations with ProblemDetails:
/// the error's status and code, and its message in the caller's language. Anything else stays a 500.
/// </summary>
internal sealed class ErpExceptionHandler(
    IProblemDetailsService problems,
    ErrorCatalogue catalogue,
    IStringLocalizerFactory localizers,
    IHostEnvironment environment,
    ILogger<ErpExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (Describe(exception) is not var (error, arguments, constraint))
        {
            return false;
        }

        var message = localizers.Create(error.Messages)[error.Code, [.. arguments]].Value;
        context.Response.StatusCode = error.Status;
        var problem = new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = { Status = error.Status, Title = message, Extensions = { ["code"] = error.Code } },
        };
        if (constraint is not null && environment.IsDevelopment())
        {
            problem.ProblemDetails.Extensions["constraint"] = constraint;
        }
        if (!await problems.TryWriteAsync(problem))
        {
            await context.Response.WriteAsync(message, cancellationToken);
        }
        return true;
    }

    private (ErpError Error, IReadOnlyList<object> Arguments, string? Constraint)? Describe(Exception exception)
    {
        if (exception is ErpException erp)
        {
            return (erp.Error, erp.Arguments, null);
        }

        // EF Core wraps database errors in DbUpdateException; look for the PostgreSQL error inside.
        var database = Find<PostgresException>(exception);
        if (database is null || !database.SqlState.StartsWith("23", StringComparison.Ordinal)) // class 23: integrity constraint violation
        {
            return null;
        }
        var constraint = database.SchemaName is null ? database.ConstraintName : $"{database.SchemaName}.{database.ConstraintName}";
        if (catalogue.Find(database) is { } known)
        {
            return (known, [], constraint);
        }

        logger.LogWarning("Constraint {Constraint} ({SqlState}) has no entry in the error catalogue; add one in its module's errors file.",
            constraint, database.SqlState);
        var fallback = database.SqlState switch
        {
            PostgresErrorCodes.UniqueViolation => SharedErrors.AlreadyExists,
            PostgresErrorCodes.ForeignKeyViolation => SharedErrors.InvalidReference,
            _ => SharedErrors.ConstraintViolation,
        };
        return (fallback, [], constraint);
    }

    private static T? Find<T>(Exception? exception) where T : Exception
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is T found)
            {
                return found;
            }
        }
        return null;
    }
}
