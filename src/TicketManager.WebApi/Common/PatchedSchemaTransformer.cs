using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using TicketManager.Application.Common;

namespace TicketManager.WebApi.Common;

// The schema half of what PatchedJsonConverterFactory does for binding, and it is in this layer for
// the same reason: a wire format is an HTTP concern and Application holds none.
//
// Without it the served document contradicts the endpoint outright. Once a custom converter owns a
// type, System.Text.Json's schema exporter has nothing to introspect, so every Patched<T> published as
// the empty schema `{}` - and because the record's properties are non-nullable structs, all four
// landed in UpdateIssueRequest's `required`. Scalar rendered the PATCH body as four mandatory
// typeless fields, which is the exact opposite of the absent-means-untouched contract in
// docs/architecture.md § Contracts.
//
// Both halves are needed and neither implies the other: unwrapping alone leaves the properties
// required, and clearing `required` alone leaves them typeless.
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
            // The wire format is the inner type's, because that is what the converter reads and
            // writes. Resolved through the context rather than rebuilt by hand, so a nested contract
            // would come back fully described rather than as a bare type name.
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

        // Matched on the JSON property name rather than the CLR one: `required` lists names as they
        // appear on the wire, which camelCase has already been applied to.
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

    // Field by field rather than by replacing the OpenApiSchema instance, because the transformer is
    // handed the object the document already references and a reassignment here would be discarded.
    // Description is the one thing not copied: the inner type is a primitive with nothing to say,
    // while Patched<T>'s own summary explains omit-versus-null, which is the useful sentence.
    private static void CopyShape(IOpenApiSchema source, OpenApiSchema target)
    {
        // The OR exists for Patched<string?> alone, and the three instantiations reach nullability
        // three different ways. Patched<int?> closes over Nullable<int>, a real runtime type, so its
        // schema already arrives with Null in Type. A nullable enum carries no Type at all - JSON
        // Schema expresses it as an enum whose member list ends in null - so the ternary falls through
        // and the Enum copied below is what makes it nullable. Only Patched<string?> arrives wrong:
        // the reference annotation is erased, leaving plain string, so without this its schema would
        // claim null is invalid on the very fields that exist to be cleared.
        //
        // It is permissive for Title and Priority, which reject an explicit null with a 400 - and it
        // has to be, because one component schema is shared by a clearable field and a non-clearable
        // one. Which is which is a per-field rule, stated in the remarks on Patched<T>.
        target.Type = source.Type is { } type ? type | JsonSchemaType.Null : source.Type;
        target.Format = source.Format;
        target.Enum = source.Enum;
        target.Items = source.Items;
        target.Properties = source.Properties;
    }
}
