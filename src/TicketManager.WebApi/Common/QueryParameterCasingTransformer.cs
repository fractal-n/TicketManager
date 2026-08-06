using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace TicketManager.WebApi.Common;

// [AsParameters] names each query parameter after its C# property, so IssueQuery published Q, Type,
// AssigneeId while docs/architecture.md § API surface and every example write ?q=&type=&assigneeId=.
// Only the document was wrong - QueryCollection matches keys with OrdinalIgnoreCase, so ?q= has always
// bound to Q - but a browser reading the document is exactly who Scalar exists for.
//
// The obvious fix, [FromQuery(Name = "q")] on IssueQuery, is not available: that attribute and the
// IFromQueryMetadata behind it both live in a Microsoft.AspNetCore assembly, and IssueQuery is in
// Application, which ApplicationLayerTests forbids from binding one. A WebApi-side duplicate of the
// record was the alternative and costs nine properties kept in sync by hand.
//
// Blanket lowercasing is safe here only because no parameter in this API has a deliberately
// capitalised wire name. A future one would need this to consult the binding source instead.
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

        // Pattern-matched to the concrete type because IOpenApiParameter exposes Name as read-only -
        // it is also implemented by OpenApiParameterReference, which points at a shared component and
        // has no name of its own to change. Nothing here declares one, so a non-match is a no-op
        // rather than a case to handle.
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
