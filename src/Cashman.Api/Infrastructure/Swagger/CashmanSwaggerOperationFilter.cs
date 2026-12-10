using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using FastEndpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Cashman.Api.Infrastructure.Swagger;

/// <summary>
/// Completes the FastEndpoints operations that Swashbuckle sees: documents query/route
/// parameters, drops the body binder GET/DELETE never use, and applies the bearer scheme.
/// </summary>
public sealed class CashmanSwaggerOperationFilter : IOperationFilter
{
    private const string SchemeName = "Bearer";

    private static readonly Lazy<Dictionary<string, string>> XmlDocs = new(LoadXmlDocs);

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        var definition = metadata.OfType<EndpointDefinition>().FirstOrDefault();
        if (definition is null) return;

        var verb = (definition.Verbs.FirstOrDefault() ?? context.ApiDescription.HttpMethod ?? "GET").ToUpperInvariant();
        var requestType = definition.ReqDtoType;
        var route = definition.Routes.FirstOrDefault() ?? string.Empty;
        var anonymous = metadata.Any(m => m is IAllowAnonymous);

        if (verb is "GET" or "HEAD")
        {
            operation.RequestBody = null;
            AddParameters(operation, context, requestType, route);
        }
        else if (verb == "DELETE")
        {
            if (IsRouteBound(requestType, route))
            {
                operation.RequestBody = null;
                AddParameters(operation, context, requestType, route);
            }
            else
            {
                // FastEndpoints binds DELETE DTOs from the JSON body when their
                // properties are not part of the route (e.g. the account confirmation).
                TrimBodyContentTypes(operation, requestType);
                AddParameters(operation, context, requestType, route, routeOnly: true);
            }
        }
        else
        {
            TrimBodyContentTypes(operation, requestType);
        }

        EnsureRouteParameters(operation, context, route);

