using System.Reflection;
using Erp.Shared.Modules;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Erp.ArchitectureTests;

/// <summary>
/// Every endpoint that changes data says who may call it, so a forgotten policy can't let any signed-in user write
/// another cycle's data. Reads need no attribute: any signed-in user may read.
/// </summary>
public sealed class EndpointAuthorizationTests
{
    private static readonly Assembly[] Assemblies =
    [
        typeof(Program).Assembly,
        .. typeof(Program).Assembly.GetReferencedAssemblies()
            .Select(Assembly.Load)
            .Where(assembly => assembly.GetTypes().Any(type => typeof(IModule).IsAssignableFrom(type) && type.IsClass)),
    ];

    private static IEnumerable<(Type Controller, MethodInfo Action)> Actions() =>
        Assemblies.SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsSubclassOf(typeof(ControllerBase)) && !type.IsAbstract)
            .SelectMany(controller => controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(action => action.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Select(action => (controller, action)));

    private static IEnumerable<T> Attributes<T>(Type controller, MethodInfo action) =>
        action.GetCustomAttributes(true).OfType<T>().Concat(controller.GetCustomAttributes(true).OfType<T>());

    [Fact]
    public void There_are_actions_to_check()
    {
        Assert.Contains(Actions(), endpoint => endpoint.Controller.Name == "UsersController");
    }

    [Fact]
    public void Every_writing_action_says_who_may_call_it()
    {
        var unmarked = Actions()
            .Where(endpoint => endpoint.Action.GetCustomAttributes<HttpMethodAttribute>().SelectMany(http => http.HttpMethods).Any(method => method != "GET"))
            .Where(endpoint => !Attributes<IAuthorizeData>(endpoint.Controller, endpoint.Action).Any()
                               && !Attributes<IAllowAnonymous>(endpoint.Controller, endpoint.Action).Any())
            .Select(endpoint => $"{endpoint.Controller.Name}.{endpoint.Action.Name}");

        Assert.True(!unmarked.Any(),
            $"Say who may call {string.Join(", ", unmarked)}: [Authorize(Policy = ErpPolicies.Write...)] for a cycle's writes, [Authorize] for any signed-in user, [AllowAnonymous] for nobody signed in.");
    }

    [Fact]
    public void Every_policy_an_endpoint_names_exists()
    {
        var unknown = Actions()
            .SelectMany(endpoint => Attributes<IAuthorizeData>(endpoint.Controller, endpoint.Action)
                .Where(data => data.Policy is not null && !ErpPolicies.Roles.ContainsKey(data.Policy))
                .Select(data => $"{endpoint.Controller.Name}.{endpoint.Action.Name}: {data.Policy}"));

        Assert.Empty(unknown);
    }
}
