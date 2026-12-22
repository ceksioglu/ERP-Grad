using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Orders;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Erp.Shared.Modules;
using Erp.Shared.Queries;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Manufacturing;

/// <summary>Manufacturing module (P2M). Owns the engineering, planning and production schemas. Owner: ceksioglu.</summary>
public sealed class ManufacturingModule : IModule
{
    public string Name => "Manufacturing";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<ManufacturingDbContext>(new ModuleTables(
            OwnedSchemas: ["engineering", "planning", "production"],
            InsertOnly: ["production.material_movement", "production.production_receipt", "production.item_unit_transfer", "production.item_unit_return"])); // MFG-20: posted rows are final
        services.AddConstraintErrors(ManufacturingErrors.Constraints);
        services.AddCommandHandlers(typeof(ManufacturingModule).Assembly);
        services.AddQueries(typeof(ManufacturingModule).Assembly);
        services.AddScoped<IProductionOrderQueries, OpenProductionOrders>(); // HR-7, for HR: replaces the stand-in
        services.AddScoped<IItemUnits, ItemUnitRegistry>(); // SAL-16 for Sales, INV-9 for stock transfers: replaces the stand-in
    }
}
