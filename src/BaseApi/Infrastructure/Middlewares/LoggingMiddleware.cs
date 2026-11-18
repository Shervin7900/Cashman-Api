using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace BaseApi.Infrastructure.Middlewares;

public class LoggingMiddleware
{
    private const int MaxBodyBytes = 8 * 1024;
    private const int MaxLoggedBodyChars = 2 * 1024;

    private static readonly Regex SensitiveJsonValue = new(
        "(\"(?:password|currentPassword|newPassword|confirmPassword|token|refreshToken|accessToken|apiKey|secret)\"\\s*:\\s*)\"(?:[^\"\\\\]|\\\\.)*\"",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly RequestDelegate _next;
    private readonly ILogger<LoggingMiddleware> _logger;

    public LoggingMiddleware(RequestDelegate next, ILogger<LoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Serilog request logging covers method/path/status; bodies are logged only at
        // Debug and with credential-like JSON values redacted so shipped logs stay safe.
        if (_logger.IsEnabled(LogLevel.Debug)
            && context.Request.ContentLength is > 0 and <= MaxBodyBytes)
        {
            var body = await ReadRedactedBodyAsync(context.Request);
            if (body is not null)
            {
                _logger.LogDebug("{Method} {Path} request body: {Body}",
                    context.Request.Method, context.Request.Path, body);
            }
        }

        await _next(context);

        _logger.LogDebug("{Method} {Path} responded {StatusCode}",
            context.Request.Method, context.Request.Path, context.Response.StatusCode);
    }

    private static async Task<string?> ReadRedactedBodyAsync(HttpRequest request)
    {
        if (request.ContentType is null
            || !request.ContentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        request.EnableBuffering();
        using var reader = new StreamReader(
            request.Body,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: false,
            leaveOpen: true);
        var body = await reader.ReadToEndAsync();
        request.Body.Position = 0;

        if (string.IsNullOrWhiteSpace(body)) return null;

        var redacted = SensitiveJsonValue.Replace(body, "$1\"***\"");
        return redacted.Length <= MaxLoggedBodyChars
            ? redacted
            : redacted[..MaxLoggedBodyChars] + "...(truncated)";
    }
}
