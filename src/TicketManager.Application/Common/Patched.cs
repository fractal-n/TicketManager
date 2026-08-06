namespace TicketManager.Application.Common;

/// <summary>
/// A <c>PATCH</c> field that knows whether the request mentioned it. <see cref="IsSet"/> false means
/// the body omitted the property and the field is to be left alone; <see cref="IsSet"/> true with a
/// null <see cref="Value"/> means the body carried an explicit null and the field is being cleared.
/// That distinction is the whole point of the type — docs/architecture.md § Contracts promises it, and
/// a plain nullable property cannot express it.
/// </summary>
/// <remarks>
/// <para>
/// Always instantiate with a <b>nullable</b> type argument: <c>Patched&lt;string?&gt;</c>,
/// <c>Patched&lt;int?&gt;</c>, <c>Patched&lt;IssuePriority?&gt;</c>. The nullability has to live in
/// <c>T</c> itself because on an unconstrained generic the annotation in <c>T?</c> is erased for value
/// types — so <c>Patched&lt;int&gt;.Value</c> could not hold null, and an explicit null would be
/// indistinguishable from a zero.
/// </para>
/// <para>
/// Whether a null is <i>legal</i> for a given field is a validation question rather than a type one.
/// Every field accepts one here; the service rejects it for the fields that cannot be cleared.
/// </para>
/// <para>The JSON converter lives in WebApi: this type is a shape, not a wire format.</para>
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
