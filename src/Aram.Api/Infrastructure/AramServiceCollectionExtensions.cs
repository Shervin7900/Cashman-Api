using System.Text;
using Aram.Api.Infrastructure.Persistence;
using Aram.Api.Infrastructure.Security;
using Aram.Api.Infrastructure.Services;
using Aram.Api.Infrastructure.Swagger;
using BaseApi.Infrastructure.Persistence;
using FastEndpoints;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Aram.Api.Infrastructure;

public sealed class AramApiAssemblyMarker;

public static class AramServiceCollectionExtensions
{
    private const string DevelopmentSigningKey = "aram-dev-only-signing-key-change-before-deploying-2026";

    public static IServiceCollection AddAramApi(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection") ?? "InMemory";

        // BaseApi wires ApplicationDbContext and the repository/unit-of-work over it.
        // Aram grows that model with its own tables, so the context is replaced by a subclass
        // while every base service keeps resolving the same scoped instance.
        services.RemoveAll<ApplicationDbContext>();
        services.RemoveAll<DbContextOptions<ApplicationDbContext>>();

        if (string.Equals(connectionString, "InMemory", StringComparison.OrdinalIgnoreCase))
        {
            services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase("AramDb"));
        }
        else
        {
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlServer(connectionString));
        }

        services.AddScoped<AramDbContext>();
        services.AddScoped<ApplicationDbContext>(sp => sp.GetRequiredService<AramDbContext>());

        services.Configure<IdentityOptions>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireUppercase = false;
            options.Password.RequireNonAlphanumeric = false;
        });

        var jwtKey = configuration["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(jwtKey)) jwtKey = DevelopmentSigningKey;

        services.Configure<JwtOptions>(configuration.GetSection("Jwt"));
        services.PostConfigure<JwtOptions>(options =>
        {
            if (string.IsNullOrWhiteSpace(options.Key)) options.Key = jwtKey;
        });

        services.AddAuthentication(options =>
            {
                options.DefaultScheme = JwtTokenService.Scheme;
                options.DefaultAuthenticateScheme = JwtTokenService.Scheme;
                options.DefaultChallengeScheme = JwtTokenService.Scheme;
            })
            .AddJwtBearer(JwtTokenService.Scheme, options =>
            {
                options.MapInboundClaims = true;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = configuration["Jwt:Issuer"] ?? "cashman-api",
                    ValidateAudience = true,
                    ValidAudience = configuration["Jwt:Audience"] ?? "aram-app",
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(2)
                };
            });

        services.AddSingleton<JwtTokenService>();
        services.AddScoped<ProfileService>();
        services.AddScoped<BudgetService>();
        services.AddScoped<NotificationService>();

        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "Aram API",
                Version = "v1",
                Description =
                    "Personal finance API behind the Aram app: accounts and auth, monthly ledger, budgets, " +
                    "goals, notifications, dashboard, settings and offline sync. Every amount is stored in IRR; " +
                    "foreign entries keep their entered currency, amount and IRR rate. Call an auth endpoint, " +
                    "authorize with the returned bearer token, then use the routes below."
            });

            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "JWT returned by POST /api/auth/login or POST /api/auth/register."
            });

            options.OperationFilter<AramSwaggerOperationFilter>();

            var xmlDocs = Path.Combine(AppContext.BaseDirectory, "Aram.Api.xml");
            if (File.Exists(xmlDocs)) options.IncludeXmlComments(xmlDocs, includeControllerXmlComments: true);
        });

        // BaseApi registers FastEndpoints while executing inside its own assembly.
        // Registering again with this assembly makes Aram's slices discoverable and
        // filters the base monitoring page so /api/dashboard belongs to the product.
        services.AddFastEndpoints(options =>
        {
            options.Assemblies = new[] { typeof(AramApiAssemblyMarker).Assembly };
            options.Filter = type => type != typeof(BaseApi.Features.Dashboard.DashboardEndpoint);
        });

        return services;
    }
}
