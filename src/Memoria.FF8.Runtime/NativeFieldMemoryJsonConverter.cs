using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Field checkpoints encode physical byte buffers compactly and accept older numeric buffers.</summary>
public sealed class NativeFieldMemoryJsonConverter : JsonConverter<NativeBattleRetainedMemory>
{
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> ByteOptions = new();

    public override NativeBattleRetainedMemory? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return JsonSerializer.Deserialize<NativeBattleRetainedMemory>(ref reader, WithBytes(options));
    }

    public override void Write(Utf8JsonWriter writer, NativeBattleRetainedMemory value, JsonSerializerOptions options)
    {
        JsonSerializer.Serialize(writer, value, WithBytes(options));
    }

    private static JsonSerializerOptions WithBytes(JsonSerializerOptions options)
    {
        if (options.Converters.Any(converter => converter is ImmutableBytesJsonConverter))
        {
            return options;
        }
        return ByteOptions.GetValue(options, static source => new(source) { Converters = { new ImmutableBytesJsonConverter() } });
    }
}
