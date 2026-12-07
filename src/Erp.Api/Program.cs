using System.Text.Json.Serialization;
using Erp.Api;
using Erp.Api.Errors;
using Erp.Api.Localization;
using Erp.Api.OpenApi;

var builder = WebApplication.CreateBuilder(args);

// Controllers live in the modules. Each module also registers its own services.
var controllers = builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
foreach (var module in ErpModules.All)
{
    module.AddServices(builder.Services, builder.Configuration);
    controllers.AddApplicationPart(module.GetType().Assembly);
}

builder.Services.AddLocalization();
builder.Services.AddErpProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "ERP-Grad API";
        document.Info.Description = "Backend for the ERP-Grad furniture company: O2C, P2P, P2M and H2R on one shared database.";
        return Task.CompletedTask;
    });
    options.AddOperationTransformer<AcceptLanguageHeader>();
});

var app = builder.Build();

// Language first, so error responses written further down are translated too.
app.UseRequestLocalization(Languages.Options());
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "ERP-Grad API v1");
        options.DocumentTitle = "ERP-Grad API";
    });
    app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
}

app.MapHealthChecks("/health");
app.MapControllers();

app.Run();

/// <summary>Visible to the integration tests' WebApplicationFactory.</summary>
public partial class Program;
