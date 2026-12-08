using System.ComponentModel.DataAnnotations;
using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Core.Features.MasterData;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Validation;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Suppliers;

/// <summary>A supplier.</summary>
/// <param name="SupplierId">The supplier's id.</param>
/// <param name="SupplierCode">The number the backend gave it, such as T-0007.</param>
/// <param name="SupplierName">The company's name.</param>
/// <param name="TaxOffice">The tax office.</param>
/// <param name="TaxNumber">The company's VKN (10 digits).</param>
/// <param name="ContactPerson">Who to talk to.</param>
/// <param name="Email">Email address.</param>
/// <param name="Phone">Phone number.</param>
/// <param name="Address">Street address.</param>
/// <param name="City">City.</param>
/// <param name="PaymentTermsDays">Days to pay its invoices.</param>
/// <param name="IsActive">False once retired: new orders can't use it (CORE-3).</param>
public sealed record SupplierDetails(
    int SupplierId, string SupplierCode, string SupplierName, string? TaxOffice, string? TaxNumber, string? ContactPerson,
    string? Email, string? Phone, string? Address, string? City, int? PaymentTermsDays, bool IsActive);

/// <param name="SupplierName">The company's name.</param>
/// <param name="TaxOffice">The tax office.</param>
/// <param name="TaxNumber">The company's VKN (10 digits). Checked when it's new or changed.</param>
/// <param name="ContactPerson">Who to talk to.</param>
/// <param name="Email">Email address.</param>
/// <param name="Phone">Phone number.</param>
/// <param name="Address">Street address.</param>
/// <param name="City">City.</param>
/// <param name="PaymentTermsDays">Days to pay its invoices, 0 or more.</param>
public sealed record SupplierRequest(
    [Required, StringLength(150)] string? SupplierName,
    [StringLength(60)] string? TaxOffice,
    [StringLength(20)] string? TaxNumber, // trimmed, then checked exactly by TaxNumbers
    [StringLength(100)] string? ContactPerson,
    [OptionalEmail, StringLength(120)] string? Email,
    [StringLength(20)] string? Phone,
    [StringLength(250)] string? Address,
    [StringLength(50)] string? City,
    [Range(0, 3650)] int? PaymentTermsDays)
{
    internal void ApplyTo(Supplier supplier)
    {
        supplier.SupplierName = SupplierName!;
        supplier.TaxOffice = Input.OrNull(TaxOffice);
        supplier.TaxNumber = TaxNumbers.Clean(TaxNumber);
        supplier.ContactPerson = Input.OrNull(ContactPerson);
        supplier.Email = Input.OrNull(Email);
        supplier.Phone = Input.OrNull(Phone);
        supplier.Address = Input.OrNull(Address);
        supplier.City = Input.OrNull(City);
        supplier.PaymentTermsDays = PaymentTermsDays;
    }
}

/// <summary>Adds a supplier, numbered T-0001, T-0002, ...</summary>
public sealed record CreateSupplier(SupplierRequest Supplier) : ICreateCommand<SupplierDetails>;

public sealed record UpdateSupplier(int SupplierId, SupplierRequest Supplier) : ICommand<SupplierDetails>;

public sealed record SetSupplierActive(int SupplierId, bool Active) : ICommand<SupplierDetails>;

internal sealed class SupplierHandlers(CoreDbContext core, SupplierQueries queries)
    : ICommandHandler<CreateSupplier, SupplierDetails>, ICommandHandler<UpdateSupplier, SupplierDetails>, ICommandHandler<SetSupplierActive, SupplierDetails>
{
    public async Task<SupplierDetails> HandleAsync(CreateSupplier command, CancellationToken cancellationToken)
    {
        TaxNumbers.Ensure(TaxNumbers.Clean(command.Supplier.TaxNumber), person: false);
        var supplier = new Supplier { SupplierCode = await core.NextNumberAsync(NumberSeries.Supplier, cancellationToken), IsActive = true };
        command.Supplier.ApplyTo(supplier);
        core.Suppliers.Add(supplier);
        await core.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(supplier.SupplierId, cancellationToken);
    }

    public async Task<SupplierDetails> HandleAsync(UpdateSupplier command, CancellationToken cancellationToken)
    {
        var supplier = await LockAsync(command.SupplierId, cancellationToken);
        var number = TaxNumbers.Clean(command.Supplier.TaxNumber);
        if (number != supplier.TaxNumber)
        {
            TaxNumbers.Ensure(number, person: false); // an old number that stays as it was isn't checked again
        }
        command.Supplier.ApplyTo(supplier);
        await core.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(supplier.SupplierId, cancellationToken);
    }

    public async Task<SupplierDetails> HandleAsync(SetSupplierActive command, CancellationToken cancellationToken)
    {
        var supplier = await LockAsync(command.SupplierId, cancellationToken);
        supplier.IsActive = command.Active;
        await core.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(supplier.SupplierId, cancellationToken);
    }

    private async Task<Supplier> LockAsync(int supplierId, CancellationToken cancellationToken) =>
        (await core.Suppliers.FromSql($"SELECT * FROM core.supplier WHERE supplier_id = {supplierId} FOR NO KEY UPDATE").ToListAsync(cancellationToken)).SingleOrDefault()
        ?? throw new ErpException(CoreErrors.SupplierNotFound, supplierId);
}

/// <summary>Reads suppliers.</summary>
public sealed class SupplierQueries(CoreDbContext core)
{
    /// <summary>Suppliers by code; <paramref name="search"/> matches part of the code or name, ignoring case.</summary>
    public async Task<Paged<SupplierDetails>> ListAsync(string? search, bool includeInactive, PageRequest paging, CancellationToken cancellationToken)
    {
        var pattern = Search.Contains(search);
        var page = await core.Suppliers.AsNoTracking()
            .Where(supplier => (includeInactive || supplier.IsActive)
                               && (pattern == null || EF.Functions.ILike(supplier.SupplierName, pattern, Search.Escape) || EF.Functions.ILike(supplier.SupplierCode, pattern, Search.Escape)))
            .OrderBy(supplier => supplier.SupplierCode)
            .ToPageAsync(paging, cancellationToken);
        return new Paged<SupplierDetails>([.. page.Items.Select(Details)], page.Page, page.PageSize, page.Total);
    }

    /// <summary>One supplier, or 404 supplier_not_found.</summary>
    public async Task<SupplierDetails> GetAsync(int supplierId, CancellationToken cancellationToken) =>
        Details(await core.Suppliers.AsNoTracking().SingleOrDefaultAsync(supplier => supplier.SupplierId == supplierId, cancellationToken)
                ?? throw new ErpException(CoreErrors.SupplierNotFound, supplierId));

    private static SupplierDetails Details(Supplier supplier) => new(
        supplier.SupplierId, supplier.SupplierCode, supplier.SupplierName, supplier.TaxOffice, supplier.TaxNumber, supplier.ContactPerson,
        supplier.Email, supplier.Phone, supplier.Address, supplier.City, supplier.PaymentTermsDays, supplier.IsActive);
}
