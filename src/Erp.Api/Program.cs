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
var webApp = app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists;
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

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapControllers();

if (webApp)
{
    // Every other address is one of the app's pages: index.html loads the app, and its router shows the page.
    // Unknown API addresses still get a 404 problem, never the app.
    app.MapFallback("/api/{**path}", () => Results.NotFound()).ExcludeFromDescription();
    app.MapFallbackToFile("index.html").AllowAnonymous();
}

app.Run();

/// <summary>Visible to the integration tests' WebApplicationFactory.</summary>
public partial class Program;
