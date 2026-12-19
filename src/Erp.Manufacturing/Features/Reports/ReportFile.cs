using System.Data.Common;
using System.Globalization;
using Erp.Manufacturing.Data;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Erp.Manufacturing.Features.Reports;

/// <summary>
/// A report in database/reports/p2m, embedded in this module. psql runs the file; the API runs the same query, which is
/// everything before its <c>\bind</c> line, with the same arguments ($1, $2, …, all text, empty for "no filter"), and
/// pages it in the order of its row_no column. So the report in the API and the one from psql can't disagree.
/// </summary>
internal sealed class ReportFile(string fileName)
{
    private readonly Lazy<string> query = new(() => Load(fileName));

    /// <summary>Counts the report's rows, then reads the requested page with <paramref name="read"/>.</summary>
    public async Task<Paged<T>> PageAsync<T>(
        ManufacturingDbContext db, IReadOnlyList<string> arguments, PageRequest paging, Func<DbDataReader, T> read, CancellationToken cancellationToken)
    {
        // The query stays as written; the paging goes around it. Its own ORDER BY only serves psql.
        var report = $"(\n{query.Value}\n) AS report";
        var limit = arguments.Count + 1;
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var count = Command(db, $"SELECT count(*) FROM {report}", arguments);
            var total = Convert.ToInt32(await count.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);

            await using var page = Command(db, $"SELECT * FROM {report} ORDER BY row_no LIMIT ${limit} OFFSET ${limit + 1}", arguments);
            page.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = paging.PageSize });
            page.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (paging.Page - 1) * paging.PageSize });
            var rows = new List<T>();
            await using var reader = await page.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(read(reader));
            }
            return new Paged<T>(rows, paging.Page, paging.PageSize, total);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>A command on the context's connection, in its transaction if a command is running, with the arguments as $1, $2, ….</summary>
    private static NpgsqlCommand Command(ManufacturingDbContext db, string sql, IReadOnlyList<string> arguments)
    {
        var command = new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection());
        if (db.Database.CurrentTransaction?.GetDbTransaction() is NpgsqlTransaction transaction)
        {
            command.Transaction = transaction;
        }
        foreach (var argument in arguments)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = argument });
        }
        return command;
    }

    private static string Load(string fileName)
    {
        using var stream = typeof(ReportFile).Assembly.GetManifestResourceStream($"Erp.Manufacturing.Reports.{fileName}")
            ?? throw new InvalidOperationException($"The report {fileName} isn't embedded in Erp.Manufacturing.");
        using var file = new StreamReader(stream);
        var text = file.ReadToEnd().ReplaceLineEndings("\n");
        var bind = text.IndexOf("\n\\bind ", StringComparison.Ordinal);
        if (bind < 0)
        {
            throw new InvalidOperationException($"The report {fileName} has no \\bind line, so its query has no end.");
        }
        return text[..bind].TrimEnd().TrimEnd(';');
    }
}

/// <summary>A report's arguments as psql passes them: text, empty for "no filter".</summary>
internal static class ReportArguments
{
    public static string Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    public static string Id(int? id) => id?.ToString(CultureInfo.InvariantCulture) ?? "";

    public static string Text(string? text) => text ?? "";
}

/// <summary>Reads a report row's columns by name, as the SQL file calls them.</summary>
internal static class ReportColumns
{
    public static T Get<T>(this DbDataReader reader, string column) => reader.GetFieldValue<T>(reader.GetOrdinal(column));

    public static T? GetOrNull<T>(this DbDataReader reader, string column) where T : class
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<T>(ordinal);
    }

    public static T? GetValueOrNull<T>(this DbDataReader reader, string column) where T : struct
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<T>(ordinal);
    }
}
