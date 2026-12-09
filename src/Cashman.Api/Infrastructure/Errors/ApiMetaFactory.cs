using System.Diagnostics;
using System.Text.RegularExpressions;
using BaseApi.Domain.Common;
using Microsoft.AspNetCore.Http;

namespace Cashman.Api.Infrastructure.Errors;

public static class ApiMetaFactory
{
    private static readonly Regex RequestIdPattern = new("^[A-Za-z0-9._-]{8,128}$", RegexOptions.Compiled);

    public static ApiMeta From(HttpContext context)
    {
        var requestId = ResolveRequestId(context);
        context.Response.Headers["X-Request-Id"] = requestId;
        context.TraceIdentifier = requestId;

        var activity = Activity.Current;
        return new ApiMeta(
            RequestId: requestId,
            TraceId: activity?.TraceId.ToString(),
            SpanId: activity?.SpanId.ToString(),
            ServerTime: DateTime.UtcNow,
            ApiVersion: "1");
    }

    public static string ResolveRequestId(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue("X-Request-Id", out var values))
        {
            var candidate = values.ToString().Trim();
            if (RequestIdPattern.IsMatch(candidate)) return candidate;
        }
        // 32-hex id
        return Guid.NewGuid().ToString("N");
    }
}
