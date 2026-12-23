using Erp.HR.Data;
using Erp.HR.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Erp.Shared.Modules;
using Erp.Shared.Queries;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.HR;

/// <summary>HR module. Owns the hr schema. Owner: gmgunel.</summary>
public sealed class HrModule : IModule
{
    public string Name => "HR";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<HRDbContext>(new ModuleTables(OwnedSchemas: ["hr"], InsertOnly: ["hr.employment_status_event"]));
        services.AddConstraintErrors(HrErrors.Constraints);
        services.AddCommandHandlers(typeof(HrModule).Assembly);
        services.AddQueries(typeof(HrModule).Assembly);
    }
}
