using System.Text.Json.Nodes;
using Erp.Api.Localization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Erp.Api.OpenApi;

/// <summary>Adds the Accept-Language header to every operation, so Swagger UI can switch languages.</summary>
internal sealed class AcceptLanguageHeader : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = "Accept-Language",
            In = ParameterLocation.Header,
            Required = false,
            Description = "Language of messages and labels. Codes are always English.",
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = Languages.Supported.Select(name => (JsonNode)JsonValue.Create(name)).ToList(),
                Default = JsonValue.Create(Languages.Default),
            },
        });
        return Task.CompletedTask;
    }
}
