using Erp.Core.Features.Customers;
using Erp.Core.Features.Departments;
using Erp.Core.Features.Employees;
using Erp.Core.Features.Items;
using Erp.Core.Features.Reference;
using Erp.Core.Features.Suppliers;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Core.Controllers;

/// <summary>Items: materials, parts and products. Anyone signed in reads them; Admins manage them.</summary>
[ApiController]
[Route("api/items")]
public sealed class ItemsController(ICommandRunner commands, ItemQueries queries) : ControllerBase
{
    /// <summary>
    /// Items by code. search matches part of the code or name; retired ones only with includeInactive=true; only those
    /// the company makes with manufacturable=true, for BOMs and production plans.
    /// </summary>
    [HttpGet]
    public Task<Paged<ItemDetails>> List(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken, string? search = null, string? categoryCode = null, bool includeInactive = false,
        bool manufacturable = false) =>
        queries.ListAsync(search, categoryCode, includeInactive, manufacturable, paging, cancellationToken);

    /// <summary>One item. 404 item_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<ItemDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// Adds an item. 409 item_code_taken, 400 item_needs_role, sellable_item_needs_price, serialized_item_not_purchasable,
    /// unknown_item_category, unknown_unit.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.Admin)]
    public async Task<ActionResult<ItemDetails>> Create(ItemRequest body, CancellationToken cancellationToken)
    {
        var item = await commands.ExecuteAsync(new CreateItem(body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = item.ItemId }, item);
    }

    /// <summary>
    /// Changes an item, with the same 400s as adding one. Once anything refers to the item, its unit can't change
    /// (409 item_unit_in_use, CORE-5), nor whether it has serial numbers (409 item_serialized_in_use, CORE-11).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = ErpPolicies.Admin)]
    public Task<ItemDetails> Update(int id, ItemRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new UpdateItem(id, body), cancellationToken);

    /// <summary>Retires an item.</summary>
    [HttpPost("{id:int}/deactivate")]
    [Authorize(Policy = ErpPolicies.Admin)]
    public Task<ItemDetails> Deactivate(int id, CancellationToken cancellationToken) => commands.ExecuteAsync(new SetItemActive(id, false), cancellationToken);

    /// <summary>Brings a retired item back.</summary>
    [HttpPost("{id:int}/activate")]
    [Authorize(Policy = ErpPolicies.Admin)]
    public Task<ItemDetails> Activate(int id, CancellationToken cancellationToken) => commands.ExecuteAsync(new SetItemActive(id, true), cancellationToken);
}

/// <summary>Customers. Anyone signed in reads them; Sales and Admins manage them.</summary>
[ApiController]
[Route("api/customers")]
public sealed class CustomersController(ICommandRunner commands, CustomerQueries queries) : ControllerBase
{
    /// <summary>Customers by code. search matches part of the code or name; retired ones only with includeInactive=true.</summary>
    [HttpGet]
    public Task<Paged<CustomerDetails>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, string? search = null, bool includeInactive = false) =>
        queries.ListAsync(search, includeInactive, paging, cancellationToken);

    /// <summary>One customer. 404 customer_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<CustomerDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>Adds a customer with the next number (M-0001, ...). 400 invalid_tax_number, 409 customer_tax_number_taken.</summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WriteSales)]
    public async Task<ActionResult<CustomerDetails>> Create(CustomerRequest body, CancellationToken cancellationToken)
    {
        var customer = await commands.ExecuteAsync(new CreateCustomer(body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = customer.CustomerId }, customer);
    }

    /// <summary>Changes a customer. A new or changed tax number is checked: 400 invalid_tax_number.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = ErpPolicies.WriteSales)]
    public Task<CustomerDetails> Update(int id, CustomerRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new UpdateCustomer(id, body), cancellationToken);

    /// <summary>Retires a customer: new orders can't use it (CORE-3).</summary>
    [HttpPost("{id:int}/deactivate")]
    [Authorize(Policy = ErpPolicies.WriteSales)]
    public Task<CustomerDetails> Deactivate(int id, CancellationToken cancellationToken) => commands.ExecuteAsync(new SetCustomerActive(id, false), cancellationToken);

    /// <summary>Brings a retired customer back.</summary>
    [HttpPost("{id:int}/activate")]
    [Authorize(Policy = ErpPolicies.WriteSales)]
    public Task<CustomerDetails> Activate(int id, CancellationToken cancellationToken) => commands.ExecuteAsync(new SetCustomerActive(id, true), cancellationToken);
}

