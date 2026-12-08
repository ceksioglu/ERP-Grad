using System.Globalization;
using System.Reflection;
using System.Resources;
using Erp.Api.Localization;
using Erp.Shared.Errors;
using Erp.Shared.Resources;
using Npgsql;

namespace Erp.UnitTests.Foundation;

/// <summary>Errors: every code has both texts, and the catalogue finds the right entry.</summary>
public sealed class ErrorTests
{
    /// <summary>Every ErpError declared as a static field in a loaded Erp assembly.</summary>
    public static TheoryData<string, string> DeclaredErrors()
    {
        var assemblies = typeof(Program).Assembly.GetReferencedAssemblies()
            .Where(name => name.Name!.StartsWith("Erp.", StringComparison.Ordinal))
            .Select(Assembly.Load);
        var errors = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.FieldType == typeof(ErpError))
            .Select(field => (ErpError)field.GetValue(null)!);
        return [.. errors.Select(error => (error.Messages.AssemblyQualifiedName!, error.Code))];
    }

    [Theory]
    [MemberData(nameof(DeclaredErrors))]
    public void Every_error_code_has_an_english_and_a_turkish_text(string messages, string code)
    {
        var resources = new ResourceManager(Type.GetType(messages)!);

        Assert.False(string.IsNullOrWhiteSpace(resources.GetResourceSet(CultureInfo.InvariantCulture, true, false)?.GetString(code)), $"No English text for {code}");
        Assert.False(string.IsNullOrWhiteSpace(resources.GetResourceSet(new CultureInfo("tr"), true, false)?.GetString(code)), $"No Turkish text for {code}");
    }

    [Fact]
    public void Every_validation_attribute_text_exists()
    {
        var resources = new ResourceManager(typeof(SharedMessages));

        Assert.All(ValidationMessages.Keys.Values, key =>
        {
            Assert.NotNull(resources.GetResourceSet(CultureInfo.InvariantCulture, true, false)?.GetString(key));
            Assert.NotNull(resources.GetResourceSet(new CultureInfo("tr"), true, false)?.GetString(key));
        });
    }

    private static readonly ErpError Sales = new("sales_paid", 409, typeof(SharedMessages));
    private static readonly ErpError Purchasing = new("purchasing_paid", 409, typeof(SharedMessages));
    private static readonly ErpError Final = new("final", 409, typeof(SharedMessages));

    private static readonly ErrorCatalogue Catalogue = new([
        new ConstraintErrors(new Dictionary<string, ErpError> { ["sales.paid_within_total"] = Sales, ["posted_records_are_final"] = Final }),
        new ConstraintErrors(new Dictionary<string, ErpError> { ["purchasing.paid_within_total"] = Purchasing }),
    ]);

    private static PostgresException Violation(string? schema, string constraint) =>
        new("violated", "ERROR", "ERROR", PostgresErrorCodes.CheckViolation, schemaName: schema, constraintName: constraint);

    /// <summary>Every error a constraint maps to, in every loaded Erp assembly.</summary>
    public static TheoryData<string, string> ConstraintMappedErrors()
    {
        var errors = typeof(Program).Assembly.GetReferencedAssemblies()
            .Where(name => name.Name!.StartsWith("Erp.", StringComparison.Ordinal))
            .Select(Assembly.Load)
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.FieldType == typeof(ConstraintErrors))
            .SelectMany(field => ((ConstraintErrors)field.GetValue(null)!).Entries.Values)
            .Distinct();
        return [.. errors.Select(error => (error.Messages.AssemblyQualifiedName!, error.Code))];
    }

    [Theory]
    [MemberData(nameof(ConstraintMappedErrors))]
    public void An_error_a_constraint_maps_to_has_no_placeholders(string messages, string code)
    {
        // A constraint violation has no arguments to fill {0} with, and formatting would fail with a 500.
        var resources = new ResourceManager(Type.GetType(messages)!);

        foreach (var culture in new[] { CultureInfo.InvariantCulture, new CultureInfo("tr") })
        {
            var text = resources.GetResourceSet(culture, true, false)?.GetString(code) ?? "";
            Assert.DoesNotMatch(@"\{\d+\}", text);
        }
    }

    [Fact]
    public void The_same_constraint_name_in_two_schemas_finds_each_modules_error()
    {
        Assert.Same(Sales, Catalogue.Find(Violation("sales", "paid_within_total")));
        Assert.Same(Purchasing, Catalogue.Find(Violation("purchasing", "paid_within_total")));
    }

    [Fact]
    public void A_name_raised_by_a_function_without_a_schema_is_found()
    {
        Assert.Same(Final, Catalogue.Find(Violation(null, "posted_records_are_final")));
        Assert.Same(Final, Catalogue.Find(Violation("inventory", "posted_records_are_final")));
    }

    [Fact]
    public void An_unknown_constraint_is_not_found()
    {
        Assert.Null(Catalogue.Find(Violation("sales", "something_else")));
    }

    [Fact]
    public void Mapping_a_constraint_twice_fails_at_startup()
    {
        var twice = new ConstraintErrors(new Dictionary<string, ErpError> { ["sales.paid_within_total"] = Purchasing });

        Assert.Throws<InvalidOperationException>(() => new ErrorCatalogue([new ConstraintErrors(new Dictionary<string, ErpError> { ["sales.paid_within_total"] = Sales }), twice]));
    }

    [Theory]
    [InlineData("LineNo", "lineNo")]
    [InlineData("Lines[0].Quantity", "lines[0].quantity")]
    [InlineData("body", "body")]
    [InlineData("$.lines[0].quantity", "$.lines[0].quantity")]
    [InlineData("", "")]
    public void Validation_error_keys_become_json_paths(string key, string expected)
    {
        Assert.Equal(expected, ValidationMessages.JsonPath(key));
    }
}
