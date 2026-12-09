using BaseApi.Domain.Common;

namespace Cashman.Api.Infrastructure.Errors;

public static class ApiErrors
{
    private static string? Docs(string code) => null; // docs site not wired yet

    private static ApiError Err(string code, string category, string message, bool retryable = false,
        IReadOnlyList<FieldError>? fieldErrors = null, IReadOnlyDictionary<string, object?>? details = null,
        long? retryAfterSeconds = null)
        => new(code, category, message, retryable, fieldErrors ?? Array.Empty<FieldError>(), details, retryAfterSeconds, Docs(code));

    public static ApiError ValidationFailed(IReadOnlyList<FieldError> fields) =>
        Err(ErrorCodes.ValidationFailed, "validation", "One or more validation errors occurred.", fieldErrors: fields);

    public static ApiError MalformedJson() => Err(ErrorCodes.RequestMalformedJson, "validation", "The request body is not valid JSON or cannot be bound to the request model.");
    public static ApiError InvalidMonth(string message) => Err(ErrorCodes.RequestInvalidMonth, "validation", message);
    public static ApiError UnsupportedMediaType() => Err(ErrorCodes.RequestUnsupportedMediaType, "validation", "A JSON endpoint received a non-JSON content type.");
    public static ApiError PayloadTooLarge() => Err(ErrorCodes.RequestPayloadTooLarge, "validation", "The request body exceeds the server limit.");
    public static ApiError MethodNotAllowed() => Err(ErrorCodes.RequestMethodNotAllowed, "validation", "The HTTP verb is not supported for an existing route.");
    public static ApiError RouteNotFound() => Err(ErrorCodes.RequestRouteNotFound, "not_found", "No endpoint matches the requested /api path.");
    public static ApiError Forbidden() => Err(ErrorCodes.AuthorizationForbidden, "authorization", "The caller is authenticated but not allowed to perform this action.");

    public static ApiError InvalidCredentials() => Err(ErrorCodes.AuthInvalidCredentials, "authentication", "Invalid email or password.");
    public static ApiError TokenInvalid() => Err(ErrorCodes.AuthTokenInvalid, "authentication", "The bearer token is missing, expired or malformed.");
    public static ApiError ProfileMissing() => Err(ErrorCodes.AuthProfileMissing, "conflict", "This account has no Cashman profile.");
    public static ApiError UserNotFound() => Err(ErrorCodes.AuthUserNotFound, "not_found", "User not found.");
    public static ApiError ResetTokenInvalid() => Err(ErrorCodes.AuthResetTokenInvalid, "business_rule", "Invalid or expired reset token.");
    public static ApiError PasswordIncorrect() => Err(ErrorCodes.AuthPasswordIncorrect, "business_rule", "Password is incorrect.",
        fieldErrors: new[] { new FieldError("password", "validation.invalid_value", "Password is incorrect.") });
    public static ApiError DeleteConfirmationInvalid() => Err(ErrorCodes.AuthDeleteConfirmationInvalid, "validation", "Type DELETE to confirm.",
        fieldErrors: new[] { new FieldError("confirm", "validation.invalid_value", "Type DELETE to confirm.") });

    public static ApiError ProfileNotFound() => Err(ErrorCodes.ProfileNotFound, "not_found", "Profile not found.");
    public static ApiError TransactionNotFound() => Err(ErrorCodes.TransactionNotFound, "not_found", "Transaction not found.");
    public static ApiError TransactionKindInvalid() => Err(ErrorCodes.TransactionKindInvalid, "validation", "Kind must be all, expense or income.");

    public static ApiError CategoryUnknown(string slug) => Err(ErrorCodes.CategoryUnknown, "validation", $"Unknown category '{slug}'.",
        fieldErrors: new[] { new FieldError("categorySlug", "validation.invalid_value", $"Unknown category '{slug}'.") },
        details: new Dictionary<string, object?> { ["categorySlug"] = slug });
    public static ApiError CategoryKindMismatch(string name, string kind) => Err(ErrorCodes.CategoryKindMismatch, "business_rule", $"'{name}' is a {kind} category.",
        fieldErrors: new[] { new FieldError("categorySlug", "validation.invalid_value", $"'{name}' is a {kind} category.") },
        details: new Dictionary<string, object?> { ["categoryName"] = name, ["expectedKind"] = kind });

    public static ApiError CategoryKindMismatchFromMessage(string message, string slug) => Err(ErrorCodes.CategoryKindMismatch, "business_rule", message,
        fieldErrors: new[] { new FieldError("categorySlug", "validation.invalid_value", message) },
        details: new Dictionary<string, object?> { ["categorySlug"] = slug });
    public static ApiError CategoryKindInvalid() => Err(ErrorCodes.CategoryKindInvalid, "validation", "Kind must be expense, income or all.");

    public static ApiError BudgetNotFound() => Err(ErrorCodes.BudgetNotFound, "not_found", "Budget not found.");
    public static ApiError BudgetCategoryNotFound() => Err(ErrorCodes.BudgetCategoryNotFound, "not_found", "Category not found.");
    public static ApiError BudgetCategoryKindInvalid() => Err(ErrorCodes.BudgetCategoryKindInvalid, "business_rule", "Only expense categories can have a budget.",
        fieldErrors: new[] { new FieldError("categoryId", "validation.invalid_value", "Only expense categories can have a budget.") });
    public static ApiError BudgetDuplicateCategory(string categoryName, Guid categoryId) => Err(ErrorCodes.BudgetDuplicateCategory, "conflict",
        $"{categoryName} already has a budget.", details: new Dictionary<string, object?> { ["categoryId"] = categoryId, ["categoryName"] = categoryName });

    public static ApiError GoalNotFound() => Err(ErrorCodes.GoalNotFound, "not_found", "Goal not found.");

    public static ApiError NotificationNotFound() => Err(ErrorCodes.NotificationNotFound, "not_found", "Notification not found.");
    public static ApiError NotificationIdInvalid() => Err(ErrorCodes.NotificationIdInvalid, "validation", "Notification id is invalid.",
        fieldErrors: new[] { new FieldError("id", "validation.invalid_value", "Notification id is invalid.") });
    public static ApiError NotificationScopeInvalid() => Err(ErrorCodes.NotificationScopeInvalid, "validation", "Scope must be all or unread.");

    public static ApiError Internal() => Err(ErrorCodes.ServerInternal, "server", "An internal server error occurred.", retryable: true);
    public static ApiError Unavailable() => Err(ErrorCodes.ServerUnavailable, "unavailable", "A dependency is down or the service is in maintenance.", retryable: true);
    public static ApiError GatewayTimeout() => Err(ErrorCodes.ServerGatewayTimeout, "unavailable", "An upstream or proxy timed out.", retryable: true);

    public static ApiError FromLegacy(string message, int statusCode = 400) => statusCode switch
    {
        401 => TokenInvalid(),
        403 => Forbidden(),
        404 => RouteNotFound(),
        409 => Err(ErrorCodes.RequestConflict, "conflict", message),
        >= 500 => Internal(),
        _ => Err(ErrorCodes.ValidationFailed, "validation", message)
    };
}
