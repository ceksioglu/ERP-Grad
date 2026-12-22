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
    /// CORE-7: a posting date (a receipt, shipment, payment, stock count ...) can't be after today: 400
    /// posting_date_in_future. Nor can it be on or before the closed-period date an Admin sets (P-9): that is checked
    /// just before the command commits, against the date in force then, 409 posting_period_closed. Planned and due dates
    /// can be anything; don't check those.
    /// </summary>
    void EnsureNotInFuture(DateOnly postedOn);

    /// <summary>
    /// CORE-6: an item counted in whole units (its unit doesn't allow fractions, such as PIECE, or each unit has its own
    /// serial number) can't have a fractional quantity: 400 fractional_quantity. Other quantities have at most 3 decimals, as they're stored: the
    /// database would round a finer one silently, so it's 400 quantity_too_precise. Either is for the first line that
    /// breaks it. Lines whose item doesn't exist are left to the foreign key.
    /// </summary>
    Task EnsureWholeQuantitiesAsync(IReadOnlyCollection<ItemQuantity> lines, CancellationToken cancellationToken);
}

/// <summary>A quantity of an item, in the item's unit.</summary>
public sealed record ItemQuantity(int ItemId, decimal Quantity);

/// <summary>The advisory lock that puts postings and moves of the closed-period date in order (CORE-7, P-9).</summary>
public static class ClosedPeriodLock
{
    /// <summary>
    /// Every posting takes it shared just before it commits, so postings don't wait for each other. An Admin moving the
    /// closed-period date takes it exclusive: the move waits for postings that are committing, and postings wait for it.
    /// </summary>
    public const string Name = "core.closed period";
}

internal sealed class PostingRules(IUnitOfWork unit, TimeProvider time) : IPostingRules
{
    private const int StoredDecimals = 3; // stock and document lines keep quantities as NUMERIC(12,3)

    private DateOnly? earliestPosted; // in this command, for the closed-period check before it commits

    public void EnsureNotInFuture(DateOnly postedOn)
    {
        if (postedOn > DateOnly.FromDateTime(time.GetLocalNow().DateTime))
        {
            throw new ErpException(SharedErrors.PostingDateInFuture, Day(postedOn));
        }
        if (earliestPosted is null)
        {
            unit.BeforeCommit(EnsureOpenPeriodAsync);
        }
        if (earliestPosted is null || postedOn < earliestPosted)
        {
            earliestPosted = postedOn;
        }
    }

    /// <summary>
    /// CORE-7 (P-9): nothing this command posted is dated on or before the closed-period date. It runs last, so it sees
    /// the date in force as the command commits: the shared lock makes an Admin moving the date wait for this command,
    /// and this command wait for an Admin's move in progress, without postings waiting for each other.
    /// </summary>
    private async Task EnsureOpenPeriodAsync(CancellationToken cancellationToken)
    {
        await using (var share = new NpgsqlCommand("SELECT pg_advisory_xact_lock_shared(hashtext($1))", unit.Connection, unit.Transaction))
        {
            share.Parameters.Add(new NpgsqlParameter { Value = ClosedPeriodLock.Name });
            await share.ExecuteNonQueryAsync(cancellationToken);
        }
        await using var read = new NpgsqlCommand("SELECT max(closed_through) FROM core.closed_period", unit.Connection, unit.Transaction);
        await using var rows = await read.ExecuteReaderAsync(cancellationToken);
        await rows.ReadAsync(cancellationToken); // max() always returns a row, empty before an Admin first closes a period
        if (!await rows.IsDBNullAsync(0, cancellationToken) && rows.GetFieldValue<DateOnly>(0) is var closedThrough && earliestPosted <= closedThrough)
        {
            throw new ErpException(SharedErrors.PostingPeriodClosed, Day(earliestPosted.Value), Day(closedThrough));
        }
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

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
            SELECT i.item_id, i.item_code, i.unit_code, u.allows_fractions AND NOT i.is_serialized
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
