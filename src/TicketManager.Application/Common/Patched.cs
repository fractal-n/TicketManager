namespace TicketManager.Application.Common;

// Instantiate with a nullable type argument - Patched<int?>, not Patched<int>: T? erases on an
// unconstrained generic for value types, so a non-nullable T could not hold null.
//
// Only the <summary> below reaches the schema; a <remarks> here publishes to nobody, so the summary
// has to be self-contained. Which fields actually clear is stated on the PATCH operation.

/// <summary>
/// A <c>PATCH</c> field. Omit it to leave the value untouched. Sending <c>null</c> clears a field that
/// is allowed to be empty; a required one answers <c>400</c>.
/// </summary>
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
