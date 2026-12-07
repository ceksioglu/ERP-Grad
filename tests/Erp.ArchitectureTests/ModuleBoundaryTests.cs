using System.Reflection;
using Erp.Shared.Modules;
using NetArchTest.Rules;

namespace Erp.ArchitectureTests;

/// <summary>
/// Modules talk to each other only through contracts in Erp.Shared/Contracts, never directly, so each owner
/// can change their module without breaking another. (Sales and Manufacturing call each other, and two projects
/// can't reference each other, which is why the contracts live in Erp.Shared.)
/// </summary>
public sealed class ModuleBoundaryTests
{
    private static readonly Assembly[] Modules =
    [
        .. typeof(Program).Assembly.GetReferencedAssemblies()
            .Select(Assembly.Load)
            .Where(assembly => assembly.GetTypes().Any(type => typeof(IModule).IsAssignableFrom(type) && type.IsClass)),
    ];

    public static TheoryData<string> ModuleNames() => [.. Modules.Select(module => module.GetName().Name!)];

    [Fact]
    public void Every_module_is_found()
    {
        Assert.Equal(
            ["Erp.Core", "Erp.HR", "Erp.Inventory", "Erp.Manufacturing", "Erp.Purchasing", "Erp.Sales"],
            ModuleNames().Select(row => row.Data).Order());
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Module_uses_no_other_module(string module)
    {
        var others = Modules.Select(assembly => assembly.GetName().Name!).Where(name => name != module).ToArray();

        var result = Types.InAssembly(Modules.Single(assembly => assembly.GetName().Name == module))
            .ShouldNot().HaveDependencyOnAny(others)
            .GetResult();

        Assert.True(result.IsSuccessful, $"{module} uses another module directly: {string.Join(", ", result.FailingTypeNames ?? [])}. Go through a contract in Erp.Shared/Contracts.");
    }

    [Fact]
    public void Shared_uses_no_module_and_not_the_api()
    {
        var result = Types.InAssembly(typeof(IModule).Assembly)
            .ShouldNot().HaveDependencyOnAny([.. Modules.Select(assembly => assembly.GetName().Name!), "Erp.Api"])
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Controllers_reach_the_database_only_through_commands_and_queries(string module)
    {
        var controllers = Modules.Single(assembly => assembly.GetName().Name == module).GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Microsoft.AspNetCore.Mvc.ControllerBase)));

        // What a controller is given: constructor parameters (also kept in fields) and action parameters ([FromServices]).
        var offending = controllers.SelectMany(controller =>
                controller.GetConstructors().SelectMany(constructor => constructor.GetParameters()).Select(parameter => parameter.ParameterType)
                    .Concat(controller.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Select(field => field.FieldType))
                    .Concat(controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).SelectMany(method => method.GetParameters()).Select(parameter => parameter.ParameterType))
                    .Where(IsDatabaseAccess)
                    .Select(type => $"{controller.Name} uses {type.Name}"))
            .Distinct();

        Assert.True(!offending.Any(), $"{string.Join("; ", offending)}. Controllers call ICommandRunner or a query; the handler uses the database.");
    }

    private static bool IsDatabaseAccess(Type type) =>
        typeof(Microsoft.EntityFrameworkCore.DbContext).IsAssignableFrom(type)
        || typeof(Erp.Shared.Data.IUnitOfWork).IsAssignableFrom(type)
        || type.Namespace?.StartsWith("Npgsql", StringComparison.Ordinal) == true
        || type.Namespace?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true;

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Module_keeps_its_namespace(string module) // the boundary rule above matches by namespace
    {
        var outside = Modules.Single(assembly => assembly.GetName().Name == module).GetTypes()
            .Where(type => !Outermost(type).Name.StartsWith('<')) // compiler-generated types have no namespace
            .Where(type => type.Namespace != module && type.Namespace?.StartsWith(module + ".", StringComparison.Ordinal) != true)
            .Select(type => type.FullName);

        Assert.Empty(outside);
    }

    private static Type Outermost(Type type) => type.DeclaringType is { } outer ? Outermost(outer) : type;
}
