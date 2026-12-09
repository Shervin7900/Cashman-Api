namespace Cashman.Api.Infrastructure.Errors;

public static class ErrorCodes
{
    public const string ValidationFailed = "validation.failed";
    public const string RequestMalformedJson = "request.malformed_json";
    public const string RequestInvalidMonth = "request.invalid_month";
    public const string RequestUnsupportedMediaType = "request.unsupported_media_type";
    public const string RequestPayloadTooLarge = "request.payload_too_large";
    public const string RequestMethodNotAllowed = "request.method_not_allowed";
    public const string RequestRouteNotFound = "request.route_not_found";
    public const string RequestRateLimited = "request.rate_limited";
    public const string RequestConflict = "request.conflict";
    public const string AuthorizationForbidden = "authorization.forbidden";
    public const string AuthInvalidCredentials = "auth.invalid_credentials";
    public const string AuthTokenInvalid = "auth.token_invalid";
    public const string AuthProfileMissing = "auth.profile_missing";
    public const string AuthUserNotFound = "auth.user_not_found";
    public const string AuthResetTokenInvalid = "auth.reset_token_invalid";
    public const string AuthPasswordIncorrect = "auth.password_incorrect";
    public const string AuthDeleteConfirmationInvalid = "auth.delete_confirmation_invalid";
    public const string ProfileNotFound = "profile.not_found";
    public const string TransactionNotFound = "transaction.not_found";
    public const string TransactionKindInvalid = "transaction.kind_invalid";
    public const string CategoryUnknown = "category.unknown";
    public const string CategoryKindMismatch = "category.kind_mismatch";
    public const string CategoryKindInvalid = "category.kind_invalid";
    public const string BudgetNotFound = "budget.not_found";
    public const string BudgetCategoryNotFound = "budget.category_not_found";
    public const string BudgetCategoryKindInvalid = "budget.category_kind_invalid";
    public const string BudgetDuplicateCategory = "budget.duplicate_category";
    public const string GoalNotFound = "goal.not_found";
    public const string NotificationNotFound = "notification.not_found";
    public const string NotificationIdInvalid = "notification.id_invalid";
    public const string NotificationScopeInvalid = "notification.scope_invalid";
    public const string ServerInternal = "server.internal";
    public const string ServerUnavailable = "server.unavailable";
    public const string ServerGatewayTimeout = "server.gateway_timeout";
}
