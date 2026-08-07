using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using TicketManager.Application.Common;

namespace TicketManager.WebApi.Common;

// Without this, every Patched<T> publishes as `{}` and Scalar renders the PATCH body as four
// mandatory typeless fields. -> docs/architecture.md § Contracts.
internal sealed class PatchedSchemaTransformer : IOpenApiSchemaTransformer
{
    public async Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var type = context.JsonTypeInfo.Type;

        if (IsPatched(type))
        {
            var inner = await context.GetOrCreateSchemaAsync(
                type.GetGenericArguments()[0],
                cancellationToken: cancellationToken
            );

            CopyShape(inner, schema);

            return;
        }

        if (schema.Required is not { Count: > 0 })
        {
            return;
        }

        // Matched on the JSON property name, not the CLR one - `required` lists wire (camelCase) names.
        foreach (var property in context.JsonTypeInfo.Properties)
        {
            if (IsPatched(property.PropertyType))
            {
                schema.Required.Remove(property.Name);
            }
        }
    }

    private static bool IsPatched(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Patched<>);

    // Field by field, not by reassigning the OpenApiSchema instance, which the caller would discard.
    private static void CopyShape(IOpenApiSchema source, OpenApiSchema target)
    {
        // Null in the OR matters only for Patched<string?>, whose reference-nullability annotation is erased.
        target.Type = source.Type is { } type ? type | JsonSchemaType.Null : source.Type;
        target.Format = source.Format;
        target.Enum = source.Enum;
        target.Items = source.Items;
        target.Properties = source.Properties;
    }
}
