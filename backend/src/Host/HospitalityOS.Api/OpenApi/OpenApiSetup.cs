using System.Text.Json.Serialization;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace HospitalityOS.Api.OpenApi;

/// <summary>
/// The API contract (conventions.md §3): an OpenAPI document generated from the Minimal API endpoints. The frontend
/// client in <c>frontend/libs/shared/api-client</c> is generated from a committed copy of it (Q5); a backend test fails
/// when the committed copy differs from what the endpoints describe, so the client cannot drift.
/// </summary>
internal static class OpenApiSetup
{
    public const string DocumentName = "v1";

    /// <summary>Configuration switch for serving the document (on in Development and in the contract test).</summary>
    public const string EnabledKey = "OpenApi:Enabled";

    public const string Route = "/openapi/{documentName}.json";

    /// <summary>
    /// The user-visible product name: the backend's single source (appsettings.json). It is not final yet; a rename is
    /// one line there, and an architecture test fails if the name appears anywhere else in <c>backend/src</c>.
    /// </summary>
    public const string ProductNameKey = "Product:Name";

    private const string BearerScheme = "Bearer";

    public static IServiceCollection AddApiContract(this IServiceCollection services, IConfiguration configuration)
    {
        var productName = configuration[ProductNameKey];
        if (string.IsNullOrWhiteSpace(productName))
        {
            throw new InvalidOperationException($"Configuration '{ProductNameKey}' is missing.");
        }

        // Numbers are JSON numbers: the web default also reads them from strings, which the document would then have to
        // describe as "integer or string" and every generated client type would inherit.
        // Enums are their names (`"BedAndBreakfast"`), never numbers: readable, safe to reorder, and the document lists them.
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        services.AddOpenApi(DocumentName, options =>
        {
            // Every ProblemDetails we answer carries a stable `code` and the `traceId` (ProblemDetailsSetup).
            options.AddSchemaTransformer((schema, context, _) =>
            {
                var type = context.JsonTypeInfo.Type;
                if (type == typeof(ProblemDetails) || type == typeof(HttpValidationProblemDetails))
                {
                    schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
                    schema.Properties[ErrorHttpMapping.CodeExtension] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        Description = "Stable error code `<area>.<snake_case>`, e.g. `auth.invalid_credentials`.",
                    };
                    schema.Properties["traceId"] = new OpenApiSchema { Type = JsonSchemaType.String };
                }

                return Task.CompletedTask;
            });

            // Descriptions come from XML doc comments and keep the source file's line endings (CRLF on a Windows checkout,
            // LF in CI); normalise them so the document is the same on every machine.
            options.AddSchemaTransformer((schema, _, _) =>
            {
                schema.Description = schema.Description?.ReplaceLineEndings("\n");
                return Task.CompletedTask;
            });
            options.AddOperationTransformer((operation, _, _) =>
            {
                operation.Summary = operation.Summary?.ReplaceLineEndings("\n");
                operation.Description = operation.Description?.ReplaceLineEndings("\n");
                return Task.CompletedTask;
            });

            // Uploads (task 3.10): an image request body is the raw file, not a base64 string — `format: binary`, so the
            // generated client takes a Blob.
            options.AddOperationTransformer((operation, _, _) =>
            {
                foreach (var (mediaType, content) in operation.RequestBody?.Content ?? new Dictionary<string, OpenApiMediaType>())
                {
                    if (mediaType.StartsWith("image/", StringComparison.Ordinal))
                    {
                        content.Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" };
                    }
                }

                return Task.CompletedTask;
            });

            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = $"{productName} API",
                    Version = DocumentName,
                    Description = $"Staff API of {productName}. Errors are RFC 9457 ProblemDetails with a stable `code`.",
                };

                // The client calls the API relative to its own origin (reverse proxy); the server URL depends on the host.
                document.Servers = [];

                // Staff access tokens (JWT bearer, ADR-0013); the refresh token travels only in the httpOnly cookie.
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[BearerScheme] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                };
                return Task.CompletedTask;
            });
        });

        return services;
    }

    /// <summary>Serves <c>/openapi/v1.json</c> when <see cref="EnabledKey"/> is set; anonymous, it describes no tenant data.</summary>
    public static IEndpointRouteBuilder MapApiContract(this IEndpointRouteBuilder endpoints, IConfiguration configuration)
    {
        if (configuration.GetValue<bool>(EnabledKey))
        {
            endpoints.MapOpenApi(Route)
                .AllowAnonymousWithoutPermission("API contract (OpenAPI document): describes endpoints, contains no tenant data.");
        }

        return endpoints;
    }
}
