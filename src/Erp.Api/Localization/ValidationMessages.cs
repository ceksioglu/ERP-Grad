using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Erp.Shared.Resources;
using Erp.Shared.Validation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;

namespace Erp.Api.Localization;

/// <summary>
/// Validation errors in the caller's language, keyed by the JSON names the client sent ("lineNo", not "LineNo").
/// Attributes without their own ErrorMessage get a shared text from SharedMessages ("Validation_Required", ...),
/// so modules write [Required] or [Range(1, 999)] and get both languages for free.
/// </summary>
internal static class ValidationMessages
{
    /// <summary>Attributes with a shared text, by the key of that text.</summary>
    public static readonly IReadOnlyDictionary<Type, string> Keys = new Dictionary<Type, string>
    {
        [typeof(RequiredAttribute)] = "Validation_Required",
        [typeof(RangeAttribute)] = "Validation_Range",
        [typeof(StringLengthAttribute)] = "Validation_StringLength",
        [typeof(MinLengthAttribute)] = "Validation_MinLength",
        [typeof(MaxLengthAttribute)] = "Validation_MaxLength",
        [typeof(LengthAttribute)] = "Validation_Length",
        [typeof(RegularExpressionAttribute)] = "Validation_RegularExpression",
        [typeof(EmailAddressAttribute)] = "Validation_EmailAddress",
        [typeof(OptionalEmailAttribute)] = "Validation_EmailAddress",
        [typeof(AllowedValuesAttribute)] = "Validation_AllowedValues",
        [typeof(DeniedValuesAttribute)] = "Validation_DeniedValues",
    };

    /// <summary>
    /// The English message some attributes carry from the start, where others have none: it isn't one a module wrote,
    /// so the shared text replaces it too.
    /// </summary>
    private static readonly IReadOnlyDictionary<Type, string?> BuiltInMessages = new Dictionary<Type, string?>
    {
        [typeof(EmailAddressAttribute)] = new EmailAddressAttribute().ErrorMessage,
        [typeof(AllowedValuesAttribute)] = new AllowedValuesAttribute().ErrorMessage,
        [typeof(DeniedValuesAttribute)] = new DeniedValuesAttribute().ErrorMessage,
    };

