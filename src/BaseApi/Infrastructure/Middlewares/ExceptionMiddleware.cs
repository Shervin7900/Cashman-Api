using System;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BaseApi.Domain.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Routing;

namespace BaseApi.Infrastructure.Middlewares;

public class ExceptionMiddleware
{
    private static readonly Regex RequestIdPattern = new("^[A-Za-z0-9._-]{8,128}$", RegexOptions.Compiled);
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionMiddleware> _logger;

    public ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        EnsureRequestId(context);
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            if (context.Response.HasStarted)
            {
                _logger.LogError(ex, "Unhandled exception after response started");
                throw;
            }

            _logger.LogError(ex,
                "api.failure {Code} {Category} {StatusCode} {Method} {Route} {RequestId} {TraceId} {SpanId} {UserId}",
                "server.internal", "server", 500, context.Request.Method,
                (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? context.Request.Path.Value,
                context.Response.Headers["X-Request-Id"].ToString(),
                Activity.Current?.TraceId.ToString(), Activity.Current?.SpanId.ToString(),
                context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? context.User?.FindFirst("sub")?.Value);

            context.Response.Clear();
            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;

            var meta = BuildMeta(context);
            var error = new ApiError("server.internal", "server", "An internal server error occurred.", true,
                FieldErrors: Array.Empty<FieldError>());
            var result = Result.Failure(error, meta);

            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            await context.Response.WriteAsync(JsonSerializer.Serialize(result, options));
        }
    }

    private static void EnsureRequestId(HttpContext context)
    {
        var requestId = context.Request.Headers.TryGetValue("X-Request-Id", out var v) && RequestIdPattern.IsMatch(v.ToString().Trim())
            ? v.ToString().Trim()
            : Guid.NewGuid().ToString("N");
        context.TraceIdentifier = requestId;
        context.Response.Headers["X-Request-Id"] = requestId;
    }

    private static ApiMeta BuildMeta(HttpContext context)
    {
        var activity = Activity.Current;
        return new ApiMeta(
            RequestId: context.Response.Headers["X-Request-Id"].ToString(),
            TraceId: activity?.TraceId.ToString(),
            SpanId: activity?.SpanId.ToString(),
            ServerTime: DateTime.UtcNow,
            ApiVersion: "1");
    }
}
