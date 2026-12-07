using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Shared.Data;

/// <summary>Scoped. Only the command runner begins and commits; disposing without a commit rolls back.</summary>
internal sealed class UnitOfWork(NpgsqlDataSource dataSource) : IUnitOfWork, IDisposable, IAsyncDisposable
{
    private readonly List<DbContext> contexts = [];

    public NpgsqlConnection Connection { get; } = dataSource.CreateConnection();

    public NpgsqlTransaction? Transaction { get; private set; }

    public async Task BeginAsync(CancellationToken cancellationToken)
    {
        if (Transaction is not null)
        {
            throw new InvalidOperationException("A command is already running in this scope.");
        }
        await Connection.OpenAsync(cancellationToken);
        Transaction = await Connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        foreach (var context in contexts)
        {
            await context.Database.UseTransactionAsync(Transaction, cancellationToken);
        }
    }

    public Task CommitAsync(CancellationToken cancellationToken) =>
        (Transaction ?? throw new InvalidOperationException("No command is running in this scope."))
            .CommitAsync(cancellationToken);

    /// <summary>Called for every context created in this scope, so it joins the transaction.</summary>
    internal void Enlist(DbContext context)
    {
        contexts.Add(context);
        if (Transaction is not null)
        {
            context.Database.UseTransaction(Transaction);
        }
    }

    public void Dispose()
    {
        Transaction?.Dispose(); // rolls back unless committed
        Connection.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (Transaction is not null)
        {
            await Transaction.DisposeAsync();
        }
        await Connection.DisposeAsync();
    }
}
