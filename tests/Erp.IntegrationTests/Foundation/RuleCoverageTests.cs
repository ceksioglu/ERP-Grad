using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Erp.IntegrationTests.Infrastructure;
using Erp.Tests;

namespace Erp.IntegrationTests.Foundation;

/// <summary>
/// Every rule database/docs/backend-rules.md gives to the backend needs an HTTP-level test, tagged
/// <c>[Trait("Rule", "MFG-15")]</c>. The report covers every module and goes to the CI job summary; only the modules
/// in tests/complete-modules.txt must be complete. Needs no database.
/// </summary>
public sealed partial class RuleCoverageTests
{
    private static readonly Dictionary<string, string> ModuleByPrefix = new()
    {
        ["CORE"] = "Foundation",
        ["INV"] = "Foundation",
        ["SAL"] = "Sales",
        ["PUR"] = "Purchasing",
        ["MFG"] = "Manufacturing",
        ["HR"] = "HR",
    };

    /// <summary>
    /// Shared rules the cycles enforce in their own commands, so they count for those modules instead of the foundation:
    /// a new order checks its customer or supplier (CORE-3), and HR serves salaries (CORE-8).
    /// </summary>
    private static readonly Dictionary<string, string[]> CheckedByCycles = new()
    {
        ["CORE-3"] = ["Sales", "Purchasing"],
        ["CORE-8"] = ["HR"],
    };

    /// <summary>A rule from a table row, once per module that must test it; Backend if its "Enforced by" column names the backend.</summary>
    private sealed record Rule(string Id, string Module, bool Backend);

    [GeneratedRegex(@"^(?<prefix>[A-Z]+)-\d+$")]
    private static partial Regex RuleId();

    // Rows look like: | ID | Rule | Enforced by | Must be rejected |; Purchasing's have no last column.
    private static IReadOnlyList<Rule> Rules() =>
    [
        .. File.ReadLines(Repository.PathTo("database", "docs", "backend-rules.md"))
            .Where(line => line.StartsWith('|'))
            .Select(line => line.Split('|').Select(cell => cell.Trim()).ToArray())
            .Where(cells => cells.Length >= 5 && RuleId().Match(cells[1]) is { Success: true } id && ModuleByPrefix.ContainsKey(id.Groups["prefix"].Value))
            .SelectMany(cells => CheckedByCycles.GetValueOrDefault(cells[1], [ModuleByPrefix[RuleId().Match(cells[1]).Groups["prefix"].Value]])
                .Select(module => new Rule(cells[1], module, cells[3].Contains("backend", StringComparison.OrdinalIgnoreCase)))),
    ];

    /// <summary>
    /// Rule id to the tests tagged with it, from this assembly's [Trait("Rule", ...)] on tests or their classes.
    /// Each test is named Namespace.Class.Method, so a rule several cycles check can be counted per cycle.
    /// </summary>
    private static ILookup<string, string> TaggedTests() =>
        typeof(RuleCoverageTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttributes<FactAttribute>().Any())
                .SelectMany(method => method.GetCustomAttributes<TraitAttribute>().Concat(type.GetCustomAttributes<TraitAttribute>())
                    .Where(trait => trait.Name == "Rule")
                    .Select(trait => (Rule: trait.Value, Test: $"{type.Namespace}.{type.Name}.{method.Name}"))))
            .Distinct()
            .ToLookup(tag => tag.Rule, tag => tag.Test);

    /// <summary>
    /// A rule is tested if a test is tagged with it. A rule several cycles check (CheckedByCycles) counts for a cycle
    /// only by a test in that cycle's folder, such as Erp.IntegrationTests.Purchasing: Sales testing CORE-3 for its
    /// customers says nothing about Purchasing's suppliers.
    /// </summary>
    private static bool IsTested(Rule rule, ILookup<string, string> tagged) =>
        CheckedByCycles.ContainsKey(rule.Id)
            ? tagged[rule.Id].Any(test => test.StartsWith($"Erp.IntegrationTests.{rule.Module}.", StringComparison.Ordinal))
            : tagged.Contains(rule.Id);

    [Fact]
    public void A_rule_several_cycles_check_counts_only_for_the_cycle_that_tests_it()
    {
        var tagged = new[] { (Rule: "CORE-3", Test: "Erp.IntegrationTests.Sales.OrderTests.Inactive_customer_is_refused") }
            .ToLookup(tag => tag.Rule, tag => tag.Test);

        Assert.True(IsTested(new Rule("CORE-3", "Sales", true), tagged));
        Assert.False(IsTested(new Rule("CORE-3", "Purchasing", true), tagged));
        Assert.True(IsTested(new Rule("CORE-7", "Foundation", true), new[] { ("CORE-7", "Erp.IntegrationTests.Inventory.X.Y") }.ToLookup(tag => tag.Item1, tag => tag.Item2)));
    }

    [Fact]
    public void The_rules_are_read()
    {
        var rules = Rules();

        Assert.Contains(rules, rule => rule is { Id: "CORE-9", Module: "Foundation", Backend: true });
        Assert.Contains(rules, rule => rule is { Id: "INV-6", Backend: false }); // "DB function"
        Assert.Contains(rules, rule => rule is { Id: "CORE-3", Module: "Purchasing" });
        Assert.DoesNotContain(rules, rule => rule is { Id: "CORE-8", Module: "Foundation" });
        Assert.Equal(rules.Count, rules.Select(rule => (rule.Id, rule.Module)).Distinct().Count());
        Assert.All(ModuleByPrefix.Values.Distinct(), module => Assert.Contains(rules, rule => rule.Module == module && rule.Backend));
    }

    [Fact]
    public void Every_tag_names_a_rule()
    {
        var known = Rules().Select(rule => rule.Id).ToHashSet();

        var unknown = TaggedTests().Where(tag => !known.Contains(tag.Key)).Select(tag => $"{tag.Key} on {string.Join(", ", tag)}");

        Assert.Empty(unknown);
    }

    [Fact]
    public void Complete_modules_test_every_backend_rule()
    {
        var tagged = TaggedTests();
        var complete = CompleteModules.Read();
        var modules = Rules().Where(rule => rule.Backend).GroupBy(rule => rule.Module)
            .OrderBy(group => CompleteModules.Known.ToList().IndexOf(group.Key))
            .Select(group => (Module: group.Key, Rules: group.ToList(), Missing: group.Where(rule => !IsTested(rule, tagged)).Select(rule => rule.Id).ToList()))
            .ToList();

        var report = new StringBuilder()
            .AppendLine("### Backend rules with a tagged test")
            .AppendLine()
            .AppendLine("| Module | Tested | Must be complete | Missing |")
            .AppendLine("| --- | --- | --- | --- |");
        foreach (var (module, rules, missing) in modules)
        {
            report.AppendLine($"| {module} | {rules.Count - missing.Count} of {rules.Count} | {(complete.Contains(module) ? "yes" : "no")} | {string.Join(", ", missing)} |");
        }
        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
        {
            File.AppendAllText(summary, report + Environment.NewLine);
        }

        var failing = modules.Where(entry => complete.Contains(entry.Module) && entry.Missing.Count > 0)
            .Select(entry => $"{entry.Module}: {string.Join(", ", entry.Missing)}");
        Assert.True(!failing.Any(),
            $"These rules of finished modules have no test tagged [Trait(\"Rule\", \"<ID>\")]: {string.Join("; ", failing)}.");
    }
}
