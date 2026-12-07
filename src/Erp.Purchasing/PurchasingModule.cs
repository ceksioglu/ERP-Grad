using Erp.Shared.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing;

/// <summary>Purchasing module. Owns the purchasing schema. Owner: ziyad-21.</summary>
public sealed class PurchasingModule : IModule
{
    public string Name => "Purchasing";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        // Stub: ziyad-21 adds this module's services here, starting at kick-off.
    }
}
