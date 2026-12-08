using Erp.Tests;

namespace Erp.IntegrationTests.Infrastructure;

/// <summary>
/// tests/complete-modules.txt: the modules whose work is finished. CI holds them to full coverage: every constraint
/// has an error (ConstraintCatalogueTests) and every "Backend" rule has a tagged test (RuleCoverageTests).
/// </summary>
public static class CompleteModules
{
    /// <summary>What the file may list. Foundation means the CORE and INV rules.</summary>
    public static readonly IReadOnlyList<string> Known = ["Foundation", "Manufacturing", "Sales", "Purchasing", "HR"];

    public static IReadOnlyList<string> Read() =>
    [
        .. File.ReadLines(Repository.PathTo("tests", "complete-modules.txt"))
            .Select(line => line.Split('#')[0].Trim())
            .Where(line => line.Length > 0)
            .Select(module => Known.Contains(module) ? module : throw new InvalidOperationException(
                $"Unknown module {module} in tests/complete-modules.txt. Use one of: {string.Join(", ", Known)}.")),
    ];
}
