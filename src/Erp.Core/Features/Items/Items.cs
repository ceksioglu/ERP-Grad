using System.ComponentModel.DataAnnotations;
using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Resources;
using Erp.Shared.Validation;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Items;

/// <summary>An item: a material, part or product.</summary>
/// <param name="ItemId">The item's id.</param>
/// <param name="ItemCode">Its code, such as HM-0001.</param>
/// <param name="ItemName">Its name.</param>
/// <param name="Description">More about it.</param>
/// <param name="CategoryCode">RAW_MATERIAL, SEMI_FINISHED, COMPONENT, CONSUMABLE or FINISHED_GOOD.</param>
/// <param name="CategoryLabel">The category, in the caller's language.</param>
/// <param name="UnitCode">The unit it's counted in, such as PIECE or KG.</param>
/// <param name="UnitLabel">The unit, in the caller's language.</param>
/// <param name="IsPurchasable">Bought from suppliers.</param>
/// <param name="IsManufacturable">Made in production.</param>
/// <param name="IsConsumable">Used up in production.</param>
/// <param name="IsSellable">Sold to customers; then it has a list price.</param>
/// <param name="IsSerialized">Each unit has its own serial number.</param>
/// <param name="StandardCost">Cost of one unit.</param>
/// <param name="ListPrice">Selling price of one unit.</param>
/// <param name="ReorderLevel">Buy or make more below this stock.</param>
/// <param name="LeadTimeDays">Days to get more.</param>
/// <param name="IsActive">False once retired.</param>
public sealed record ItemDetails(
    int ItemId, string ItemCode, string ItemName, string? Description, string CategoryCode, string CategoryLabel, string UnitCode, string UnitLabel,
    bool IsPurchasable, bool IsManufacturable, bool IsConsumable, bool IsSellable, bool IsSerialized,
    decimal? StandardCost, decimal? ListPrice, decimal? ReorderLevel, int? LeadTimeDays, bool IsActive);

/// <param name="ItemCode">A unique code, such as HM-0001.</param>
/// <param name="ItemName">Its name.</param>
/// <param name="Description">More about it.</param>
/// <param name="CategoryCode">RAW_MATERIAL, SEMI_FINISHED, COMPONENT, CONSUMABLE or FINISHED_GOOD (GET /api/item-categories).</param>
/// <param name="UnitCode">The unit it's counted in (GET /api/units). It can't change once the item is used anywhere (CORE-5).</param>
/// <param name="IsPurchasable">Bought from suppliers.</param>
/// <param name="IsManufacturable">Made in production.</param>
/// <param name="IsConsumable">Used up in production.</param>
/// <param name="IsSellable">Sold to customers; needs a list price. At least one of the four must be true (CORE-1).</param>
/// <param name="IsSerialized">
/// Each unit has its own serial number, given when production receives it. Then it isn't purchasable, and this can't
/// change once the item is used anywhere (CORE-11).
/// </param>
/// <param name="StandardCost">Cost of one unit, 0 or more.</param>
/// <param name="ListPrice">Selling price of one unit, 0 or more.</param>
/// <param name="ReorderLevel">Buy or make more below this stock, 0 or more.</param>
/// <param name="LeadTimeDays">Days to get more, 0 or more.</param>
public sealed record ItemRequest(
    [Required, StringLength(20)] string? ItemCode,
    [Required, StringLength(150)] string? ItemName,
    string? Description,
    [Required, StringLength(20)] string? CategoryCode,
    [Required, StringLength(10)] string? UnitCode,
    bool IsPurchasable,
    bool IsManufacturable,
    bool IsConsumable,
    bool IsSellable,
    bool IsSerialized,
    [Range(0d, 9_999_999_999d)] decimal? StandardCost,
    [Range(0d, 9_999_999_999d)] decimal? ListPrice,
    [Range(0d, 999_999_999d)] decimal? ReorderLevel,
    [Range(0, 3650)] int? LeadTimeDays)
{
    internal void ApplyTo(Item item)
    {
        item.ItemCode = ItemCode!;
        item.ItemName = ItemName!;
        item.Description = Input.OrNull(Description);
        item.CategoryCode = CategoryCode!;
        item.UnitCode = UnitCode!;
        item.IsPurchasable = IsPurchasable;
        item.IsManufacturable = IsManufacturable;
        item.IsConsumable = IsConsumable;
        item.IsSellable = IsSellable;
        item.IsSerialized = IsSerialized;
        item.StandardCost = StandardCost;
        item.ListPrice = ListPrice;
        item.ReorderLevel = ReorderLevel;
        item.LeadTimeDays = LeadTimeDays;
    }
}

public sealed record CreateItem(ItemRequest Item) : ICreateCommand<ItemDetails>;

/// <summary>Changes an item. Its unit (CORE-5) and whether it has serial numbers (CORE-11) can't change once anything refers to it.</summary>
public sealed record UpdateItem(int ItemId, ItemRequest Item) : ICommand<ItemDetails>;

public sealed record SetItemActive(int ItemId, bool Active) : ICommand<ItemDetails>;

