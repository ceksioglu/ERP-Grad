using Erp.Sales.Data;
using Erp.Sales.Features.Orders;
using Erp.Sales.Features.Planning;
using Erp.Sales.Features.Reports;
using Erp.Sales.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Sales;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Erp.Shared.Modules;
using Erp.Shared.Queries;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales;

/// <summary>Sales module. Owns the sales schema. Owner: gmgunel.</summary>
public sealed class SalesModule : IModule
{
    public string Name => "Sales";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SalesDbContext>(new ModuleTables(
            OwnedSchemas: ["sales"],
            InsertOnly: ["sales.shipment", "sales.sales_return", "sales.credit_note", "sales.customer_payment", "sales.customer_invoice_line", "sales.shipment_document_reassignment"]));
        services.AddConstraintErrors(SalesErrors.InvoiceConstraints);
        services.AddScoped<ISalesPlanning, SalesPlanning>();
        services.AddCommandHandlers(typeof(SalesModule).Assembly);
        services.AddScoped<ShipmentDocumentQueries>();
        services.AddScoped<WeeklySalesReportQueries>();
        services.AddQueries(typeof(SalesModule).Assembly);
    }
}