        DocumentSecurity(operation, context, anonymous);
        DocumentResponses(operation, definition, anonymous);
    }

    private static void DocumentSecurity(OpenApiOperation operation, OperationFilterContext context, bool anonymous)
    {
        operation.Security = new List<OpenApiSecurityRequirement>();

        if (!anonymous)
        {
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(SchemeName, context.Document!)] = new List<string>()
            });
        }

        var auth = anonymous
            ? "**Authentication:** not required (public endpoint)."
            : "**Authentication:** Bearer JWT - call `POST /api/auth/login` (or register) and send `Authorization: Bearer <token>`.";

        operation.Description = string.IsNullOrWhiteSpace(operation.Description)
            ? auth
            : operation.Description.TrimEnd() + "\n\n" + auth;
    }

    private static void DocumentResponses(OpenApiOperation operation, EndpointDefinition definition, bool anonymous)
    {
        var successSummary = SummaryOf(definition.ResDtoType);

        if (operation.Responses?.TryGetValue("200", out var ok) == true && ok is OpenApiResponse okResponse)
        {
            if (definition.ResDtoType is null || definition.ResDtoType == typeof(object))
                okResponse.Description = "Raw response written directly by the endpoint (for example a CSV download); no JSON envelope.";
            else if (successSummary is not null)
                okResponse.Description = $"Success. Result envelope whose `data` is {successSummary}";
            else
                okResponse.Description = "Success. Result envelope: { isSuccess, message, errors, data, error, meta } (error is null on success).";
        }

        var descriptions = new Dictionary<string, string>
        {
            ["201"] = "Created. Result envelope with the new resource in `data` (`error` is null, `meta` included).",
            ["400"] = "Invalid request. Enveloped failure (`isSuccess:false`, `data:null`) with structured `error` (code/category/message/retryable/fieldErrors/details) and `meta`. Validation failures use `error.code=validation.failed` with `error.fieldErrors`; `message`/`errors[]` are legacy mirrors.",
            ["401"] = "Unauthorized. Enveloped failure (`auth.token_invalid` for missing/expired token, or `auth.invalid_credentials` for login). Includes `meta`.",
            ["403"] = "Forbidden. Enveloped failure (`authorization.forbidden`).",
            ["404"] = "Not found. Enveloped failure (resource/route-specific `*.not_found` / `request.route_not_found`).",
            ["409"] = "Conflict. Enveloped failure (e.g. `budget.duplicate_category`, `auth.profile_missing`).",
            ["413"] = "Payload too large. Enveloped failure (`request.payload_too_large`).",
            ["415"] = "Unsupported media type. Enveloped failure (`request.unsupported_media_type`).",
            ["429"] = "Rate limited. Enveloped failure (`request.rate_limited`, retryable) when emitted.",
            ["500"] = "Server error. Enveloped failure (`server.internal`, retryable) with `meta.requestId/traceId` for correlation."
        };

        foreach (var (status, text) in descriptions)
        {
            if (operation.Responses?.TryGetValue(status, out var response) == true && response is OpenApiResponse concrete)
                concrete.Description = text;
        }

        if (anonymous)
        {
            operation.Responses?.Remove("401");
        }
    }

    private static void TrimBodyContentTypes(OpenApiOperation operation, Type? requestType)
    {
        if (operation.RequestBody?.Content is not { } content) return;

        foreach (var key in content.Keys.Where(k => k != "application/json").ToList())
            content.Remove(key);

        if (requestType is null || requestType.GetProperties().Length == 0)
            operation.RequestBody = null;
    }

    private static void EnsureRouteParameters(OpenApiOperation operation, OperationFilterContext context, string route)
    {
        var documented = operation.Parameters?
            .Where(p => p.In == ParameterLocation.Path)
            .Select(p => p.Name)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var match in System.Text.RegularExpressions.Regex.Matches(route, @"\{([^}:]+)(?::[^}]*)?\}").Cast<System.Text.RegularExpressions.Match>())
        {
            var name = match.Groups[1].Value;
            if (documented.Contains(name)) continue;

            operation.Parameters ??= new List<IOpenApiParameter>();
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = name,
                In = ParameterLocation.Path,
                Required = true,
                Description = $"Resource identifier (`{name}`, uuid).",
                Schema = context.SchemaGenerator.GenerateSchema(typeof(Guid), context.SchemaRepository)
            });
        }
    }

    private static bool IsRouteBound(Type? requestType, string route)
    {
        if (requestType is null || requestType == typeof(EmptyRequest)) return true;

        var properties = requestType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        return properties.Length > 0 && properties.All(p => RouteHas(route, JsonNamingPolicy.CamelCase.ConvertName(p.Name)));
    }

    private static bool RouteHas(string route, string name) =>
        route.Contains("{" + name + "}", StringComparison.OrdinalIgnoreCase);

    private static void AddParameters(
        OpenApiOperation operation, OperationFilterContext context, Type? requestType, string route, bool routeOnly = false)
    {
        if (requestType is null || requestType == typeof(EmptyRequest))
            return;

        var existing = operation.Parameters?
            .Select(p => p.Name)
            .Where(n => n is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? new HashSet<string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var property in requestType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            if (existing.Contains(name)) continue;

            var inPath = RouteHas(route, name);

            if (routeOnly && !inPath) continue;

            var parameter = new OpenApiParameter
            {
                Name = name,
                In = inPath ? ParameterLocation.Path : ParameterLocation.Query,
                Required = inPath,
                Description = ParameterDescription(requestType, property.Name, inPath, property.PropertyType)
            };

            var schemaType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            parameter.Schema = context.SchemaGenerator.GenerateSchema(schemaType, context.SchemaRepository);

            operation.Parameters ??= new List<IOpenApiParameter>();
            operation.Parameters.Add(parameter);
        }
    }

    private static string ParameterDescription(Type requestType, string propertyName, bool inPath, Type propertyType)
    {
        var key = $"P:{requestType.FullName}.{propertyName}";
        if (XmlDocs.Value.TryGetValue(key, out var summary) && !string.IsNullOrWhiteSpace(summary))
            return summary;

        var typeName = Friendly(propertyType);
        return inPath
            ? $"Route identifier of the resource ({typeName})."
            : $"Optional {typeName} filter.";
    }

    private static string? SummaryOf(Type? type)
    {
        if (type is null) return null;

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(BaseApi.Domain.Common.Result<>))
            type = type.GetGenericArguments()[0];

        if (XmlDocs.Value.TryGetValue($"T:{type.FullName}", out var summary)) return summary;

        return type.Name.Replace("Dto", string.Empty) + " payload.";
    }

    private static string Friendly(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type switch
        {
            _ when type == typeof(string) => "string",
            _ when type == typeof(bool) => "boolean",
            _ when type == typeof(int) || type == typeof(long) => "integer",
            _ when type == typeof(decimal) || type == typeof(double) => "number",
            _ when type == typeof(DateTime) => "date-time",
            _ when type == typeof(Guid) => "uuid",
            _ => type.Name.ToLowerInvariant()
        };
    }

    private static Dictionary<string, string> LoadXmlDocs()
    {
        var docs = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var file in new[] { "Cashman.Api.xml", "BaseApi.xml" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, file);
            if (!File.Exists(path)) continue;

            try
            {
                var document = XDocument.Load(path);
                foreach (var member in document.Descendants("member"))
                {
                    var id = (string?)member.Attribute("name");
                    var summary = member.Element("summary")?.Value;
                    if (id is null || string.IsNullOrWhiteSpace(summary)) continue;

                    var text = string.Join(' ', summary
                        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

                    docs[id] = text;
                }
            }
            catch (Exception)
            {
                // Missing or malformed XML comments must never block Swagger generation.
            }
        }

        return docs;
    }
}
