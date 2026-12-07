using Erp.Shared.Commands;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Erp.Api.OpenApi;

/// <summary>
/// Documents the Idempotency-Key header on every write, so Swagger UI shows a field for it:
/// required on posting actions ([RequiresIdempotencyKey]), optional elsewhere, and absent on requests with a
/// password ([NoIdempotencyKey]).
/// </summary>
internal sealed class IdempotencyKeyHeader : IOpenApiOperationTransformer
{
    private static readonly HashSet<string> Writes = ["POST", "PUT", "PATCH", "DELETE"];

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (context.Description.HttpMethod is not { } method || !Writes.Contains(method) || metadata.OfType<NoIdempotencyKeyAttribute>().Any())
        {
            return Task.CompletedTask;
        }
        var required = metadata.OfType<RequiresIdempotencyKeyAttribute>().Any();
        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = IdempotencyKey.HeaderName,
            In = ParameterLocation.Header,
            Required = required,
            Description = required
                ? "A new UUID for each request. Sending the same request again with the same key returns the first response and posts nothing new."
                : "Optional. A new UUID for each request; sending the same request again with the same key returns the first response.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
        });
        return Task.CompletedTask;
    }
}
