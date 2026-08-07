using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace TicketManager.WebApi.Common;

// [AsParameters] emits Q/Type/AssigneeId though OrdinalIgnoreCase binding already accepts lowercase -
// only the document was wrong. Not [FromQuery(Name = "q")]: that attribute needs a Microsoft.AspNetCore
// assembly in Application, which ApplicationLayerTests fails the build on.
// Safe only while no parameter here has a deliberately capitalised wire name.
internal sealed class QueryParameterCasingTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        if (operation.Parameters is null)
        {
            return Task.CompletedTask;
        }

        // Concrete type, not the interface: IOpenApiParameter.Name is read-only, and OpenApiParameterReference has none of its own to change.
        foreach (var parameter in operation.Parameters.OfType<OpenApiParameter>())
        {
            if (
                parameter.In == ParameterLocation.Query
                && parameter.Name is { Length: > 0 } name
                && char.IsUpper(name[0])
            )
            {
                parameter.Name = char.ToLowerInvariant(name[0]) + name[1..];
            }
        }

        return Task.CompletedTask;
    }
}
