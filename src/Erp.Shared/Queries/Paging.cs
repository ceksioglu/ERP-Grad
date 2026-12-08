using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Erp.Shared.Queries;

/// <summary>
/// <c>?page=1&amp;pageSize=50</c> on a list endpoint. Take it with <c>[FromQuery] PageRequest paging</c>;
/// out-of-range values are a 400.
/// </summary>
public sealed class PageRequest
{
    /// <summary>Which page, from 1.</summary>
    [FromQuery(Name = "page")]
    [Range(1, 100_000)]
    public int Page { get; init; } = 1;

    /// <summary>Rows per page, at most 200.</summary>
    [FromQuery(Name = "pageSize")]
    [Range(1, 200)]
    public int PageSize { get; init; } = 50;
}

/// <summary>One page of a list, and how many rows the whole list has.</summary>
public sealed record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public static class Paging
{
    /// <summary>Counts the rows, then reads the requested page. Order the query first, so pages don't overlap.</summary>
    public static async Task<Paged<T>> ToPageAsync<T>(this IQueryable<T> query, PageRequest request, CancellationToken cancellationToken)
    {
        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).ToListAsync(cancellationToken);
        return new Paged<T>(items, request.Page, request.PageSize, total);
    }
}
