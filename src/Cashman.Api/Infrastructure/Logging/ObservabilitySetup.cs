using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Cashman.Api.Infrastructure.Logging;

/// <summary>
/// Wires structured logging: human-readable console for local work, compact CLEF JSON
/// to disk for the Vector pipeline, and direct ingestion into Seq.
/// </summary>
public static class ObservabilitySetup
{
    public static void AddCashmanObservability(this WebApplicationBuilder builder)
    {
        var monitoring = builder.Configuration.GetSection("Monitoring");
        var seqEnabled = monitoring.GetValue("Seq:Enabled", true);
        var seqServerUrl = monitoring["Seq:ServerUrl"];
        var seqApiKey = monitoring["Seq:ApiKey"];
        var fileEnabled = monitoring.GetValue("File:Enabled", true);
        var consoleJson = monitoring.GetValue("ConsoleJson", false);
        var logDirectory = ResolveLogDirectory(builder, monitoring["File:Directory"]);

        if (builder.Environment.IsDevelopment() && monitoring.GetValue("Seq:SelfLog", false))
        {
            Serilog.Debugging.SelfLog.Enable(Console.Error);
        }

        builder.Host.UseSerilog((context, services, logger) =>
        {
            logger
                .ReadFrom.Configuration(context.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Application", "cashman-api")
                .Enrich.WithProperty("Environment", context.HostingEnvironment.EnvironmentName)
                .Enrich.WithProperty("Host", System.Environment.MachineName);

            if (consoleJson)
            {
                logger.WriteTo.Console(new CompactJsonFormatter());
            }
            else
            {
                logger.WriteTo.Console(
                    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}");
            }

            if (fileEnabled)
            {
                Directory.CreateDirectory(logDirectory);
                logger.WriteTo.File(
                    new CompactJsonFormatter(),
                    Path.Combine(logDirectory, "cashman-api-.log"),
                    restrictedToMinimumLevel: LogEventLevel.Information,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 7,
                    shared: true,
                    fileSizeLimitBytes: 64 * 1024 * 1024,
                    rollOnFileSizeLimit: true);
            }

            if (seqEnabled && !string.IsNullOrWhiteSpace(seqServerUrl))
            {
                logger.WriteTo.Seq(
                    seqServerUrl,
                    apiKey: string.IsNullOrWhiteSpace(seqApiKey) ? null : seqApiKey);
            }
        });
    }

    private static string ResolveLogDirectory(WebApplicationBuilder builder, string? configured)
    {
        var directory = string.IsNullOrWhiteSpace(configured) ? "logs" : configured;
        return Path.IsPathRooted(directory)
            ? directory
            : Path.Combine(builder.Environment.ContentRootPath, directory);
    }
}