internal sealed class ItemHandlers(CoreDbContext core, ItemQueries queries)
    : ICommandHandler<CreateItem, ItemDetails>, ICommandHandler<UpdateItem, ItemDetails>, ICommandHandler<SetItemActive, ItemDetails>
{
    /// <summary>A column that points at core.item, found in the database catalogue.</summary>
    private sealed record Pointer(string Table, string Column);

    public async Task<ItemDetails> HandleAsync(CreateItem command, CancellationToken cancellationToken)
    {
        var item = new Item { IsActive = true };
        command.Item.ApplyTo(item);
        core.Items.Add(item);
        await core.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(item.ItemId, cancellationToken);
    }

    public async Task<ItemDetails> HandleAsync(UpdateItem command, CancellationToken cancellationToken)
    {
        var item = await LockAsync(command.ItemId, blockNewReferences: true, cancellationToken);
        var unitChanges = command.Item.UnitCode != item.UnitCode;
        var serialChanges = command.Item.IsSerialized != item.IsSerialized;
        if ((unitChanges || serialChanges) && await IsUsedAsync(item.ItemId, cancellationToken))
        {
            throw unitChanges
                ? new ErpException(CoreErrors.ItemUnitInUse, item.ItemCode, item.UnitCode)
                : new ErpException(CoreErrors.ItemSerializedInUse, item.ItemCode);
        }
        command.Item.ApplyTo(item);
        await core.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(item.ItemId, cancellationToken);
    }

    public async Task<ItemDetails> HandleAsync(SetItemActive command, CancellationToken cancellationToken)
    {
        var item = await LockAsync(command.ItemId, blockNewReferences: false, cancellationToken);
        item.IsActive = command.Active;
        await core.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(item.ItemId, cancellationToken);
    }

    /// <summary>
    /// Loads the item for changing and locks it until the command ends. With <paramref name="blockNewReferences"/>,
    /// FOR UPDATE: a row that starts to refer to the item meanwhile (its foreign key check) waits for this command.
    /// </summary>
    private async Task<Item> LockAsync(int itemId, bool blockNewReferences, CancellationToken cancellationToken) =>
        (blockNewReferences
            ? await core.Items.FromSql($"SELECT * FROM core.item WHERE item_id = {itemId} FOR UPDATE").ToListAsync(cancellationToken)
            : await core.Items.FromSql($"SELECT * FROM core.item WHERE item_id = {itemId} FOR NO KEY UPDATE").ToListAsync(cancellationToken))
        .SingleOrDefault()
        ?? throw new ErpException(CoreErrors.ItemNotFound, itemId);

    /// <summary>
    /// CORE-5, CORE-11: whether any row anywhere refers to the item (stock, order lines, BOMs, ...). The tables come from the
    /// foreign keys to core.item, so a table added later is covered without a change here.
    /// </summary>
    private async Task<bool> IsUsedAsync(int itemId, CancellationToken cancellationToken)
    {
        var pointers = await core.Database.SqlQuery<Pointer>(
                $"""
                SELECT quote_ident(n.nspname) || '.' || quote_ident(t.relname) AS "Table", quote_ident(a.attname) AS "Column"
                FROM pg_constraint c
                JOIN pg_class t ON t.oid = c.conrelid
                JOIN pg_namespace n ON n.oid = t.relnamespace
                CROSS JOIN LATERAL unnest(c.conkey, c.confkey) AS k(local, remote)
                JOIN pg_attribute r ON r.attrelid = c.confrelid AND r.attnum = k.remote AND r.attname = 'item_id'
                JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k.local
                WHERE c.contype = 'f' AND c.confrelid = 'core.item'::regclass
                """)
            .ToListAsync(cancellationToken);
        if (pointers.Count == 0)
        {
            return false;
        }
        // Names come from the catalogue, quoted by quote_ident; the item id is a parameter.
        var sql = "SELECT (" + string.Join(" OR ", pointers.Select(pointer => "EXISTS (SELECT 1 FROM " + pointer.Table + " WHERE " + pointer.Column + " = {0})")) + ") AS \"Value\"";
        return await core.Database.SqlQueryRaw<bool>(sql, itemId).SingleAsync(cancellationToken);
    }
}

/// <summary>Reads items.</summary>
public sealed class ItemQueries(CoreDbContext core)
{
    /// <summary>
    /// Items by code; <paramref name="search"/> matches part of the code or name, ignoring case. With
    /// <paramref name="manufacturableOnly"/>, only the ones the company makes.
    /// </summary>
    public async Task<Paged<ItemDetails>> ListAsync(
        string? search, string? categoryCode, bool includeInactive, bool manufacturableOnly, PageRequest paging, CancellationToken cancellationToken)
    {
        var pattern = Search.Contains(search);
        var page = await core.Items.AsNoTracking()
            .Where(item => (includeInactive || item.IsActive)
                           && (categoryCode == null || item.CategoryCode == categoryCode)
                           && (!manufacturableOnly || item.IsManufacturable)
                           && (pattern == null || EF.Functions.ILike(item.ItemName, pattern, Search.Escape) || EF.Functions.ILike(item.ItemCode, pattern, Search.Escape)))
            .OrderBy(item => item.ItemCode)
            .ToPageAsync(paging, cancellationToken);
        return new Paged<ItemDetails>([.. page.Items.Select(Details)], page.Page, page.PageSize, page.Total);
    }

    /// <summary>One item, or 404 item_not_found.</summary>
    public async Task<ItemDetails> GetAsync(int itemId, CancellationToken cancellationToken) =>
        Details(await core.Items.AsNoTracking().SingleOrDefaultAsync(item => item.ItemId == itemId, cancellationToken)
                ?? throw new ErpException(CoreErrors.ItemNotFound, itemId));

    private static ItemDetails Details(Item item) => new(
        item.ItemId, item.ItemCode, item.ItemName, item.Description, item.CategoryCode, Labels.Category(item.CategoryCode), item.UnitCode, Labels.Unit(item.UnitCode),
        item.IsPurchasable, item.IsManufacturable, item.IsConsumable, item.IsSellable, item.IsSerialized,
        item.StandardCost, item.ListPrice, item.ReorderLevel, item.LeadTimeDays, item.IsActive);
}