    public static IMvcBuilder AddErpValidationMessages(this IMvcBuilder builder)
    {
        builder.AddDataAnnotationsLocalization(options =>
            options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedMessages)));
        builder.AddJsonOptions(options => options.AllowInputFormatterExceptionMessages = false); // no internal type names in errors
        builder.Services.Replace(ServiceDescriptor.Singleton<IValidationAttributeAdapterProvider, SharedTextAdapters>());
        builder.Services.AddOptions<MvcOptions>().Configure<IStringLocalizerFactory>((options, factory) =>
        {
            options.ModelMetadataDetailsProviders.Add(new SharedTextForAttributes());
            Translate(options.ModelBindingMessageProvider, factory.Create(typeof(SharedMessages)));
        });
        builder.Services.Configure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = context =>
        {
            var services = context.HttpContext.RequestServices;
            var problem = services.GetRequiredService<ProblemDetailsFactory>().CreateValidationProblemDetails(context.HttpContext, context.ModelState);
            // An error without a message comes from the JSON reader; ASP.NET would say "The input was not valid." in English.
            var invalidJson = services.GetRequiredService<IStringLocalizerFactory>().Create(typeof(SharedMessages))["Binding_InvalidJson"].Value;
            problem.Errors.Clear();
            foreach (var (key, entry) in context.ModelState)
            {
                if (entry is { Errors.Count: > 0 })
                {
                    problem.Errors[JsonPath(key)] = [.. entry.Errors.Select(error => string.IsNullOrEmpty(error.ErrorMessage) ? invalidJson : error.ErrorMessage)];
                }
            }
            return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
        });
        return builder;
    }

    /// <summary>
    /// "Lines[0].Quantity" becomes "lines[0].quantity". MVC names a positional record's fields by their C#
    /// constructor parameters, whatever the metadata says, so the keys are fixed here, once, for every request type.
    /// Keys from the JSON reader already are JSON paths ("$.lineNo") and stay as they are.
    /// </summary>
    internal static string JsonPath(string key) =>
        key.StartsWith('$') ? key : string.Join('.', key.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));

    // Model binding errors: a missing body, a value of the wrong type, and so on.
    private static void Translate(Microsoft.AspNetCore.Mvc.ModelBinding.Metadata.DefaultModelBindingMessageProvider messages, IStringLocalizer text)
    {
        messages.SetMissingBindRequiredValueAccessor(name => text["Binding_MissingValue", name]);
        messages.SetMissingKeyOrValueAccessor(() => text["Binding_MissingKeyOrValue"]);
        messages.SetMissingRequestBodyRequiredValueAccessor(() => text["Binding_MissingBody"]);
        messages.SetValueMustNotBeNullAccessor(value => text["Binding_ValueMustNotBeNull", value]);
        messages.SetAttemptedValueIsInvalidAccessor((value, name) => text["Binding_ValueIsInvalidFor", value, name]);
        messages.SetNonPropertyAttemptedValueIsInvalidAccessor(value => text["Binding_ValueIsInvalid", value]);
        messages.SetUnknownValueIsInvalidAccessor(name => text["Binding_UnknownValueIsInvalidFor", name]);
        messages.SetNonPropertyUnknownValueIsInvalidAccessor(() => text["Binding_UnknownValueIsInvalid"]);
        messages.SetValueIsInvalidAccessor(value => text["Binding_ValueIsInvalid", value]);
        messages.SetValueMustBeANumberAccessor(name => text["Binding_ValueMustBeANumberFor", name]);
        messages.SetNonPropertyValueMustBeANumberAccessor(() => text["Binding_ValueMustBeANumber"]);
    }

    private sealed class SharedTextForAttributes : IValidationMetadataProvider, IDisplayMetadataProvider
    {
        public void CreateValidationMetadata(ValidationMetadataProviderContext context)
        {
            // Errors are keyed by the JSON name. The built-in SystemTextJsonValidationMetadataProvider only renames
            // properties, so a positional record's fields (constructor parameters) would keep their C# names.
            if (JsonName(context.Key.Name, context.Attributes) is { } jsonName)
            {
                context.ValidationMetadata.ValidationModelName = jsonName;
            }
            foreach (var attribute in context.ValidationMetadata.ValidatorMetadata.OfType<ValidationAttribute>())
            {
                if (attribute.ErrorMessageResourceName is null
                    && (attribute.ErrorMessage is null || attribute.ErrorMessage == BuiltInMessages.GetValueOrDefault(attribute.GetType()))
                    && Keys.TryGetValue(attribute.GetType(), out var key))
                {
                    attribute.ErrorMessage = key;
                }
            }
        }

        // In messages, a field is named as the client sees it: {0} is "lineNo", not "LineNo".
        public void CreateDisplayMetadata(DisplayMetadataProviderContext context)
        {
            if (JsonName(context.Key.Name, context.Attributes) is { } jsonName && context.DisplayMetadata.DisplayName is null)
            {
                context.DisplayMetadata.DisplayName = () => jsonName;
            }
        }

        private static string? JsonName(string? name, IReadOnlyList<object> attributes) =>
            name is null ? null
            : attributes.OfType<JsonPropertyNameAttribute>().FirstOrDefault()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(name);
    }

    /// <summary>
    /// ASP.NET translates an attribute's message through the attribute's adapter, and has adapters only for its older
    /// attributes: [OptionalEmail], [AllowedValues] and [DeniedValues] would answer with the message key itself
    /// ("Validation_EmailAddress"). Those get an adapter that looks the key up in SharedMessages like the others.
    /// </summary>
    private sealed class SharedTextAdapters : IValidationAttributeAdapterProvider
    {
        private readonly ValidationAttributeAdapterProvider builtIn = new();

        public IAttributeAdapter? GetAttributeAdapter(ValidationAttribute attribute, IStringLocalizer? stringLocalizer) =>
            builtIn.GetAttributeAdapter(attribute, stringLocalizer) ?? new SharedTextAdapter(attribute, stringLocalizer);
    }

    /// <summary>The attribute's text in the caller's language, with the field's JSON name as {0}.</summary>
    private sealed class SharedTextAdapter(ValidationAttribute attribute, IStringLocalizer? stringLocalizer)
        : AttributeAdapterBase<ValidationAttribute>(attribute, stringLocalizer)
    {
        public override void AddValidation(ClientModelValidationContext context)
        {
            // Nothing: the API has no views, so no client-side validation attributes.
        }

        public override string GetErrorMessage(ModelValidationContextBase validationContext) =>
            GetErrorMessage(validationContext.ModelMetadata, validationContext.ModelMetadata.GetDisplayName());
    }
}
