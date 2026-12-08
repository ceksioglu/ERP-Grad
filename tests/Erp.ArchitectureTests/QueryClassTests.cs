using System.Reflection;
using Erp.Shared.Modules;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Erp.ArchitectureTests;

/// <summary>
/// Query classes (named *Queries, registered by AddQueries) only read. Changes go through a command, which runs in
/// a transaction, checks the caller and can be retried; a query has none of that.
/// </summary>
public sealed class QueryClassTests
{
    private static readonly Assembly[] Modules =
    [
        .. typeof(Program).Assembly.GetReferencedAssemblies()
            .Select(Assembly.Load)
            .Where(assembly => assembly.GetTypes().Any(type => typeof(IModule).IsAssignableFrom(type) && type.IsClass)),
    ];

    // Methods that write: EF's save and bulk changes, raw SQL commands, and the command runner.
    private static readonly HashSet<string> Writes =
    [
        "SaveChanges", "SaveChangesAsync", "ExecuteUpdate", "ExecuteUpdateAsync", "ExecuteDelete", "ExecuteDeleteAsync",
        "ExecuteSql", "ExecuteSqlAsync", "ExecuteSqlRaw", "ExecuteSqlRawAsync", "ExecuteSqlInterpolated", "ExecuteSqlInterpolatedAsync",
        "ExecuteNonQuery", "ExecuteNonQueryAsync",
    ];

    public static TheoryData<string> ModuleNames() => [.. Modules.Select(module => module.GetName().Name!)];

    [Fact]
    public void The_check_finds_a_query_class_that_saves()
    {
        Assert.Equal(["SavingQueries.TouchAsync calls DbContext.SaveChangesAsync"], WritesIn(typeof(QueryClassTests).Assembly));
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Query_classes_only_read(string module)
    {
        var writes = WritesIn(Modules.Single(assembly => assembly.GetName().Name == module));

        Assert.True(writes.Count == 0, $"{string.Join("; ", writes)}. Make it a command, run with ICommandRunner.");
    }

    /// <summary>Every call to a writing method in the assembly's query classes, including their lambdas and async methods.</summary>
    private static List<string> WritesIn(Assembly assembly)
    {
        var queries = QueryServices.QueryTypes(assembly).Select(type => type.FullName).ToHashSet();
        using var definition = AssemblyDefinition.ReadAssembly(assembly.Location);
        return
        [
            .. definition.MainModule.Types
                .Where(type => queries.Contains(type.FullName))
                .SelectMany(type => WithNested(type).Select(inner => (Query: type, Inner: inner)))
                .SelectMany(pair => pair.Inner.Methods.Where(method => method.HasBody).Select(method => (pair.Query, Method: method)))
                .SelectMany(pair => pair.Method.Body.Instructions
                    .Where(instruction => instruction.OpCode.FlowControl == FlowControl.Call && instruction.Operand is MethodReference)
                    .Select(instruction => (MethodReference)instruction.Operand)
                    .Where(called => Writes.Contains(called.Name) || called.DeclaringType.Name == "ICommandRunner")
                    .Select(called => $"{pair.Query.Name}.{Readable(pair.Method)} calls {called.DeclaringType.Name}.{called.Name}"))
                .Distinct(),
        ];
    }

    private static IEnumerable<TypeDefinition> WithNested(TypeDefinition type) => [type, .. type.NestedTypes.SelectMany(WithNested)];

    // An async method's body is in its state machine's MoveNext: name it after the method, <TouchAsync>d__1 -> TouchAsync.
    private static string Readable(MethodDefinition method) =>
        method.DeclaringType.Name.StartsWith('<') && method.Name == "MoveNext"
            ? method.DeclaringType.Name[1..method.DeclaringType.Name.IndexOf('>')]
            : method.Name;
}

/// <summary>An example the check above must catch. It isn't in a module, so nothing registers it.</summary>
internal sealed class SavingQueries(DbContext context)
{
    public async Task<int> TouchAsync(CancellationToken cancellationToken) => await context.SaveChangesAsync(cancellationToken);
}
