using System.Collections.Concurrent;

namespace Erp.Shared.Contracts.Fakes;

/// <summary>
/// Every call a stand-in contract received, for tests: a caller's test can check what it asked another module
/// to do before that module exists. One log for the whole API.
/// </summary>
public sealed class ContractCallLog
{
    private readonly ConcurrentQueue<ContractCall> calls = new();

    /// <summary>The calls so far, oldest first.</summary>
    public IReadOnlyList<ContractCall> Calls => [.. calls];

    /// <summary>The calls to one contract's method, oldest first.</summary>
    public IReadOnlyList<ContractCall> CallsTo<TContract>(string method) =>
        [.. calls.Where(call => call.Contract == typeof(TContract) && call.Method == method)];

    internal void Add(ContractCall call) => calls.Enqueue(call);
}

/// <summary>One call to a stand-in: which contract and method, and its arguments in order (without the cancellation token).</summary>
public sealed record ContractCall(Type Contract, string Method, IReadOnlyList<object?> Arguments);
