using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Shared.Queries;

public static class QueryServices
{
    /// <summary>
    /// Registers every query class in a module's assembly: each class whose name ends in "Queries", such as
    /// UserQueries, once per request. Controllers and handlers take them in their constructors. Query classes only
    /// read (an architecture test checks); changes go through commands. Call it from the module's AddServices.
    /// </summary>
    public static IServiceCollection AddQueries(this IServiceCollection services, Assembly assembly)
    {
        foreach (var type in QueryTypes(assembly))
        {
            services.TryAddScoped(type);
        }
        return services;
    }

    /// <summary>The query classes in an assembly, as <see cref="AddQueries"/> finds them.</summary>
    public static IEnumerable<Type> QueryTypes(Assembly assembly) =>
        assembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false }
                                          && type.Name.EndsWith("Queries", StringComparison.Ordinal));
}
