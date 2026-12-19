using DbUp;
using DbUp.Engine;
using Erp.IntegrationTests.Infrastructure;
using Erp.Migrator;
using Npgsql;

namespace Erp.IntegrationTests.Purchasing;

/// <summary>
/// Migration 0006 on a database that already has supplier credit notes: it is built with every script before 0006,
/// given notes on the old schema (where numbers were unique per invoice only), and then upgraded by the real migrator.
/// </summary>
public sealed class CreditNoteNumberUpgradeTests(PostgresServer server)
{
    private const string Migration = "migrations/0006-purchasing-credit-note-numbers-per-supplier.sql";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Rule", "PUR-9")]
    public async Task Migration_0006_upgrades_existing_credit_notes_and_keeps_them_as_they_were()
    {
        await using var database = await OldDatabaseAsync();
        var extra = await database.SecondInvoiceOfSupplier1Async();
        var first = await database.CreditNoteAsync("IAD-1", invoiceId: 1);
        await database.CreditNoteAsync("IAD-2", extra);
        await database.CreditNoteAsync("IAD-1", invoiceId: 2); // another supplier may use the same number
        await database.CreditNoteAsync("IAD-1-R", invoiceId: 1, reverses: first);
        var before = await database.NotesAsync();

        var upgrade = MigrationRunner.Run(database.ConnectionString, seed: true);
        var again = MigrationRunner.Run(database.ConnectionString, seed: true);

        Assert.True(upgrade.Successful, upgrade.Error?.Message);
        Assert.Equal([Migration], upgrade.Scripts.Select(s => s.Name));
        Assert.Empty(again.Scripts);
        Assert.Equal(before, await database.NotesAsync()); // nothing renumbered, moved or dropped
        Assert.Equal(0L, await database.QueryAsync<long>(
            """
            SELECT count(*) FROM purchasing.supplier_credit_note c JOIN purchasing.supplier_invoice i ON i.invoice_id = c.invoice_id
            WHERE c.supplier_id IS DISTINCT FROM i.supplier_id
            """));
        Assert.Equal(["supplier_credit_note_supplier_id_credit_note_no_key"], await database.CreditNoteKeysAsync());
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => database.CreditNoteAsync("IAD-1", extra));
        Assert.Equal("supplier_credit_note_supplier_id_credit_note_no_key", duplicate.ConstraintName);
        var update = await Assert.ThrowsAsync<PostgresException>(() =>
            database.ExecuteAsync("UPDATE purchasing.supplier_credit_note SET reason = 'Changed' WHERE credit_note_id = $1", first));
        Assert.Contains("not allowed", update.MessageText, StringComparison.Ordinal); // the keep trigger is back on
    }

    [Fact]
    [Trait("Rule", "PUR-9")]
    public async Task Migration_0006_stops_and_changes_nothing_while_a_supplier_has_two_notes_with_one_number()
    {
        await using var database = await OldDatabaseAsync();
        var extra = await database.SecondInvoiceOfSupplier1Async();
        var kept = await database.CreditNoteAsync("IAD-7", invoiceId: 1);
        var clash = await database.CreditNoteAsync("IAD-7", extra);
        await database.CreditNoteAsync("IAD-7", invoiceId: 2); // supplier 2: not a clash
        var before = await database.NotesAsync();

        var stopped = MigrationRunner.Run(database.ConnectionString, seed: true);

        Assert.False(stopped.Successful);
        Assert.Equal(Migration, stopped.ErrorScript?.Name);
        var error = Assert.IsType<PostgresException>(stopped.Error);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        Assert.Contains($"supplier T-0001 (id 1), credit note number 'IAD-7': credit notes {kept}, {clash} on invoices FAT-KZY-2026-0101, FAT-KZY-EXTRA",
            error.MessageText, StringComparison.Ordinal);
        Assert.DoesNotContain("id 2)", error.MessageText, StringComparison.Ordinal);
        Assert.Contains("credit-note-numbers-upgrade.md", error.MessageText, StringComparison.Ordinal);
        // Rolled back whole: the notes, the old key and the old columns are as they were, and 0006 isn't recorded.
        Assert.Equal(before, await database.NotesAsync());
        Assert.Equal(["supplier_credit_note_invoice_id_credit_note_no_key"], await database.CreditNoteKeysAsync());
        Assert.Equal(0L, await database.QueryAsync<long>(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'purchasing' AND table_name = 'supplier_credit_note' AND column_name = 'supplier_id'"));
        Assert.Equal(0L, await database.QueryAsync<long>("SELECT count(*) FROM public.schema_versions WHERE scriptname = $1", Migration));

        // Once Accounting has decided the case and the one-off correction from the upgrade notes has run, it goes through.
        await database.ExecuteAsync(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"""
            BEGIN;
            ALTER TABLE purchasing.supplier_credit_note DISABLE TRIGGER keep_supplier_credit_note;
            UPDATE purchasing.supplier_credit_note SET credit_note_no = 'IAD-7A' WHERE credit_note_id = {clash} AND credit_note_no = 'IAD-7';
            ALTER TABLE purchasing.supplier_credit_note ENABLE TRIGGER keep_supplier_credit_note;
            COMMIT;
            """));
        var upgrade = MigrationRunner.Run(database.ConnectionString, seed: true);

        Assert.True(upgrade.Successful, upgrade.Error?.Message);
        Assert.Equal(["IAD-7", "IAD-7A"], await database.QueryListAsync<string>(
            "SELECT credit_note_no FROM purchasing.supplier_credit_note WHERE credit_note_id = ANY($1) ORDER BY credit_note_id", new[] { kept, clash }));
    }

    /// <summary>
    /// A new database built the way the migrator built it before 0006: every script before it, the sample data included,
    /// recorded in the migrator's journal, so the real migrator then runs only 0006.
    /// </summary>
    private async Task<OldDatabase> OldDatabaseAsync()
    {
        var template = await server.CreateDatabaseAsync(); // only for the server's address and credentials
        await server.DropDatabaseAsync(template);
        var connectionString = new NpgsqlConnectionStringBuilder(template) { Database = $"erp_upgrade_{Guid.NewGuid():N}", Pooling = false }.ConnectionString;

        var scripts = MigrationRunner.ScriptNames(seed: true)
            .Where(name => name != Migration)
            .Select((name, index) => new SqlScript(name, Read(name), new SqlScriptOptions { RunGroupOrder = index }));
        EnsureDatabase.For.PostgresqlDatabase(connectionString);
        var built = DeployChanges.To
            .PostgresqlDatabase(connectionString)
            .WithScripts(scripts)
            .WithTransactionPerScript()
            .WithVariablesDisabled()
            .JournalToPostgresqlTable(MigrationRunner.JournalSchema, MigrationRunner.JournalTable)
            .LogToNowhere()
            .Build()
            .PerformUpgrade();
        Assert.True(built.Successful, built.Error?.Message);
        return new OldDatabase(server, connectionString);
    }

    private static string Read(string name)
    {
        using var stream = typeof(MigrationRunner).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private sealed class OldDatabase(PostgresServer server, string connectionString) : IAsyncDisposable
    {
        public string ConnectionString => connectionString;

        /// <summary>A second invoice of supplier 1 (T-0001), on its sample order 1.</summary>
        public Task<int> SecondInvoiceOfSupplier1Async() => QueryAsync<int>(
            """
            INSERT INTO purchasing.supplier_invoice (invoice_no, order_id, supplier_id, currency_code, issued_on, due_on, subtotal_amount, tax_amount, recorded_by)
            SELECT 'FAT-KZY-EXTRA', order_id, supplier_id, currency_code, '2026-11-20', '2026-12-20', 100, 20, created_by
            FROM purchasing.purchase_order WHERE order_id = 1
            RETURNING invoice_id
            """);

        /// <summary>A credit note written straight to the table, as the old backend could record it.</summary>
        public Task<int> CreditNoteAsync(string number, int invoiceId, int? reverses = null) => QueryAsync<int>(
            """
            INSERT INTO purchasing.supplier_credit_note
                (credit_note_no, invoice_id, order_id, issued_on, reason, subtotal_amount, tax_amount, recorded_by, reverses_credit_note_id)
            SELECT $1, invoice_id, order_id, '2026-11-25', 'Returned goods', 10, 2, recorded_by, $3
            FROM purchasing.supplier_invoice WHERE invoice_id = $2
            RETURNING credit_note_id
            """, number, invoiceId, reverses.HasValue ? reverses.Value : DBNull.Value);

        /// <summary>Every credit note as text, to show that the migration kept each one as it was.</summary>
        public Task<string> NotesAsync() => QueryAsync<string>(
            """
            SELECT coalesce(string_agg(concat_ws('|', credit_note_id, credit_note_no, invoice_id, order_id, issued_on, reason,
                subtotal_amount, tax_amount, recorded_by, reverses_credit_note_id), '; ' ORDER BY credit_note_id), '')
            FROM purchasing.supplier_credit_note
            """);

        /// <summary>The unique keys on supplier_credit_note that include credit_note_no.</summary>
        public Task<List<string>> CreditNoteKeysAsync() => QueryListAsync<string>(
            """
            SELECT conname::TEXT FROM pg_constraint
            WHERE conrelid = 'purchasing.supplier_credit_note'::regclass AND contype = 'u' AND pg_get_constraintdef(oid) LIKE '%credit_note_no%'
            ORDER BY conname
            """);

        public async Task<T> QueryAsync<T>(string sql, params object[] parameters) => (await QueryListAsync<T>(sql, parameters)).Single();

        public async Task<List<T>> QueryListAsync<T>(string sql, params object[] parameters)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(Cancel);
            await using var command = new NpgsqlCommand(sql, connection);
            foreach (var parameter in parameters)
            {
                command.Parameters.Add(new NpgsqlParameter { Value = parameter });
            }
            var values = new List<T>();
            await using var reader = await command.ExecuteReaderAsync(Cancel);
            while (await reader.ReadAsync(Cancel))
            {
                values.Add(reader.GetFieldValue<T>(0));
            }
            return values;
        }

        public async Task ExecuteAsync(string sql, params object[] parameters)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(Cancel);
            await using var command = new NpgsqlCommand(sql, connection);
            foreach (var parameter in parameters)
            {
                command.Parameters.Add(new NpgsqlParameter { Value = parameter });
            }
            await command.ExecuteNonQueryAsync(Cancel);
        }

        public async ValueTask DisposeAsync() => await server.DropDatabaseAsync(connectionString);
    }
}
