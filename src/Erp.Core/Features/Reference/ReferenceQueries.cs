using Erp.Core.Data;
using Erp.Shared.Resources;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Reference;

/// <summary>A unit of measure.</summary>
/// <param name="UnitCode">Its code, such as PIECE.</param>
/// <param name="UnitLabel">Its name, in the caller's language.</param>
/// <param name="AllowsFractions">False for units counted whole, such as PIECE: their quantities can't have fractions (CORE-6).</param>
public sealed record UnitDetails(string UnitCode, string UnitLabel, bool AllowsFractions);

/// <summary>An item category.</summary>
/// <param name="CategoryCode">Its code, such as RAW_MATERIAL.</param>
/// <param name="CategoryLabel">Its name, in the caller's language.</param>
public sealed record CategoryDetails(string CategoryCode, string CategoryLabel);

/// <summary>Reference lists, changed only by migrations.</summary>
public sealed class ReferenceQueries(CoreDbContext core)
{
    public async Task<IReadOnlyList<UnitDetails>> UnitsAsync(CancellationToken cancellationToken) =>
        [.. (await core.UnitOfMeasures.AsNoTracking().OrderBy(unit => unit.UnitCode).ToListAsync(cancellationToken))
            .Select(unit => new UnitDetails(unit.UnitCode, Labels.Unit(unit.UnitCode), unit.AllowsFractions))];

    public async Task<IReadOnlyList<CategoryDetails>> CategoriesAsync(CancellationToken cancellationToken) =>
        [.. (await core.ItemCategories.AsNoTracking().OrderBy(category => category.CategoryCode).ToListAsync(cancellationToken))
            .Select(category => new CategoryDetails(category.CategoryCode, Labels.Category(category.CategoryCode)))];
}
