using BaseApi.Infrastructure.Persistence;
using BaseApi.Domain.Entities;
using FastEndpoints;
using FastEndpoints.Swagger;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Text.Json;

namespace BaseApi.Extensions;

public static class BaseApiExtensions
{
    public static IServiceCollection AddBaseInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection") 
            ?? "Server=(localdb)\\mssqllocaldb;Database=BaseStore;Trusted_Connection=True;MultipleActiveResultSets=true";
        var redisConnectionString = configuration.GetConnectionString("Redis") ?? "localhost:6379";
        var mongoConnectionString = configuration.GetConnectionString("Mongo") ?? "mongodb://localhost:27017/BaseStore";

        services.AddDatabaseContext(connectionString);
        services.AddMongoPersistence(mongoConnectionString);
        services.AddIdentityAndIdentityServer(useInMemoryStores: connectionString == "InMemory");
        services.AddAdvancedCaching(redisConnectionString);
        services.AddSystematicHealthChecks(connectionString, redisConnectionString, mongoConnectionString);
        services.AddVectorMetrics();
        services.AddSwaggerDocumentation();
        services.AddHttpClient();

        services.AddControllers();
        services.AddEndpointsApiExplorer();
        services.AddFastEndpoints();
        services.SwaggerDocument();

        // New Base Infrastructure Needs
        services.AddStandardCors();
        services.AddApiVersioningConfig();
        services.AddStandardCompression();
        
        // Registering standard assemblies (calling project's calling assembly)
        var assembly = System.Reflection.Assembly.GetCallingAssembly();
        services.AddAutoMapperConfig(assembly);
        services.AddFluentValidationConfig(assembly);

        return services;
    }

    public static IApplicationBuilder UseBaseInfrastructure(this WebApplication app, string apiName = "Base API", string apiTitle = "Base API - API & Dashboards", Action<FastEndpoints.Config>? configureEndpoints = null)
    {
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint("/swagger/v1/swagger.json", $"{apiName} v1");
                options.RoutePrefix = "swagger";
                options.DocumentTitle = apiTitle;
            });
        }

        app.UseCors("DefaultCors");
        app.UseResponseCompression();
        
        // Base Middlewares
        app.UseMiddleware<Infrastructure.Middlewares.ExceptionMiddleware>();
        app.UseMiddleware<Infrastructure.Middlewares.PerformanceMiddleware>();
        app.UseMiddleware<Infrastructure.Middlewares.LoggingMiddleware>();

        app.UseHttpsRedirection();
        app.UseStatusCodePages(async ctx =>
        {
            var res = ctx.HttpContext.Response;
            if (res.HasStarted || res.ContentLength > 0) return;
            var (code, category, message, retryable) = res.StatusCode switch
            {
                401 => ("auth.token_invalid", "authentication", "The bearer token is missing, expired or malformed.", false),
                403 => ("authorization.forbidden", "authorization", "The caller is authenticated but not allowed to perform this action.", false),
                404 => ("request.route_not_found", "not_found", "No endpoint matches the requested /api path.", false),
                405 => ("request.method_not_allowed", "validation", "The HTTP verb is not supported for an existing route.", false),
                413 => ("request.payload_too_large", "validation", "The request body exceeds the server limit.", false),
                415 => ("request.unsupported_media_type", "validation", "A JSON endpoint received a non-JSON content type.", false),
                _ => ((string?)null, null, null, false)
            };
            if (code is null) return;
            if (res.StatusCode == 401) res.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
            res.ContentType = "application/json; charset=utf-8";
            var requestId = ctx.HttpContext.Response.Headers["X-Request-Id"].ToString();
            if (string.IsNullOrWhiteSpace(requestId)) requestId = ctx.HttpContext.TraceIdentifier;
            var meta = new BaseApi.Domain.Common.ApiMeta(requestId, System.Diagnostics.Activity.Current?.TraceId.ToString(), System.Diagnostics.Activity.Current?.SpanId.ToString(), DateTime.UtcNow, "1");
            var error = new BaseApi.Domain.Common.ApiError(code, category!, message!, retryable, Array.Empty<BaseApi.Domain.Common.FieldError>());
            var result = BaseApi.Domain.Common.Result<object>.Failure(error, meta);
            await res.WriteAsJsonAsync(result);
        });
        app.UseIdentityServer();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseVectorMetrics();

        app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("live"),
            ResponseWriter = async (httpContext, report) =>
            {
                httpContext.Response.ContentType = "application/json";
                var result = new
                {
                    Status = report.Status.ToString(),
                    Description = report.Status.ToString(),
                    Data = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString())
                };
                await httpContext.Response.WriteAsync(JsonSerializer.Serialize(result));
            }
        }).ShortCircuit();

        app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResponseWriter = async (httpContext, report) =>
            {
                httpContext.Response.ContentType = "application/json";
                var result = new
                {
                    Status = report.Status.ToString(),
                    Description = report.Status.ToString(),
                    Data = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString())
                };
                await httpContext.Response.WriteAsync(JsonSerializer.Serialize(result));
            }        
        }).ShortCircuit();

        app.MapHealthChecksUI(setup =>
        {
            setup.UIPath = "/health-ui";
        });

        app.MapControllers();
        app.UseFastEndpoints(c => configureEndpoints?.Invoke(c));

        return app;
    }
}
