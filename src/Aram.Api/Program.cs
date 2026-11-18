using System.Diagnostics;
using System.Security.Claims;
using Aram.Api.Infrastructure;
using Aram.Api.Infrastructure.Logging;
using Aram.Api.Infrastructure.Persistence;
using BaseApi.Extensions;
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
    builder.AddAramObservability();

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

    // Aram's bounded context, JWT auth, and feature slices.
    builder.Services.AddAramApi(builder.Configuration);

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

    app.UseBaseInfrastructure("Aram API", "Aram personal finance API");

    await AramDbSeeder.InitializeAsync(app.Services);

    app.Lifetime.ApplicationStarted.Register(() =>
        Log.Information("Aram API started on {Urls}", string.Join(", ", app.Urls)));

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Aram API terminated unexpectedly");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

public partial class Program;
