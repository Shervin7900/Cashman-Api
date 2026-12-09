using BaseApi.Domain.Common;
using Microsoft.AspNetCore.Http;
using Serilog;

namespace Cashman.Api.Infrastructure.Errors;

public static class ApiFailureLog
{
    public static void Write(HttpContext context, ApiError error, int statusCode)
    {
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText
                    ?? context.Request.Path.Value
                    ?? "unknown";
        var userId = context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                     ?? context.User?.FindFirst("sub")?.Value;
        var traceId = System.Diagnostics.Activity.Current?.TraceId.ToString();
        var spanId = System.Diagnostics.Activity.Current?.SpanId.ToString();
        var requestId = context.Response.Headers["X-Request-Id"].ToString();
        if (string.IsNullOrWhiteSpace(requestId)) requestId = context.TraceIdentifier;

        var level = statusCode >= 500 ? Serilog.Events.LogEventLevel.Error : Serilog.Events.LogEventLevel.Information;
        // never log bodies/PII
        Log.Write(level,
            "api.failure {Code} {Category} {StatusCode} {Method} {Route} {RequestId} {TraceId} {SpanId} {UserId} {Retryable} {FieldCount}",
            error.Code, error.Category, statusCode, context.Request.Method, route,
            requestId, traceId, spanId, userId, error.Retryable, error.FieldErrors?.Count ?? 0);
    }

    public static void WriteException(HttpContext context, Exception ex)
    {
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText
                    ?? context.Request.Path.Value
                    ?? "unknown";
        var userId = context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                     ?? context.User?.FindFirst("sub")?.Value;
        Log.Error(ex,
            "api.failure {Code} {Category} {StatusCode} {Method} {Route} {RequestId} {TraceId} {SpanId} {UserId} {Retryable} {FieldCount}",
            ErrorCodes.ServerInternal, "server", 500, context.Request.Method, route,
            context.TraceIdentifier, System.Diagnostics.Activity.Current?.TraceId.ToString(),
            System.Diagnostics.Activity.Current?.SpanId.ToString(), userId, true, 0);
    }
}
