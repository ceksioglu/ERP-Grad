using Erp.Shared.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory;

/// <summary>Inventory module. Owns the inventory schema. Owner: ceksioglu.</summary>
public sealed class InventoryModule : IModule
{
    public string Name => "Inventory";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        // Services are added as this module is built.
    }
}
