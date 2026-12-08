using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Erp.Shared.Data;

public static class DataServices
{
    /// <summary>
    /// Registers a module's database context. It uses the scope's shared connection and transaction,
    /// and may write only the tables in <paramref name="tables"/>.
    /// </summary>
    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services, ModuleTables tables)
        where TContext : DbContext
    {
        var guard = new ModuleWriteGuard(tables);
        services.AddDbContext<TContext>((provider, options) => options
            .UseNpgsql(provider.GetRequiredService<IUnitOfWork>().Connection)
            .AddInterceptors(guard)
            // A constraint violation is an ordinary 409 (not enough stock, a duplicate code), so EF shouldn't log it
            // as an error. Unexpected failures are still logged as errors by the API's exception handler.
            .ConfigureWarnings(warnings => warnings.Log(
                (RelationalEventId.CommandError, LogLevel.Debug),
                (CoreEventId.SaveChangesFailed, LogLevel.Debug))));

        // Every context created in a scope joins that scope's transaction.
        services.Replace(ServiceDescriptor.Scoped(provider =>
        {
            var context = ActivatorUtilities.CreateInstance<TContext>(provider);
            ((UnitOfWork)provider.GetRequiredService<IUnitOfWork>()).Enlist(context);
            return context;
        }));
        return services;
    }

    /// <summary>The shared data services: the scoped unit of work. Called once, by the API host.</summary>
    public static IServiceCollection AddErpData(this IServiceCollection services)
    {
        services.AddScoped<UnitOfWork>();
        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<UnitOfWork>());
        return services;
    }
}
