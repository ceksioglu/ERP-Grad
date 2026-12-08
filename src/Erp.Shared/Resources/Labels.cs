using System.Globalization;
using System.Resources;

namespace Erp.Shared.Resources;

/// <summary>
/// Labels for reference codes, in the caller's language (Labels.resx and Labels.tr.resx). Responses carry the
/// English code and its label: { "unitCode": "PIECE", "unitLabel": "Adet" }. A code without a label returns itself.
/// </summary>
public sealed class Labels
{
    private static readonly ResourceManager Texts = new(typeof(Labels));

    public static string Unit(string code) => Get("unit", code);

    public static string Category(string code) => Get("category", code);

    public static string MovementType(string code) => Get("movement_type", code);

    public static string LocationType(string code) => Get("location_type", code);

    public static string CustomerType(string code) => Get("customer_type", code);

    /// <summary>The label of <c>kind.code</c>, such as movement_type.SALE_ISSUE.</summary>
    public static string Get(string kind, string code) => Texts.GetString($"{kind}.{code}", CultureInfo.CurrentUICulture) ?? code;
}
