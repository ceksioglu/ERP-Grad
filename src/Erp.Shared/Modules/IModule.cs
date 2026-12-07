using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Shared.Modules;

/// <summary>
/// One backend module, such as Manufacturing or Sales. Erp.Api lists every module,
/// calls <see cref="AddServices"/> at startup and loads the module's controllers.
/// </summary>
public interface IModule
{
    /// <summary>Name shown in logs and in the module list.</summary>
    string Name { get; }

    /// <summary>Registers the module's handlers, database context and contracts.</summary>
    void AddServices(IServiceCollection services, IConfiguration configuration);
}
