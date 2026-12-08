using Erp.Inventory.Data;
using Erp.Inventory.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Data;
using Erp.Shared.Errors;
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
        services.AddModuleDbContext<InventoryDbContext>(new ModuleTables(
            OwnedSchemas: ["inventory"],
            InsertOnly: ["inventory.stock_movement", "inventory.stock_transfer"], // INV-6: posted movements are final
            ReadOnly: ["inventory.stock_balance"]));                              // INV-7: only movements change balances
        services.AddConstraintErrors(InventoryErrors.Constraints);
        services.AddCommandHandlers(typeof(InventoryModule).Assembly);
    }
}
