namespace Erp.Shared.Commands;

/// <summary>Runs every write. Controllers call it; they never write data themselves.</summary>
public interface ICommandRunner
{
    /// <summary>
    /// Runs the command's handler in one transaction, then commits. It retries the whole command on a
    /// deadlock or serialization failure. When the request has an Idempotency-Key that was already used
    /// for the same request, it returns the saved response and changes nothing. Otherwise a caller whose employee
    /// isn't active gets 403 employee_not_active (CORE-2, HR-9) before the handler runs.
    /// </summary>
    Task<TResponse> ExecuteAsync<TResponse>(ICommand<TResponse> command, CancellationToken cancellationToken);
}
