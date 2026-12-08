using System.ComponentModel.DataAnnotations;
using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Core.Features.MasterData;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Resources;
using Erp.Shared.Validation;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Customers;

/// <summary>A customer.</summary>
/// <param name="CustomerId">The customer's id.</param>
/// <param name="CustomerCode">The number the backend gave it, such as M-0007.</param>
/// <param name="CustomerName">The person's or company's name.</param>
/// <param name="CustomerType">INDIVIDUAL or CORPORATE.</param>
/// <param name="CustomerTypeLabel">The type, in the caller's language.</param>
/// <param name="TaxOffice">The tax office.</param>
/// <param name="TaxNumber">A TC kimlik no (11 digits) for a person, a VKN (10 digits) for a company.</param>
/// <param name="ContactPerson">Who to talk to.</param>
/// <param name="Email">Email address.</param>
/// <param name="Phone">Phone number.</param>
/// <param name="Address">Street address.</param>
/// <param name="City">City.</param>
/// <param name="CreatedOn">When it was added.</param>
/// <param name="IsActive">False once retired: new orders can't use it (CORE-3).</param>
public sealed record CustomerDetails(
    int CustomerId, string CustomerCode, string CustomerName, string CustomerType, string CustomerTypeLabel,
    string? TaxOffice, string? TaxNumber, string? ContactPerson, string? Email, string? Phone, string? Address, string? City,
    DateOnly CreatedOn, bool IsActive);

/// <param name="CustomerName">The person's or company's name.</param>
/// <param name="CustomerType">INDIVIDUAL or CORPORATE.</param>
/// <param name="TaxOffice">The tax office.</param>
/// <param name="TaxNumber">A TC kimlik no (11 digits) for a person, a VKN (10 digits) for a company. Checked when it's new or changed.</param>
/// <param name="ContactPerson">Who to talk to.</param>
/// <param name="Email">Email address.</param>
/// <param name="Phone">Phone number.</param>
/// <param name="Address">Street address.</param>
/// <param name="City">City.</param>
public sealed record CustomerRequest(
    [Required, StringLength(150)] string? CustomerName,
    [Required, AllowedValues("INDIVIDUAL", "CORPORATE")] string? CustomerType,
    [StringLength(60)] string? TaxOffice,
    [StringLength(20)] string? TaxNumber, // trimmed, then checked exactly by TaxNumbers
    [StringLength(100)] string? ContactPerson,
    [OptionalEmail, StringLength(120)] string? Email,
    [StringLength(20)] string? Phone,
    [StringLength(250)] string? Address,
    [StringLength(50)] string? City)
{
    internal void ApplyTo(Customer customer)
    {
        customer.CustomerName = CustomerName!;
        customer.CustomerType = CustomerType!;
        customer.TaxOffice = Input.OrNull(TaxOffice);
        customer.TaxNumber = TaxNumbers.Clean(TaxNumber);
        customer.ContactPerson = Input.OrNull(ContactPerson);
        customer.Email = Input.OrNull(Email);
        customer.Phone = Input.OrNull(Phone);
        customer.Address = Input.OrNull(Address);
        customer.City = Input.OrNull(City);
    }
}

/// <summary>Adds a customer, numbered M-0001, M-0002, ...</summary>
public sealed record CreateCustomer(CustomerRequest Customer) : ICreateCommand<CustomerDetails>;

public sealed record UpdateCustomer(int CustomerId, CustomerRequest Customer) : ICommand<CustomerDetails>;

public sealed record SetCustomerActive(int CustomerId, bool Active) : ICommand<CustomerDetails>;

internal sealed class CustomerHandlers(CoreDbContext core, CustomerQueries queries)
    : ICommandHandler<CreateCustomer, CustomerDetails>, ICommandHandler<UpdateCustomer, CustomerDetails>, ICommandHandler<SetCustomerActive, CustomerDetails>
{
    public async Task<CustomerDetails> HandleAsync(CreateCustomer command, CancellationToken cancellationToken)
    {
        TaxNumbers.Ensure(TaxNumbers.Clean(command.Customer.TaxNumber), command.Customer.CustomerType == "INDIVIDUAL");
        var customer = new Customer { CustomerCode = await core.NextNumberAsync(NumberSeries.Customer, cancellationToken), IsActive = true };
        command.Customer.ApplyTo(customer);
        core.Customers.Add(customer);
        await core.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(customer.CustomerId, cancellationToken);
    }

    public async Task<CustomerDetails> HandleAsync(UpdateCustomer command, CancellationToken cancellationToken)
    {
        var customer = await LockAsync(command.CustomerId, cancellationToken);
        var number = TaxNumbers.Clean(command.Customer.TaxNumber);
        if (number != customer.TaxNumber || command.Customer.CustomerType != customer.CustomerType)
        {
            TaxNumbers.Ensure(number, command.Customer.CustomerType == "INDIVIDUAL"); // an old number that stays as it was isn't checked again
        }
        command.Customer.ApplyTo(customer);
        await core.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(customer.CustomerId, cancellationToken);
    }

    public async Task<CustomerDetails> HandleAsync(SetCustomerActive command, CancellationToken cancellationToken)
    {
        var customer = await LockAsync(command.CustomerId, cancellationToken);
        customer.IsActive = command.Active;
        await core.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(customer.CustomerId, cancellationToken);
    }

    private async Task<Customer> LockAsync(int customerId, CancellationToken cancellationToken) =>
        (await core.Customers.FromSql($"SELECT * FROM core.customer WHERE customer_id = {customerId} FOR NO KEY UPDATE").ToListAsync(cancellationToken)).SingleOrDefault()
        ?? throw new ErpException(CoreErrors.CustomerNotFound, customerId);
}

/// <summary>Reads customers.</summary>
public sealed class CustomerQueries(CoreDbContext core)
{
    /// <summary>Customers by code; <paramref name="search"/> matches part of the code or name, ignoring case.</summary>
    public async Task<Paged<CustomerDetails>> ListAsync(string? search, bool includeInactive, PageRequest paging, CancellationToken cancellationToken)
    {
        var pattern = Search.Contains(search);
        var page = await core.Customers.AsNoTracking()
            .Where(customer => (includeInactive || customer.IsActive)
                               && (pattern == null || EF.Functions.ILike(customer.CustomerName, pattern, Search.Escape) || EF.Functions.ILike(customer.CustomerCode, pattern, Search.Escape)))
            .OrderBy(customer => customer.CustomerCode)
            .ToPageAsync(paging, cancellationToken);
        return new Paged<CustomerDetails>([.. page.Items.Select(Details)], page.Page, page.PageSize, page.Total);
    }

    /// <summary>One customer, or 404 customer_not_found.</summary>
    public async Task<CustomerDetails> GetAsync(int customerId, CancellationToken cancellationToken) =>
        Details(await core.Customers.AsNoTracking().SingleOrDefaultAsync(customer => customer.CustomerId == customerId, cancellationToken)
                ?? throw new ErpException(CoreErrors.CustomerNotFound, customerId));

    private static CustomerDetails Details(Customer customer) => new(
        customer.CustomerId, customer.CustomerCode, customer.CustomerName, customer.CustomerType, Labels.CustomerType(customer.CustomerType),
        customer.TaxOffice, customer.TaxNumber, customer.ContactPerson, customer.Email, customer.Phone, customer.Address, customer.City,
        customer.CreatedOn, customer.IsActive);
}