/// <summary>Suppliers. Anyone signed in reads them; Purchasing and Admins manage them.</summary>
[ApiController]
[Route("api/suppliers")]
public sealed class SuppliersController(ICommandRunner commands, SupplierQueries queries) : ControllerBase
{
    /// <summary>Suppliers by code. search matches part of the code or name; retired ones only with includeInactive=true.</summary>
    [HttpGet]
    public Task<Paged<SupplierDetails>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, string? search = null, bool includeInactive = false) =>
        queries.ListAsync(search, includeInactive, paging, cancellationToken);

    /// <summary>One supplier. 404 supplier_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<SupplierDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>Adds a supplier with the next number (T-0001, ...). 400 invalid_tax_number, 409 supplier_tax_number_taken.</summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public async Task<ActionResult<SupplierDetails>> Create(SupplierRequest body, CancellationToken cancellationToken)
    {
        var supplier = await commands.ExecuteAsync(new CreateSupplier(body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = supplier.SupplierId }, supplier);
    }

    /// <summary>Changes a supplier. A new or changed tax number is checked: 400 invalid_tax_number.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public Task<SupplierDetails> Update(int id, SupplierRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new UpdateSupplier(id, body), cancellationToken);

    /// <summary>Retires a supplier: new orders can't use it (CORE-3).</summary>
    [HttpPost("{id:int}/deactivate")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public Task<SupplierDetails> Deactivate(int id, CancellationToken cancellationToken) => commands.ExecuteAsync(new SetSupplierActive(id, false), cancellationToken);

    /// <summary>Brings a retired supplier back.</summary>
    [HttpPost("{id:int}/activate")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public Task<SupplierDetails> Activate(int id, CancellationToken cancellationToken) => commands.ExecuteAsync(new SetSupplierActive(id, true), cancellationToken);
}

/// <summary>Departments. Anyone signed in reads them; Admins manage them.</summary>
[ApiController]
[Route("api/departments")]
public sealed class DepartmentsController(ICommandRunner commands, DepartmentQueries queries) : ControllerBase
{
    /// <summary>Departments by code. Retired ones only with includeInactive=true.</summary>
    [HttpGet]
    public Task<Paged<DepartmentDetails>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, bool includeInactive = false) =>
        queries.ListAsync(includeInactive, paging, cancellationToken);

    /// <summary>One department. 404 department_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<DepartmentDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>Adds a department. 409 department_code_taken or department_name_taken, 400 parent_department_not_found.</summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.Admin)]
    public async Task<ActionResult<DepartmentDetails>> Create(DepartmentRequest body, CancellationToken cancellationToken)
    {
        var department = await commands.ExecuteAsync(new CreateDepartment(body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = department.DepartmentId }, department);
    }

    /// <summary>Changes a department. 400 department_own_parent or department_loop: it can't sit under itself.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = ErpPolicies.Admin)]
    public Task<DepartmentDetails> Update(int id, DepartmentRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new UpdateDepartment(id, body), cancellationToken);

    /// <summary>
    /// Retires a department. 409 department_has_staff while anyone who hasn't left is assigned to it, also on leave or
    /// suspended (HR-8).
    /// </summary>
    [HttpPost("{id:int}/deactivate")]
    [Authorize(Policy = ErpPolicies.Admin)]
    public Task<DepartmentDetails> Deactivate(int id, CancellationToken cancellationToken) => commands.ExecuteAsync(new SetDepartmentActive(id, false), cancellationToken);

    /// <summary>Brings a retired department back.</summary>
    [HttpPost("{id:int}/activate")]
    [Authorize(Policy = ErpPolicies.Admin)]
    public Task<DepartmentDetails> Activate(int id, CancellationToken cancellationToken) => commands.ExecuteAsync(new SetDepartmentActive(id, true), cancellationToken);
}

/// <summary>Employees, as anyone signed in may see them. HR changes them through its own endpoints; salaries are HR's too.</summary>
[ApiController]
[Route("api/employees")]
public sealed class EmployeesController(EmployeeQueries queries) : ControllerBase
{
    /// <summary>Employees by number. search matches part of the number or name; those who left only with includeInactive=true.</summary>
    [HttpGet]
    public Task<Paged<EmployeeView>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, string? search = null, bool includeInactive = false) =>
        queries.ListAsync(search, includeInactive, paging, cancellationToken);

    /// <summary>One employee. 404 employee_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<EmployeeView> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);
}

/// <summary>Reference lists, changed only by migrations.</summary>
[ApiController]
[Route("api")]
public sealed class ReferenceDataController(ReferenceQueries queries) : ControllerBase
{
    /// <summary>Units of measure, with whether they allow fractions (CORE-6).</summary>
    [HttpGet("units")]
    public Task<IReadOnlyList<UnitDetails>> Units(CancellationToken cancellationToken) => queries.UnitsAsync(cancellationToken);

    /// <summary>Item categories.</summary>
    [HttpGet("item-categories")]
    public Task<IReadOnlyList<CategoryDetails>> Categories(CancellationToken cancellationToken) => queries.CategoriesAsync(cancellationToken);
}
