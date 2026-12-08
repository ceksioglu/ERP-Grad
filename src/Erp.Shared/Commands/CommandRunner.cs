using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace Erp.Shared.Commands;

public sealed class CommandRunnerOptions
{
    /// <summary>How many times a command runs before a deadlock or serialization failure is given up on.</summary>
    public int MaxAttempts { get; set; } = 3;
}

internal sealed class CommandRunner(
    IServiceScopeFactory scopes,
    IHttpContextAccessor http,
    ICurrentUser user,
    IOptions<MvcJsonOptions> json,
    IOptions<CommandRunnerOptions> options,
    ILogger<CommandRunner> logger) : ICommandRunner
{
    private static readonly ConcurrentDictionary<Type, object> Invokers = new();

    public async Task<TResponse> ExecuteAsync<TResponse>(ICommand<TResponse> command, CancellationToken cancellationToken)
    {
        var request = http.HttpContext?.Request;
        var key = request is null ? null : IdempotencyKey.Read(request);
        var saved = key is null ? null : new SavedResponse(key.Value, Hash(command), command is ICreateCommand<TResponse> ? 201 : 200, user.EmployeeId);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await RunOnceAsync(command, saved, cancellationToken);
            }
            catch (Exception exception) when (attempt < options.Value.MaxAttempts && IsTransient(exception))
            {
                logger.LogWarning("{Command} hit {Error} on attempt {Attempt}; running it again.",
                    command.GetType().Name, Find<PostgresException>(exception)!.SqlState, attempt);
                await Task.Delay(Random.Shared.Next(10, 50) * attempt, cancellationToken);
            }
        }
    }

    // Each attempt gets a new scope: a new connection, transaction and database contexts.
    private async Task<TResponse> RunOnceAsync<TResponse>(ICommand<TResponse> command, SavedResponse? saved, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var unit = scope.ServiceProvider.GetRequiredService<UnitOfWork>();
        await unit.BeginAsync(cancellationToken);

        if (saved is not null && await FindAsync(unit, saved, cancellationToken) is { } body)
        {
            http.HttpContext?.Response.Headers.Append(IdempotencyKey.ReplayedHeaderName, "true");
            return JsonSerializer.Deserialize<TResponse>(body, json.Value.JsonSerializerOptions)!;
        }

        // CORE-2, HR-9: only an active employee records anything. A replay above records nothing new, so it's allowed.
        if (!await scope.ServiceProvider.GetRequiredService<IEmployeeStatus>().IsActiveAsync(user.EmployeeId, cancellationToken))
        {
            throw new ErpException(SharedErrors.EmployeeNotActive);
        }
        var invoker = (HandlerInvoker<TResponse>)Invokers.GetOrAdd(command.GetType(), type =>
            Activator.CreateInstance(typeof(HandlerInvoker<,>).MakeGenericType(type, typeof(TResponse)))!);
        var response = await invoker.InvokeAsync(scope.ServiceProvider, command, cancellationToken);

        if (saved is not null)
        {
            await SaveAsync(unit, saved, JsonSerializer.Serialize(response, json.Value.JsonSerializerOptions), cancellationToken);
        }
        await unit.CommitAsync(cancellationToken);
        return response;
    }

    /// <summary>
    /// Waits for any request with the same key to finish, then returns its saved response, if it was the same request.
    /// The lock is released when the transaction ends.
    /// </summary>
    private static async Task<string?> FindAsync(UnitOfWork unit, SavedResponse saved, CancellationToken cancellationToken)
    {
        await using (var lockKey = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended($1::text, 0))", unit.Connection, unit.Transaction))
        {
            lockKey.Parameters.Add(new NpgsqlParameter { Value = saved.Key });
            await lockKey.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var find = new NpgsqlCommand("SELECT request_hash, response_body::text FROM api.idempotency_key WHERE key = $1", unit.Connection, unit.Transaction);
        find.Parameters.Add(new NpgsqlParameter { Value = saved.Key });
        await using var row = await find.ExecuteReaderAsync(cancellationToken);
        if (!await row.ReadAsync(cancellationToken))
        {
            return null;
        }
        // The same key with another request, or from another user, is a client mistake: don't replay it.
        return ((byte[])row[0]).AsSpan().SequenceEqual(saved.RequestHash)
            ? row.IsDBNull(1) ? "null" : row.GetString(1)
            : throw new ErpException(SharedErrors.IdempotencyKeyConflict);
    }

    private static async Task SaveAsync(UnitOfWork unit, SavedResponse saved, string body, CancellationToken cancellationToken)
    {
        await using var insert = new NpgsqlCommand(
            "INSERT INTO api.idempotency_key (key, request_hash, response_status, response_body, created_by) VALUES ($1, $2, $3, $4, $5)",
            unit.Connection, unit.Transaction);
        insert.Parameters.Add(new NpgsqlParameter { Value = saved.Key });
        insert.Parameters.Add(new NpgsqlParameter { Value = saved.RequestHash });
        insert.Parameters.Add(new NpgsqlParameter { Value = (short)saved.Status });
        insert.Parameters.Add(new NpgsqlParameter { Value = body, NpgsqlDbType = NpgsqlDbType.Jsonb });
        insert.Parameters.Add(new NpgsqlParameter { Value = saved.EmployeeId });
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Same command type, same values and same caller give the same hash.</summary>
    private byte[] Hash(object command) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{command.GetType().FullName}\n{user.EmployeeId}\n{JsonSerializer.Serialize(command, command.GetType(), json.Value.JsonSerializerOptions)}"));

    private static bool IsTransient(Exception exception) =>
        Find<PostgresException>(exception)?.SqlState is PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure;

    internal static T? Find<T>(Exception? exception) where T : Exception
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is T found)
            {
                return found;
            }
        }
        return null;
    }

    private sealed record SavedResponse(Guid Key, byte[] RequestHash, int Status, int EmployeeId);

    private abstract class HandlerInvoker<TResponse>
    {
        public abstract Task<TResponse> InvokeAsync(IServiceProvider services, ICommand<TResponse> command, CancellationToken cancellationToken);
    }

    private sealed class HandlerInvoker<TCommand, TResponse> : HandlerInvoker<TResponse>
        where TCommand : ICommand<TResponse>
    {
        public override Task<TResponse> InvokeAsync(IServiceProvider services, ICommand<TResponse> command, CancellationToken cancellationToken) =>
            services.GetRequiredService<ICommandHandler<TCommand, TResponse>>().HandleAsync((TCommand)command, cancellationToken);
    }
}
