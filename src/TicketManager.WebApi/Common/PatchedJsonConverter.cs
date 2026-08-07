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
        // Load-bearing: at the default false, a null token never reaches Read and binds to
        // default(Patched<T>) - indistinguishable from omitted, so a PATCH could never clear a field.
        public override bool HandleNull => true;

        public override Patched<T> Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) =>
            // Legal: Patched<T> closes over an already-nullable T, invisible through this type parameter.
            Patched<T>.Sent(JsonSerializer.Deserialize<T>(ref reader, options)!);

        public override void Write(
            Utf8JsonWriter writer,
            Patched<T> value,
            JsonSerializerOptions options
        ) =>
            // Never reached: Patched<T> appears only on request contracts; a leak onto a response
            // would be a visibly wrong shape, not a 500.
            JsonSerializer.Serialize(writer, value.Value, options);
    }
}
