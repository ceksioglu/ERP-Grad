using Erp.Core.Accounts;
using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Core.Features.Employees;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Erp.Shared.Modules;
using Erp.Shared.Queries;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core;

/// <summary>Core module. Owns the core and auth schemas: master data, and the accounts people sign in with. Owner: ceksioglu.</summary>
public sealed class CoreModule : IModule
{
    public string Name => "Core";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CoreDbContext>(new ModuleTables(OwnedSchemas: ["core"]));
        services.AddModuleDbContext<AuthDbContext>(new ModuleTables(OwnedSchemas: [AuthDbContext.Schema]));
        services.AddConstraintErrors(CoreErrors.Constraints);
        services.AddCommandHandlers(typeof(CoreModule).Assembly);
        services.AddQueries(typeof(CoreModule).Assembly);
        services.AddAccounts(configuration);
        services.AddScoped<IEmployees, EmployeeRegistry>();
        services.AddScoped<IShipmentCompletionEligibility, ShipmentCompletionEligibility>();
    }
}
