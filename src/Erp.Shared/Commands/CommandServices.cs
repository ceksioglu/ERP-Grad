using System.Reflection;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Shared.Commands;

public static class CommandServices
{
    /// <summary>Registers every command handler in a module's assembly. Call it from the module's AddServices.</summary>
    public static IServiceCollection AddCommandHandlers(this IServiceCollection services, Assembly assembly)
    {
        var handlers = assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false })
            .SelectMany(type => type.GetInterfaces()
                .Where(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(ICommandHandler<,>))
                .Select(contract => (contract, type)));
        foreach (var (contract, type) in handlers)
        {
            services.AddScoped(contract, type);
        }
        return services;
    }

    /// <summary>The command runner, the caller, the active-employee check and the posting rules. Called once, by the API host.</summary>
    public static IServiceCollection AddErpCommands(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddOptions<CommandRunnerOptions>();
        services.TryAddScoped<ICurrentUser, HttpCurrentUser>();
        services.TryAddScoped<IEmployeeStatus, EmployeeStatus>();
        services.TryAddScoped<IPostingRules, PostingRules>();
        services.AddScoped<ICommandRunner, CommandRunner>();
        return services;
    }
}
