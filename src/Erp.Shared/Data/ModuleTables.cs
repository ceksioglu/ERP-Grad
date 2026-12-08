namespace Erp.Shared.Data;

/// <summary>
/// Which tables a module's database context may write. Everything else it maps is read only.
/// </summary>
/// <param name="OwnedSchemas">Schemas the module owns, for example ["engineering", "planning", "production"].</param>
/// <param name="InsertOnly">Owned tables whose rows are final once saved ("schema.table"), such as posted movements.</param>
/// <param name="ReadOnly">Owned tables the module never writes ("schema.table"), such as ones kept up to date by the database.</param>
public sealed record ModuleTables(
    IReadOnlyCollection<string> OwnedSchemas,
    IReadOnlyCollection<string>? InsertOnly = null,
    IReadOnlyCollection<string>? ReadOnly = null);
