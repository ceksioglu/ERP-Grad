using Erp.Shared.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales;

/// <summary>Sales module. Owns the sales schema. Owner: gmgunel.</summary>
public sealed class SalesModule : IModule
{
    public string Name => "Sales";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        // Stub: gmgunel adds this module's services here, starting at kick-off.
    }
}
