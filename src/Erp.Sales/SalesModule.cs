using Erp.Sales.Data;
using Erp.Sales.Features.Planning;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Sales;
using Erp.Shared.Data;
using Erp.Shared.Modules;
using Erp.Shared.Queries;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales;

/// <summary>Sales module. Owns the sales schema. Owner: gmgunel.</summary>
public sealed class SalesModule : IModule
{
    public string Name => "Sales";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SalesDbContext>(new ModuleTables(
            OwnedSchemas: ["sales"],
            InsertOnly: ["sales.shipment", "sales.sales_return", "sales.customer_payment"]));
        services.AddScoped<ISalesPlanning, SalesPlanning>();
        services.AddCommandHandlers(typeof(SalesModule).Assembly);
        services.AddQueries(typeof(SalesModule).Assembly);
    }
}
