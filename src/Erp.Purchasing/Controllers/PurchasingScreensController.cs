using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;

namespace Erp.Purchasing.Controllers;

/// <summary>
/// The Purchasing screens, in Development only, served like the goods receipt screen. Their data comes from the
/// Purchasing endpoints, signed in. Each page is an embedded file, so the screens ship with the module.
/// </summary>
[ApiController]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class PurchasingScreensController(IWebHostEnvironment environment) : ControllerBase
{
    /// <summary>The home page: the purchase-to-pay flow, with a link to every screen.</summary>
    [HttpGet("~/purchasing")]
    public IActionResult Home() => Page("Home.html");

    /// <summary>Purchase requisitions: create, add lines, submit, approve, reject, cancel, and order an approved one.</summary>
    [HttpGet("~/purchasing/requisitions")]
    public IActionResult Requisitions() => Page("Requisitions.html");

    /// <summary>Purchase orders: create, change lines, approve, send, cancel, close.</summary>
    [HttpGet("~/purchasing/orders")]
    public IActionResult Orders() => Page("Orders.html");

    /// <summary>Supplier invoices: record, three-way match, approve, dispute, resolve, cancel, credit notes.</summary>
    [HttpGet("~/purchasing/invoices")]
    public IActionResult Invoices() => Page("Invoices.html");

    /// <summary>Returns to suppliers, from a receipt line.</summary>
    [HttpGet("~/purchasing/returns")]
    public IActionResult Returns() => Page("Returns.html");

    /// <summary>Supplier payments and refunds, and their reversal.</summary>
    [HttpGet("~/purchasing/payments")]
    public IActionResult Payments() => Page("Payments.html");

    /// <summary>The shared script and style sheet of the screens.</summary>
    [HttpGet("~/purchasing/assets/{name}")]
    public IActionResult Asset(string name) => name switch
    {
        "purchasing.js" => Embedded("purchasing.js", "text/javascript; charset=utf-8"),
        "purchasing.css" => Embedded("purchasing.css", "text/css; charset=utf-8"),
        _ => NotFound(),
    };

    private IActionResult Page(string file) => Embedded(file, "text/html; charset=utf-8");

    private IActionResult Embedded(string file, string contentType)
    {
        if (!environment.IsDevelopment())
        {
            return NotFound();
        }
        var content = typeof(PurchasingScreensController).Assembly.GetManifestResourceStream("Erp.Purchasing.Demo." + file);
        return content is null ? NotFound() : File(content, contentType);
    }
}
