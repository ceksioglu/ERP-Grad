using Erp.Shared.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Manufacturing;

/// <summary>Manufacturing module. Owns the engineering, planning, production schemas. Owner: ceksioglu.</summary>
public sealed class ManufacturingModule : IModule
{
    public string Name => "Manufacturing";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        // Services are added as this module is built.
    }
}
