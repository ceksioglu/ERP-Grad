using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Erp.Shared.Errors;

/// <summary>
/// Turns a database constraint violation into an <see cref="ErpError"/> (backend-rules.md rule 6).
/// Each module adds its own entries with <see cref="ErrorServices.AddConstraintErrors"/>.
/// Keys are "schema.constraint_name", because PostgreSQL only keeps names unique per table:
/// sales and purchasing both have a paid_within_total. A key without a schema matches a name raised by
/// a database function, which reports no schema (posted_records_are_final).
/// </summary>
public sealed class ErrorCatalogue
{
    private readonly Dictionary<string, ErpError> errors = new(StringComparer.Ordinal);

    public ErrorCatalogue(IEnumerable<ConstraintErrors> modules)
    {
        var list = modules.ToList();
        foreach (var (constraint, error) in list.SelectMany(module => module.Entries))
        {
            if (!errors.TryAdd(constraint, error))
            {
                throw new InvalidOperationException($"Constraint {constraint} is mapped twice in the error catalogue.");
            }
        }
        Unmapped = [.. list.SelectMany(module => module.Unmapped ?? [])];
    }

    /// <summary>Every mapped constraint, for the test that checks the catalogue covers the schema.</summary>
    public IReadOnlyCollection<string> Constraints => errors.Keys;

    /// <summary>Constraints deliberately left out, because a request can't break them. They get a generic error.</summary>
    public IReadOnlyCollection<string> Unmapped { get; }

    /// <summary>The error for a constraint violation, or null if it isn't one or isn't mapped.</summary>
    public ErpError? Find(PostgresException exception)
    {
        if (exception.ConstraintName is not { } constraint)
        {
            return null;
        }
        return errors.GetValueOrDefault($"{exception.SchemaName}.{constraint}") ?? errors.GetValueOrDefault(constraint);
    }
}

/// <summary>One module's constraint entries. Register with <see cref="ErrorServices.AddConstraintErrors"/>.</summary>
/// <param name="Entries">"schema.constraint_name" to the error a request that breaks it gets.</param>
/// <param name="Unmapped">"schema.constraint_name" of constraints a request can't break, such as ones only the database writes.</param>
public sealed record ConstraintErrors(IReadOnlyDictionary<string, ErpError> Entries, IReadOnlyCollection<string>? Unmapped = null);

public static class ErrorServices
{
    /// <summary>Adds a module's constraint entries to the shared error catalogue.</summary>
    public static IServiceCollection AddConstraintErrors(this IServiceCollection services, ConstraintErrors errors)
    {
        services.AddSingleton(errors);
        services.TryAddSingleton<ErrorCatalogue>();
        return services;
    }
}
