using Erp.Shared.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Erp.Shared.Commands;

public static class IdempotencyKey
{
    public const string HeaderName = "Idempotency-Key";

    /// <summary>Set to "true" on a response that was saved earlier and sent again.</summary>
    public const string ReplayedHeaderName = "Idempotent-Replayed";

    /// <summary>The request's key: null if it has none, ErpException (400) if it isn't a UUID.</summary>
    public static Guid? Read(HttpRequest request)
    {
        var values = request.Headers[HeaderName];
        if (values.Count == 0)
        {
            return null;
        }
        return values.Count == 1 && Guid.TryParse(values[0], out var key) && key != Guid.Empty
            ? key
            : throw new ErpException(SharedErrors.IdempotencyKeyInvalid);
    }
}

/// <summary>
/// Marks a posting action: one that changes stock, money, a running total or a document's status.
/// Requests without an Idempotency-Key header get 400 idempotency_key_required. Other writes may send a key too.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequiresIdempotencyKeyAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (IdempotencyKey.Read(context.HttpContext.Request) is null)
        {
            throw new ErpException(SharedErrors.IdempotencyKeyRequired);
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}

/// <summary>
/// Marks an action whose request contains a password. The command runner keeps a hash of every request it
/// saves a key for, and a password must never be stored that way, so a request with an Idempotency-Key header
/// gets 400 idempotency_key_not_supported. Swagger shows no key field for it.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NoIdempotencyKeyAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (context.HttpContext.Request.Headers.ContainsKey(IdempotencyKey.HeaderName))
        {
            throw new ErpException(SharedErrors.IdempotencyKeyNotSupported);
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
