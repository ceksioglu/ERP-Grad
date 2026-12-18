using System.Data;
using System.Globalization;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Npgsql;

namespace Erp.Shared.Rules;

/// <summary>
/// Checks every cycle makes on what it posts, the same way and with the same error codes. IStockPosting runs both
/// on every movement; call them yourself for document lines and dates that have no stock movement (order lines,
/// payments, ...).
/// </summary>
public interface IPostingRules
{
    /// <summary>
    /// CORE-7: a posting date (a receipt, shipment, payment, stock count ...) can't be after today. Planned and due
    /// dates can; don't check those. 400 posting_date_in_future.
    /// </summary>
    void EnsureNotInFuture(DateOnly postedOn);

    /// <summary>
    /// CORE-6: an item counted in whole units (its unit doesn't allow fractions, such as PIECE) can't have a
    /// fractional quantity: 400 fractional_quantity. Other quantities have at most 3 decimals, as they're stored: the
    /// database would round a finer one silently, so it's 400 quantity_too_precise. Either is for the first line that
    /// breaks it. Lines whose item doesn't exist are left to the foreign key.
    /// </summary>
    Task EnsureWholeQuantitiesAsync(IReadOnlyCollection<ItemQuantity> lines, CancellationToken cancellationToken);
}

/// <summary>A quantity of an item, in the item's unit.</summary>
public sealed record ItemQuantity(int ItemId, decimal Quantity);

internal sealed class PostingRules(IUnitOfWork unit, TimeProvider time) : IPostingRules
{
    private const int StoredDecimals = 3; // stock and document lines keep quantities as NUMERIC(12,3)

    public void EnsureNotInFuture(DateOnly postedOn)
    {
        if (postedOn > DateOnly.FromDateTime(time.GetLocalNow().DateTime))
        {
            throw new ErpException(SharedErrors.PostingDateInFuture, postedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
    }

    public async Task EnsureWholeQuantitiesAsync(IReadOnlyCollection<ItemQuantity> lines, CancellationToken cancellationToken)
    {
        var fractional = lines.Where(line => line.Quantity != decimal.Truncate(line.Quantity)).ToList();
        if (fractional.Count == 0)
        {
            return;
        }
        if (unit.Connection.State != ConnectionState.Open)
        {
            await unit.Connection.OpenAsync(cancellationToken);
        }
        var itemIds = fractional.Select(line => line.ItemId).Distinct().ToArray();
        if (unit.Transaction is not null)
        {
            // Wait for any unit change in progress (it holds the item FOR UPDATE), so the read below sees its result.
            // A separate statement: a lock inside the read would re-check the join against the old unit.
            await using var lockItems = new NpgsqlCommand("SELECT 1 FROM core.item WHERE item_id = ANY ($1) FOR KEY SHARE", unit.Connection, unit.Transaction);
            lockItems.Parameters.Add(new NpgsqlParameter { Value = itemIds });
            await lockItems.ExecuteNonQueryAsync(cancellationToken);
        }
        await using var command = new NpgsqlCommand(
            """
            SELECT i.item_id, i.item_code, i.unit_code, u.allows_fractions
            FROM core.item i JOIN core.unit_of_measure u ON u.unit_code = i.unit_code
            WHERE i.item_id = ANY ($1)
            """,
            unit.Connection, unit.Transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = itemIds });
        var items = new Dictionary<int, (string Code, string Unit, bool AllowsFractions)>();
        await using (var rows = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await rows.ReadAsync(cancellationToken))
            {
                items[rows.GetInt32(0)] = (rows.GetString(1), rows.GetString(2), rows.GetBoolean(3));
            }
        }
        foreach (var line in fractional.Where(line => items.ContainsKey(line.ItemId)))
        {
            var (code, unitCode, allowsFractions) = items[line.ItemId];
            if (!allowsFractions)
            {
                throw new ErpException(SharedErrors.FractionalQuantity, code, unitCode, line.Quantity.ToString(CultureInfo.InvariantCulture));
            }
            if (line.Quantity != decimal.Round(line.Quantity, StoredDecimals))
            {
                throw new ErpException(SharedErrors.QuantityTooPrecise, code, StoredDecimals, line.Quantity.ToString(CultureInfo.InvariantCulture));
            }
        }
    }
}
