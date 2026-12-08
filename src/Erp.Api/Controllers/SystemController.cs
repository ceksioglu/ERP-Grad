using System.Globalization;
using System.Reflection;
using Erp.Api.Localization;
using Erp.Shared.Resources;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Erp.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/system")]
[Tags("System")]
public sealed class SystemController(IStringLocalizer<SharedMessages> messages, IHostEnvironment environment) : ControllerBase
{
    private static readonly string Version =
        typeof(SystemController).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    /// <summary>Shows that the API is running, which modules it loaded and which language it answers in.</summary>
    [HttpGet]
    public ActionResult<SystemInfo> Get() => new SystemInfo(
        messages["Welcome"],
        Version,
        environment.EnvironmentName,
        CultureInfo.CurrentUICulture.Name,
        [.. ErpModules.All.Select(module => module.Name)],
        Languages.Supported);
}

/// <param name="Message">A greeting in the caller's language.</param>
/// <param name="Version">Build version.</param>
/// <param name="Environment">Development, Production, ...</param>
/// <param name="Language">The language this response was written in.</param>
/// <param name="Modules">Modules the API loaded.</param>
/// <param name="Languages">Languages the API can answer in.</param>
public sealed record SystemInfo(
    string Message,
    string Version,
    string Environment,
    string Language,
    IReadOnlyList<string> Modules,
    IReadOnlyList<string> Languages);
