using BaseApi.Domain.Common;
using FluentValidation.Results;

namespace Cashman.Api.Infrastructure.Errors;

public static class FieldErrorMapper
{
    public static IReadOnlyList<FieldError> FromFailures(IEnumerable<ValidationFailure> failures)
    {
        return failures
            .Select(f => new FieldError(
                Field: ToJsonPath(f.PropertyName),
                Code: FromValidatorCode(f.ErrorCode),
                Message: f.ErrorMessage))
            .DistinctBy(f => (f.Field, f.Code))
            .ToList();
    }

    public static string FromValidatorCode(string? errorCode) => errorCode switch
    {
        "NotEmptyValidator" or "NotNullValidator" => "validation.required",
        "EmailValidator" or "RegularExpressionValidator" or "MatchesValidator" => "validation.invalid_format",
        "MinimumLengthValidator" => "validation.too_short",
        "MaximumLengthValidator" => "validation.too_long",
        "GreaterThanValidator" or "GreaterThanOrEqualValidator" or "LessThanValidator" or "LessThanOrEqualValidator" or "InclusiveBetweenValidator" or "ExclusiveBetweenValidator" => "validation.out_of_range",
        "PredicateValidator" or "EnumValidator" => "validation.invalid_value",
        _ => "validation.invalid_value"
    };

    // Convert "Items[3].CategorySlug" / "CategoryId" to camelCase path preserving indices
    public static string ToJsonPath(string? propertyName)
    {
        if (string.IsNullOrWhiteSpace(propertyName)) return "unknown";
        var parts = propertyName.Split('.');
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (string.IsNullOrEmpty(part)) continue;
            // keep index suffix like "items[3]"
            var bracket = part.IndexOf('[');
            if (bracket > 0)
            {
                var head = part[..bracket];
                var tail = part[bracket..];
                parts[i] = Camel(head) + tail;
            }
            else if (bracket == 0)
            {
                parts[i] = part; // e.g. "[0]" shouldn't happen but keep
            }
            else
            {
                parts[i] = Camel(part);
            }
        }
        return string.Join('.', parts);
    }

    private static string Camel(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        if (s.Length == 1) return s.ToLowerInvariant();
        // handle all-caps acronyms minimally: just lower first char
        return char.ToLowerInvariant(s[0]) + s[1..];
    }
}
