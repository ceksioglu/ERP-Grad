using Erp.Shared.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.UnitTests.Foundation;

/// <summary>A module's context may write only its own schemas, never change final rows, and never write read-only tables.</summary>
public sealed class ModuleWriteGuardTests
{
    private static readonly ModuleWriteGuard Guard = new(new ModuleTables(
        OwnedSchemas: ["mine"],
        InsertOnly: ["mine.posted"],
        ReadOnly: ["mine.balance"]));

    [Theory]
    [InlineData(typeof(Own), EntityState.Added)]
    [InlineData(typeof(Own), EntityState.Modified)]
    [InlineData(typeof(Own), EntityState.Deleted)]
    [InlineData(typeof(Posted), EntityState.Added)]
    [InlineData(typeof(Theirs), EntityState.Unchanged)]
    public void Allowed(Type entity, EntityState state)
    {
        using var context = ContextWith(entity, state);

        Guard.Check(context);
    }

    [Theory]
    [InlineData(typeof(Theirs), EntityState.Added, "belongs to another module")]
    [InlineData(typeof(Theirs), EntityState.Modified, "belongs to another module")]
    [InlineData(typeof(Posted), EntityState.Modified, "are final")]
    [InlineData(typeof(Posted), EntityState.Deleted, "are final")]
    [InlineData(typeof(Balance), EntityState.Added, "is read only")]
    [InlineData(typeof(Balance), EntityState.Modified, "is read only")]
    public void Rejected(Type entity, EntityState state, string reason)
    {
        using var context = ContextWith(entity, state);

        var error = Assert.Throws<InvalidOperationException>(() => Guard.Check(context));
        Assert.Contains(reason, error.Message);
    }

    private static TestContext ContextWith(Type entity, EntityState state)
    {
        var context = new TestContext();
        context.Entry(Activator.CreateInstance(entity)!).State = state;
        return context;
    }

    private sealed class TestContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql("Host=never.used");

        protected override void OnModelCreating(ModelBuilder model)
        {
            model.Entity<Own>().ToTable("thing", "mine");
            model.Entity<Posted>().ToTable("posted", "mine");
            model.Entity<Balance>().ToTable("balance", "mine");
            model.Entity<Theirs>().ToTable("thing", "theirs");
        }
    }

    private sealed class Own { public int Id { get; set; } = 1; }
    private sealed class Posted { public int Id { get; set; } = 1; }
    private sealed class Balance { public int Id { get; set; } = 1; }
    private sealed class Theirs { public int Id { get; set; } = 1; }
}
