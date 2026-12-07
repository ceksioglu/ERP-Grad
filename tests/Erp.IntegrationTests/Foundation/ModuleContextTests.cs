using Erp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Foundation;

/// <summary>
/// Every module's database context builds its model and can read its tables. A generated context that EF
/// rejects fails here, not at the first request that uses it.
/// </summary>
public sealed class ModuleContextTests(ErpApi api) : IClassFixture<ErpApi>
{
    public static TheoryData<string> Contexts() =>
    [
        .. typeof(Program).Assembly.GetReferencedAssemblies()
            .Where(name => name.Name!.StartsWith("Erp.", StringComparison.Ordinal))
            .SelectMany(name => System.Reflection.Assembly.Load(name).GetTypes())
            .Where(type => type.IsSubclassOf(typeof(DbContext)) && !type.IsAbstract)
            .Select(type => type.AssemblyQualifiedName!),
    ];

    [Theory]
    [MemberData(nameof(Contexts))]
    public async Task Context_builds_its_model_and_reads_every_table(string contextType)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var context = (DbContext)scope.ServiceProvider.GetRequiredService(Type.GetType(contextType)!);

        foreach (var entity in context.Model.GetEntityTypes().Where(entity => entity.GetTableName() is not null))
        {
            var query = (IQueryable<object>)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!
                .MakeGenericMethod(entity.ClrType).Invoke(context, null)!;
            await query.Take(1).ToListAsync(TestContext.Current.CancellationToken);
        }
    }
}
