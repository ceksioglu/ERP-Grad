using Erp.Core.Errors;
using Erp.Shared.Errors;

namespace Erp.Core.Features.MasterData;

/// <summary>
/// Turkish tax numbers: a company has a 10-digit VKN, a person an 11-digit TC kimlik no. Both end in check digits,
/// so most typing mistakes are caught.
/// </summary>
public static class TaxNumbers
{
    /// <summary>A vergi kimlik numarası: 10 digits, the last one a check digit over the first nine.</summary>
    public static bool IsValidVkn(string number)
    {
        if (number.Length != 10 || !number.All(char.IsAsciiDigit))
        {
            return false;
        }
        var sum = 0;
        for (var i = 0; i < 9; i++)
        {
            var shifted = (number[i] - '0' + 9 - i) % 10;
            sum += shifted == 9 ? 9 : shifted * (1 << (9 - i)) % 9;
        }
        return (10 - sum % 10) % 10 == number[9] - '0';
    }

    /// <summary>A TC kimlik numarası: 11 digits, not starting with 0, the last two check digits.</summary>
    public static bool IsValidTckn(string number)
    {
        if (number.Length != 11 || !number.All(char.IsAsciiDigit) || number[0] == '0')
        {
            return false;
        }
        var digits = number.Select(digit => digit - '0').ToArray();
        var odd = digits[0] + digits[2] + digits[4] + digits[6] + digits[8];
        var even = digits[1] + digits[3] + digits[5] + digits[7];
        var tenth = ((odd * 7 - even) % 10 + 10) % 10;
        return tenth == digits[9] && digits[..10].Sum() % 10 == digits[10];
    }

    /// <summary>400 invalid_tax_number unless the number is empty or valid: a TC kimlik no for a person, a VKN otherwise.</summary>
    internal static void Ensure(string? number, bool person)
    {
        if (number is not null && !(person ? IsValidTckn(number) : IsValidVkn(number)))
        {
            throw new ErpException(CoreErrors.InvalidTaxNumber, number);
        }
    }

    /// <summary>An empty or blank number means none.</summary>
    internal static string? Clean(string? number) => string.IsNullOrWhiteSpace(number) ? null : number.Trim();
}
