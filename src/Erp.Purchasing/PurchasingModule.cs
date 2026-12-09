using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Purchasing.Features.Requisitions;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Purchasing;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Erp.Shared.Modules;
using Erp.Shared.Queries;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing;

/// <summary>Purchasing module. Owns the purchasing schema. Owner: ziyad-21.</summary>
public sealed class PurchasingModule : IModule
{
    public string Name => "Purchasing";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PurchasingDbContext>(new ModuleTables(
            OwnedSchemas: ["purchasing"],
            // Posted records are final (PUR-16, PUR-17): corrections are new, reversing rows.
            InsertOnly:
            [
                "purchasing.goods_receipt",
                "purchasing.supplier_invoice_line",
                "purchasing.supplier_credit_note",
                "purchasing.supplier_payment_allocation",
                "purchasing.supplier_payment", // allocated_amount is set once, when the payment is recorded
                "purchasing.purchase_return", // credit_note_id is linked later with ExecuteUpdate
            ],
            ReadOnly: ["purchasing.item_supplier"])); // price lists come from SQL scripts for now
        services.AddConstraintErrors(PurchasingErrors.Constraints);
        services.AddCommandHandlers(typeof(PurchasingModule).Assembly);
        services.AddQueries(typeof(PurchasingModule).Assembly);
        services.AddScoped<RequisitionHandlers>(); // RequisitionService reuses its create
        services.AddScoped<IRequisitionService, RequisitionService>(); // MFG-23: replaces the stand-in
    }
}
