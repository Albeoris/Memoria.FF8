using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria;

/// <summary>Resolves an optional payload's full serialization contract only when its value is present.</summary>
internal sealed class DeferredJsonConverter<T>(JsonSerializerOptions valueOptions) : JsonConverter<T> where T : class
{
    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => JsonSerializer.Deserialize<T>(ref reader, valueOptions);

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, valueOptions);
}
