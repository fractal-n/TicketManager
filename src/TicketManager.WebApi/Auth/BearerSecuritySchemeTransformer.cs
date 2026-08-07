using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace TicketManager.WebApi.Auth;

// AddOpenApi describes routes, not authentication. Without this the document has no security scheme,
// so Scalar has no auth control to pre-populate - the token on the startup line has nowhere to go.
internal sealed class BearerSecuritySchemeTransformer : IOpenApiDocumentTransformer
{
    internal const string SchemeName = "Bearer";

    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();

        document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Paste a token from scripts/token.ps1, or the one on the startup line.",
        };

        return Task.CompletedTask;
    }
}
