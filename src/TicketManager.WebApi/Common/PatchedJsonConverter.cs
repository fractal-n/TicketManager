using System.Text.Json;
using System.Text.Json.Serialization;
using TicketManager.Application.Common;

namespace TicketManager.WebApi.Common;

/// <summary>
/// Binds <see cref="Patched{T}"/>, so a JSON property that is absent stays unset while a property
/// present as <c>null</c> is recorded as sent-and-null. In WebApi rather than beside the type: a
/// converter is how a shape is expressed on the wire, and Application holds no HTTP concerns.
/// </summary>
internal sealed class PatchedJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType
        && typeToConvert.GetGenericTypeDefinition() == typeof(Patched<>);

    public override JsonConverter CreateConverter(
        Type typeToConvert,
        JsonSerializerOptions options
    ) =>
        (JsonConverter)
            Activator.CreateInstance(
                typeof(PatchedJsonConverter<>).MakeGenericType(
                    typeToConvert.GetGenericArguments()[0]
                )
            )!;

    private sealed class PatchedJsonConverter<T> : JsonConverter<Patched<T>>
    {
        // The load-bearing line in this file. Left at its default, System.Text.Json handles a null
        // token itself and never calls Read, so a property sent as null binds to default(Patched<T>) -
        // IsSet false - which is exactly the state an *omitted* property produces. The two cases the
        // type exists to distinguish would collapse into one, silently, and a PATCH could never clear
        // a field.
        public override bool HandleNull => true;

        public override Patched<T> Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) =>
            // The suppression asserts nothing: Patched<T> is contracted to be instantiated with an
            // already-nullable T, so T? and T are the same type here and a null is a legal value. The
            // compiler cannot see that through an unconstrained type parameter.
            Patched<T>.Sent(JsonSerializer.Deserialize<T>(ref reader, options)!);

        public override void Write(
            Utf8JsonWriter writer,
            Patched<T> value,
            JsonSerializerOptions options
        ) =>
            // Never reached: Patched<T> appears only on request contracts. Implemented as the obvious
            // thing rather than throwing, so if one ever leaks onto a response it is a visibly wrong
            // shape rather than a 500 during serialisation.
            JsonSerializer.Serialize(writer, value.Value, options);
    }
}
