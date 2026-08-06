namespace TicketManager.Application.Common;

// Always instantiate with a NULLABLE type argument: Patched<string?>, Patched<int?>,
// Patched<IssuePriority?>. The nullability has to live in T itself because on an unconstrained
// generic the annotation in T? is erased for value types - so Patched<int>.Value could not hold
// null, and an explicit null would be indistinguishable from a zero.
//
// The JSON converter lives in WebApi, in PatchedJsonConverter.cs: this type is a shape, not a wire
// format. So does the OpenAPI schema, in PatchedSchemaTransformer.cs - without it this struct
// publishes as `{}` with every property marked required, which is the exact opposite of what the
// summary below promises. Both are the same decision applied twice.
//
// A // comment, not a ///, because none of the above reaches a consumer: the published schema is the
// inner type's, and the summary below is all that survives the transformer.

/// <summary>
/// A <c>PATCH</c> field. Omit it to leave the value untouched, or send it as <c>null</c> to clear it.
/// </summary>
/// <remarks>
/// Whether a null is legal for a given field is a per-field rule rather than a property of this type.
/// Every field accepts one here; the ones that cannot be cleared answer <c>400</c>.
/// </remarks>
public readonly struct Patched<T>
{
    private Patched(T value)
    {
        IsSet = true;
        Value = value;
    }

    public bool IsSet { get; }

    /// <summary>What the body carried. Meaningless unless <see cref="IsSet"/>.</summary>
    public T Value { get; }

    /// <summary>A field the request carried, whose value may itself be null.</summary>
    public static Patched<T> Sent(T value) => new(value);

    /// <summary>
    /// The value if the request mentioned this field, otherwise <paramref name="current"/>. The
    /// default of the struct is <c>IsSet = false</c>, so a property System.Text.Json never saw
    /// resolves to the current value without anything having to detect its absence.
    /// </summary>
    public T Or(T current) => IsSet ? Value : current;
}
