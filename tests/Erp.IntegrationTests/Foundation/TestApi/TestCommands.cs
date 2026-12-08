using System.Collections.Concurrent;
using Erp.Core.Data;
using Erp.Inventory.Data;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.IntegrationTests.Foundation.TestApi;

/// <summary>Writes a department (core) and optionally a location (inventory) in one command, then may fail.</summary>
public sealed record CreateDepartment(string Code, string Name, string? LocationCode, bool FailAfterWriting) : ICreateCommand<DepartmentCreated>;

public sealed record DepartmentCreated(int DepartmentId, string Code, int CreatedBy);

internal sealed class CreateDepartmentHandler(CoreDbContext core, InventoryDbContext inventory, ICurrentUser user)
    : ICommandHandler<CreateDepartment, DepartmentCreated>
{
    public async Task<DepartmentCreated> HandleAsync(CreateDepartment command, CancellationToken cancellationToken)
    {
        var department = new Department { DepartmentCode = command.Code, DepartmentName = command.Name };
        core.Departments.Add(department);
        await core.SaveChangesAsync(cancellationToken);

        if (command.LocationCode is not null)
        {
            inventory.StockLocations.Add(new StockLocation { LocationCode = command.LocationCode, LocationName = command.Name, LocationType = "STORE" });
            await inventory.SaveChangesAsync(cancellationToken);
        }
        if (command.FailAfterWriting)
        {
            throw new ErpException(SharedErrors.ConstraintViolation);
        }
        return new DepartmentCreated(department.DepartmentId, command.Code, user.EmployeeId);
    }
}

/// <summary>Posts one stock movement through EF, recorded by the caller.</summary>
public sealed record PostMovement(string MovementType, int LocationId, int ItemId, decimal Quantity) : ICreateCommand<int>;

internal sealed class PostMovementHandler(InventoryDbContext inventory, ICurrentUser user, TimeProvider time)
    : ICommandHandler<PostMovement, int>
{
    public async Task<int> HandleAsync(PostMovement command, CancellationToken cancellationToken)
    {
        var movement = new StockMovement
        {
            MovementType = command.MovementType,
            LocationId = command.LocationId,
            ItemId = command.ItemId,
            Quantity = command.Quantity,
            MovedOn = DateOnly.FromDateTime(time.GetLocalNow().DateTime),
            RecordedBy = user.EmployeeId,
            Reason = "integration test",
        };
        inventory.StockMovements.Add(movement);
        await inventory.SaveChangesAsync(cancellationToken);
        return movement.MovementId;
    }
}

/// <summary>Runs SQL inside a command, to break a constraint on purpose.</summary>
public sealed record RunSql(string Sql) : ICommand<int>;

internal sealed class RunSqlHandler(CoreDbContext core) : ICommandHandler<RunSql, int>
{
    public Task<int> HandleAsync(RunSql command, CancellationToken cancellationToken) =>
        core.Database.ExecuteSqlRawAsync(command.Sql, cancellationToken);
}

/// <summary>
/// Locks two departments, first then second. Two of these in opposite order, meeting at a barrier
/// between the locks, deadlock: PostgreSQL cancels one, and the runner must run it again. Returns the attempt number.
/// </summary>
public sealed record LockDepartments(int First, int Second, string Pair) : ICommand<int>;

internal sealed class LockDepartmentsHandler(CoreDbContext core) : ICommandHandler<LockDepartments, int>
{
    public static readonly ConcurrentDictionary<string, int> Attempts = new();
    private static readonly ConcurrentDictionary<string, AsyncBarrier> Probe = new();

    public async Task<int> HandleAsync(LockDepartments command, CancellationToken cancellationToken)
    {
        var attempt = Attempts.AddOrUpdate($"{command.Pair}/{command.First}", 1, (_, count) => count + 1);
        await core.Database.ExecuteSqlAsync($"SELECT 1 FROM core.department WHERE department_id = {command.First} FOR UPDATE", cancellationToken);
        if (attempt == 1)
        {
            await Probe.GetOrAdd(command.Pair, _ => new AsyncBarrier(2)).SignalAndWaitAsync();
        }
        await core.Database.ExecuteSqlAsync($"SELECT 1 FROM core.department WHERE department_id = {command.Second} FOR UPDATE", cancellationToken);
        return attempt;
    }

    private sealed class AsyncBarrier(int count)
    {
        private readonly TaskCompletionSource everyone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrived;

        public Task SignalAndWaitAsync()
        {
            if (Interlocked.Increment(ref arrived) == count)
            {
                everyone.SetResult();
            }
            return everyone.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}

/// <summary>Posts stock movements through IStockPosting, as a module's command does.</summary>
public sealed record PostStock(IReadOnlyList<StockMovementRequest> Movements) : ICommand<IReadOnlyList<int>>;

internal sealed class PostStockHandler(IStockPosting stock) : ICommandHandler<PostStock, IReadOnlyList<int>>
{
    public Task<IReadOnlyList<int>> HandleAsync(PostStock command, CancellationToken cancellationToken) =>
        stock.PostAsync(command.Movements, cancellationToken);
}

/// <summary>Takes a movement back through IStockPosting.ReverseAsync.</summary>
public sealed record ReverseStock(int MovementId, string Reason) : ICommand<int>;

internal sealed class ReverseStockHandler(IStockPosting stock) : ICommandHandler<ReverseStock, int>
{
    public Task<int> HandleAsync(ReverseStock command, CancellationToken cancellationToken) =>
        stock.ReverseAsync(command.MovementId, command.Reason, cancellationToken);
}

/// <summary>Uses IEmployees the way HR's hire and leave commands will.</summary>
public sealed record HireEmployee(EmployeeDetails Details) : ICommand<CreatedEmployee>;

public sealed record ChangeEmployee(int EmployeeId, EmployeeDetails Details) : ICommand<Done>;

public sealed record SetEmployeeActive(int EmployeeId, bool Active) : ICommand<Done>;

internal sealed class EmployeeContractHandlers(IEmployees employees)
    : ICommandHandler<HireEmployee, CreatedEmployee>, ICommandHandler<ChangeEmployee, Done>, ICommandHandler<SetEmployeeActive, Done>
{
    public Task<CreatedEmployee> HandleAsync(HireEmployee command, CancellationToken cancellationToken) =>
        employees.CreateAsync(command.Details, cancellationToken);

    public async Task<Done> HandleAsync(ChangeEmployee command, CancellationToken cancellationToken)
    {
        await employees.UpdateAsync(command.EmployeeId, command.Details, cancellationToken);
        return Done.Value;
    }

    public async Task<Done> HandleAsync(SetEmployeeActive command, CancellationToken cancellationToken)
    {
        await (command.Active
            ? employees.ReactivateAsync(command.EmployeeId, cancellationToken)
            : employees.DeactivateAsync(command.EmployeeId, cancellationToken));
        return Done.Value;
    }
}

/// <summary>Makes an employee inactive the way HR will: IAdminAccounts first, then the change.</summary>
public sealed record EmployeeLeaves(int EmployeeId) : ICommand<Done>;

internal sealed class EmployeeLeavesHandler(IAdminAccounts accounts, CoreDbContext core) : ICommandHandler<EmployeeLeaves, Done>
{
    public async Task<Done> HandleAsync(EmployeeLeaves command, CancellationToken cancellationToken)
    {
        await accounts.EnsureEmployeeCanLeaveAsync(command.EmployeeId, cancellationToken);
        await core.Database.ExecuteSqlAsync($"UPDATE core.employee SET is_active = false WHERE employee_id = {command.EmployeeId}", cancellationToken);
        return Done.Value;
    }
}
