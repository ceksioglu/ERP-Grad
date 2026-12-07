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
        // Services are added as this module is built.
    }
}
