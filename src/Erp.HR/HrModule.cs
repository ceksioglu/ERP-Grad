using Erp.Shared.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.HR;

/// <summary>HR module. Owns the hr schema. Owner: gmgunel.</summary>
public sealed class HrModule : IModule
{
    public string Name => "HR";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        // Stub: gmgunel adds this module's services here, starting at kick-off.
    }
}
