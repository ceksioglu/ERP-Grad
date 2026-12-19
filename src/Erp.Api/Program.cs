using System.Text.Json.Serialization;
using Erp.Api;
using Erp.Api.Errors;
using Erp.Api.Health;
using Erp.Api.Localization;
using Erp.Api.OpenApi;
using Erp.Core.Accounts;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Fakes;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

// One connection pool for the whole API. Every database context and command uses it.
var connectionString = builder.Configuration.GetConnectionString("Erp")
    ?? throw new InvalidOperationException("Set ConnectionStrings:Erp (appsettings.Development.json has the docker compose database).");
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddErpData();
builder.Services.AddErpCommands();
builder.Services.AddConstraintErrors(SharedErrors.Constraints);
builder.Services.AddSingleton(TimeProvider.System); // "today" comes from here, never from DateTime.Now

// Controllers live in the modules. Each module also registers its own services.
var controllers = builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .AddErpValidationMessages();
foreach (var module in ErpModules.All)
{
    module.AddServices(builder.Services, builder.Configuration);
    controllers.AddApplicationPart(module.GetType().Assembly);
}
// Stand-ins for contracts no module has registered yet (Erp.Shared/Contracts/Fakes). After the modules, so a real one wins.
builder.Services.AddContractFakes();

builder.Services.AddLocalization();
builder.Services.AddErpProblemDetails();
builder.Services.AddExceptionHandler<ErpExceptionHandler>();
// Sign-in (JWT access tokens) is registered by the Core module, which owns the accounts.
// Every endpoint needs a signed-in user unless it says [AllowAnonymous]; writes name a policy.
builder.Services.AddAuthorization(ErpPolicies.Configure);
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddDevelopmentUsers(builder.Configuration); // admin, sales, production, purchasing, hr
}
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "ERP-Grad API";
        document.Info.Description = "Backend for the ERP-Grad furniture company: O2C, P2P, P2M and H2R on one shared database.";
        return Task.CompletedTask;
    });
    options.AddDocumentTransformer<BearerSecurity>();
    options.AddOperationTransformer<BearerSecurity>();
    options.AddOperationTransformer<AcceptLanguageHeader>();
    options.AddOperationTransformer<IdempotencyKeyHeader>();
});

var app = builder.Build();
app.Services.GetRequiredService<ErrorCatalogue>(); // fails at startup if two modules map the same constraint

// Language first, so error responses written further down are translated too.
app.UseRequestLocalization(Languages.Options());
app.UseExceptionHandler();
app.UseStatusCodePages();

// The React app (web/), once `npm run build` there has put it in wwwroot. Its files are public, so they're served
// before the sign-in check; the app signs in through the API.
var webFiles = app.Environment.WebRootFileProvider;
var webApp = webFiles.GetFileInfo("index.html").Exists;
app.UseRouting();
if (webApp)
{
    app.UseStaticFiles();
}

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "ERP-Grad API v1");
        options.DocumentTitle = "ERP-Grad API";
        options.EnablePersistAuthorization(); // the pasted token survives a page reload
    });
    if (!webApp)
    {
        app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription().AllowAnonymous();
    }
}

if (webApp)
{
    // Serve the shell only after routing has ruled out an endpoint. An API error, including the
    // routing-generated 405 for a known path, must never be replaced by the shell.
    app.Use(async (context, next) =>
    {
        var request = context.Request;
        if (context.GetEndpoint() is null &&
            (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) &&
            !request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) &&
            !Path.HasExtension(request.Path.Value?.TrimEnd('/')))
        {
            // Vite replaces the index on rebuild; a startup file snapshot would send an old Last-Modified.
            var webIndex = webFiles.GetFileInfo("index.html");
            if (webIndex.Exists)
            {
                await Results.Stream(webIndex.CreateReadStream(), "text/html; charset=utf-8",
                    lastModified: webIndex.LastModified).ExecuteAsync(context);
                return;
            }
        }

        await next(context);
    });
}

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapControllers();

app.Run();

/// <summary>Visible to the integration tests' WebApplicationFactory.</summary>
public partial class Program;
