using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Erp.Shared.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core;

/// <summary>Core module. Owns the core schema. Owner: ceksioglu.</summary>
public sealed class CoreModule : IModule
{
    public string Name => "Core";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CoreDbContext>(new ModuleTables(OwnedSchemas: ["core"]));
        services.AddConstraintErrors(CoreErrors.Constraints);
        services.AddCommandHandlers(typeof(CoreModule).Assembly);
    }
}
