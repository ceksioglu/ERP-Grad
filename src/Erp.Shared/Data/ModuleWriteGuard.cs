using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Erp.Shared.Data;

/// <summary>
/// Stops a module's context from saving changes to tables it doesn't own, and from changing or deleting
/// rows that are final. These are programming errors, so they fail with an exception (500), before any SQL runs.
/// ExecuteUpdate and ExecuteDelete skip SaveChanges, so they aren't checked here; the database still blocks
/// changes to posted records.
/// </summary>
public sealed class ModuleWriteGuard(ModuleTables tables) : SaveChangesInterceptor
{
    private readonly HashSet<string> owned = [.. tables.OwnedSchemas];
    private readonly HashSet<string> insertOnly = [.. tables.InsertOnly ?? []];
    private readonly HashSet<string> readOnly = [.. tables.ReadOnly ?? []];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Check(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Check(eventData.Context);
        return ValueTask.FromResult(result);
    }

    internal void Check(DbContext? context)
    {
        if (context is null)
        {
            return;
        }
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }
            var schema = entry.Metadata.GetSchema() ?? "public";
            var table = $"{schema}.{entry.Metadata.GetTableName()}";
            var problem =
                !owned.Contains(schema) ? $"{context.GetType().Name} may not write {table}: the {schema} schema belongs to another module."
                : readOnly.Contains(table) ? $"{table} is read only; the database keeps it up to date."
                : insertOnly.Contains(table) && entry.State != EntityState.Added ? $"Rows in {table} are final: post a reversing record instead of {Describe(entry)}."
                : null;
            if (problem is not null)
            {
                throw new InvalidOperationException(problem);
            }
        }
    }

    private static string Describe(EntityEntry entry) => entry.State == EntityState.Deleted ? "deleting" : "changing";
}
