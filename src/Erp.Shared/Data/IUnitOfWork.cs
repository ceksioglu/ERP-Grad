using Npgsql;

namespace Erp.Shared.Data;

/// <summary>
/// The one connection, and during a command the one transaction, that every database context
/// in the current scope uses. The command runner begins and commits it; handlers never do.
/// </summary>
public interface IUnitOfWork
{
    NpgsqlConnection Connection { get; }

    /// <summary>The command's transaction, or null outside a command (plain reads).</summary>
    NpgsqlTransaction? Transaction { get; }
}
