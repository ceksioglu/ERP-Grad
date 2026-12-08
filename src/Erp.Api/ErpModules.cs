using Erp.Core;
using Erp.HR;
using Erp.Inventory;
using Erp.Manufacturing;
using Erp.Purchasing;
using Erp.Sales;
using Erp.Shared.Modules;

namespace Erp.Api;

/// <summary>Every module the API loads, in startup order. Shared modules come first.</summary>
public static class ErpModules
{
    public static readonly IReadOnlyList<IModule> All =
    [
        new CoreModule(),
        new InventoryModule(),
        new ManufacturingModule(),
        new SalesModule(),
        new PurchasingModule(),
        new HrModule(),
    ];
}
