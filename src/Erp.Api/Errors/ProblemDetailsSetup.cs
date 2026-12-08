using Erp.Shared.Resources;
using Microsoft.Extensions.Localization;

namespace Erp.Api.Errors;

/// <summary>
/// Every error is an RFC 9457 ProblemDetails with a stable English "code".
/// Errors that don't have a code yet, such as 404 for an unknown route, get a generic code
/// and a title in the caller's language. Errors that already carry a code are left alone.
/// </summary>
public static class ProblemDetailsSetup
{
    public static readonly IReadOnlyDictionary<int, string> GenericCodes = new Dictionary<int, string>
    {
        [StatusCodes.Status400BadRequest] = "invalid_request",
        [StatusCodes.Status401Unauthorized] = "unauthorized",
        [StatusCodes.Status403Forbidden] = "forbidden",
        [StatusCodes.Status404NotFound] = "not_found",
        [StatusCodes.Status405MethodNotAllowed] = "method_not_allowed",
        [StatusCodes.Status409Conflict] = "conflict",
        [StatusCodes.Status415UnsupportedMediaType] = "unsupported_media_type",
        [StatusCodes.Status422UnprocessableEntity] = "unprocessable",
        [StatusCodes.Status500InternalServerError] = "internal_error",
    };

    public static IServiceCollection AddErpProblemDetails(this IServiceCollection services) =>
        services.AddProblemDetails(options => options.CustomizeProblemDetails = Customize);

    private static void Customize(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        if (problem.Extensions.ContainsKey("code"))
        {
            return;
        }

        var status = problem.Status ?? StatusCodes.Status500InternalServerError;
        problem.Extensions["code"] = GenericCodes.GetValueOrDefault(status, "error");

        var messages = context.HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedMessages>>();
        var title = messages[$"Status{status}"];
        if (!title.ResourceNotFound)
        {
            problem.Title = title.Value;
        }
    }
}
