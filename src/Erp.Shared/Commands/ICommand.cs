namespace Erp.Shared.Commands;

/// <summary>
/// A request to change data, answered with <typeparamref name="TResponse"/>. Run it with
/// <see cref="ICommandRunner"/>; its <see cref="ICommandHandler{TCommand,TResponse}"/> does the work.
/// Make commands records, so a retried request with the same Idempotency-Key can be recognised.
/// </summary>
public interface ICommand<TResponse>;

/// <summary>A command that creates a document: the API answers 201 Created instead of 200 OK.</summary>
public interface ICreateCommand<TResponse> : ICommand<TResponse>;

/// <summary>The response of a command with nothing to return. Its action answers 204 No Content.</summary>
public sealed record Done
{
    public static readonly Done Value = new();
}

/// <summary>
/// Does the work of one command, inside the transaction the command runner opened.
/// Lock the parent row first, then check, then write (backend-rules.md rule 2).
/// Throw <see cref="Errors.ErpException"/> when a business rule fails; everything is then rolled back.
/// Never begin or commit a transaction here.
/// </summary>
public interface ICommandHandler<in TCommand, TResponse>
    where TCommand : ICommand<TResponse>
{
    Task<TResponse> HandleAsync(TCommand command, CancellationToken cancellationToken);
}
