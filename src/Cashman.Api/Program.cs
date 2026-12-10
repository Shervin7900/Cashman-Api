using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using BaseApi.Domain.Common;
using BaseApi.Extensions;
using Cashman.Api.Infrastructure;
using Cashman.Api.Infrastructure.Errors;
using Cashman.Api.Infrastructure.Logging;
using Cashman.Api.Infrastructure.Persistence;
using FastEndpoints;
using Sentry;
using Serilog;
using Serilog.Events;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Serilog console + compact JSON file (Vector) + Seq ingestion.
    builder.AddCashmanObservability();

    builder.WebHost.UseSentry(options =>
    {
        options.Dsn = builder.Configuration["Sentry:Dsn"] ?? string.Empty;
        options.TracesSampleRate =
            double.TryParse(builder.Configuration["Sentry:TracesSampleRate"], out var rate) ? rate : 0.1;
        options.AttachStacktrace = true;
    });

    // IdentityServer, Identity, SQL/Mongo/Redis units of work, health checks, metrics,
    // Swagger, CORS, FastEndpoints, validation and the base middlewares.
    builder.Services.AddBaseInfrastructure(builder.Configuration);

    // Cashman's bounded context, JWT auth, and feature slices.
    builder.Services.AddCashmanApi(builder.Configuration);

    var app = builder.Build();

    app.UseSerilogRequestLogging(options =>
    {
        options.MessageTemplate =
            "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0} ms";
        options.GetLevel = (httpContext, _, exception) =>
        {
            if (exception is not null) return LogEventLevel.Error;

            var path = httpContext.Request.Path;
            if (path.StartsWithSegments("/health")
                || path.StartsWithSegments("/api/health")
                || path.StartsWithSegments("/swagger")
                || path.StartsWithSegments("/metrics")
                || path.StartsWithSegments("/favicon"))
            {
                return LogEventLevel.Debug;
            }

            return LogEventLevel.Information;
        };
        options.EnrichDiagnosticContext = (diagnostics, httpContext) =>
        {
            diagnostics.Set("RequestHost", httpContext.Request.Host.Value);
            diagnostics.Set("RequestScheme", httpContext.Request.Scheme);
            diagnostics.Set("RequestId", httpContext.TraceIdentifier);

            if (Activity.Current is { } activity)
            {
                diagnostics.Set("TraceId", activity.TraceId.ToString());
                diagnostics.Set("SpanId", activity.SpanId.ToString());
            }

            if (httpContext.User.Identity?.IsAuthenticated == true)
            {
                var userId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                             ?? httpContext.User.FindFirst("sub")?.Value;
                if (!string.IsNullOrWhiteSpace(userId)) diagnostics.Set("UserId", userId);
            }
        };
    });

    // Ensure X-Request-Id is present early (ExceptionMiddleware also enforces this).
    app.Use(async (ctx, next) =>
    {
        var rid = ApiMetaFactory.ResolveRequestId(ctx);
        ctx.TraceIdentifier = rid;
        ctx.Response.Headers["X-Request-Id"] = rid;
        await next();
    });

    app.UseBaseInfrastructure("Cashman API", "Cashman personal finance API", c =>
    {
        c.Serializer.Options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        c.Errors.ProducesMetadataType = typeof(Result<object>);
        c.Errors.ResponseBuilder = (failures, ctx, statusCode) =>
        {
            var fields = FieldErrorMapper.FromFailures(failures);
            return Result<object>.Failure(ApiErrors.ValidationFailed(fields));
        };
        c.Serializer.ResponseSerializer = (rsp, dto, contentType, jsonCtx, ct) =>
        {
            if (dto is Result result)
            {
                result.Meta ??= ApiMetaFactory.From(rsp.HttpContext);
                rsp.HttpContext.Response.Headers["X-Request-Id"] = result.Meta.RequestId;
                if (!result.IsSuccess && result.Error is { } error)
                {
                    var status = rsp.HttpContext.Response.StatusCode >= 400
                        ? rsp.HttpContext.Response.StatusCode
                        : StatusCodeFor(error);
                    ApiFailureLog.Write(rsp.HttpContext, error, status);
                }
            }
            rsp.ContentType = contentType;
            var options = jsonCtx?.Options ?? c.Serializer.Options;
            return JsonSerializer.SerializeAsync(rsp.Body, dto, dto?.GetType() ?? typeof(object), options, ct);
        };
    });

    await CashmanDbSeeder.InitializeAsync(app.Services);

    app.Lifetime.ApplicationStarted.Register(() =>
        Log.Information("Cashman API started on {Urls}", string.Join(", ", app.Urls)));

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Cashman API terminated unexpectedly");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

static int StatusCodeFor(ApiError error) => error.Code switch
{
    ErrorCodes.AuthInvalidCredentials or ErrorCodes.AuthTokenInvalid => 401,
    ErrorCodes.AuthorizationForbidden => 403,
    ErrorCodes.ProfileNotFound or ErrorCodes.TransactionNotFound or ErrorCodes.BudgetNotFound
        or ErrorCodes.BudgetCategoryNotFound or ErrorCodes.GoalNotFound or ErrorCodes.NotificationNotFound
        or ErrorCodes.AuthUserNotFound or ErrorCodes.RequestRouteNotFound => 404,
    ErrorCodes.RequestMethodNotAllowed => 405,
    ErrorCodes.BudgetDuplicateCategory or ErrorCodes.AuthProfileMissing or ErrorCodes.RequestConflict => 409,
    ErrorCodes.RequestPayloadTooLarge => 413,
    ErrorCodes.RequestUnsupportedMediaType => 415,
    ErrorCodes.RequestRateLimited => 429,
    ErrorCodes.ServerInternal => 500,
    ErrorCodes.ServerUnavailable => 503,
    ErrorCodes.ServerGatewayTimeout => 504,
    _ => 400
};

public partial class Program;
