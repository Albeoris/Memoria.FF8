using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed class NativeBattleEffectArenaJsonConverter : JsonConverter<NativeBattleEffectArena>
{
    public override NativeBattleEffectArena Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => ReadSnapshot(ref reader, options);
    public override void Write(Utf8JsonWriter writer, NativeBattleEffectArena value, JsonSerializerOptions options) => WriteSnapshot(writer, value, options);

    internal static NativeBattleEffectArenaSnapshot ReadSnapshot(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        // Read from the current UTF-8 input without copying the entire arena into a second DOM.
        Snapshot saved = JsonSerializer.Deserialize<Snapshot>(ref reader, options) ?? throw new JsonException("Missing native arena snapshot.");
        NativeBattleEffectArenaSnapshot snapshot = NativeBattleEffectArena.CreateSnapshot(saved.Regions, saved.UnknownRegions, saved.ResourcePointers, saved.LogicalLength);
        if (saved.TextureFiles is { } textureFiles)
        {
            snapshot = snapshot with { TextureFiles = textureFiles };
            snapshot.Validate();
        }
        return snapshot.WithStorageReference(saved.StorageReference);
    }

    internal static void WriteSnapshot(Utf8JsonWriter writer, NativeBattleEffectArena value, JsonSerializerOptions options)
    {
        if (!value.IsSnapshot)
        {
            throw new InvalidOperationException("Working arena serialization requires an explicit detached capture.");
        }
        value.Validate();
        writer.WriteStartObject();
        if (value.LogicalLength != NativeBattleEffectArena.Length)
        {
            writer.WriteNumber(PropertyName("LogicalLength", options), value.LogicalLength);
        }
        writer.WritePropertyName(PropertyName("Regions", options));
        JsonSerializer.Serialize(writer, value.Regions, options);
        writer.WritePropertyName(PropertyName("UnknownRegions", options));
        JsonSerializer.Serialize(writer, value.UnknownRegions, options);
        if (value.ResourcePointers is { } pointers)
        {
            writer.WritePropertyName(PropertyName("ResourcePointers", options));
            JsonSerializer.Serialize(writer, pointers, options);
        }
        if (value.TextureFiles is { } textureFiles)
        {
            writer.WritePropertyName(PropertyName("TextureFiles", options));
            JsonSerializer.Serialize(writer, textureFiles, options);
        }
        if (value.StorageReference is { } reference)
        {
            writer.WritePropertyName(PropertyName("StorageReference", options));
            JsonSerializer.Serialize(writer, reference, options);
        }
        writer.WriteEndObject();
    }

    private static string PropertyName(string name, JsonSerializerOptions options) => options.PropertyNamingPolicy?.ConvertName(name) ?? name;

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
    private sealed class Snapshot
    {
        [JsonRequired]
        public ImmutableArray<NativeBattleEffectMemoryRegion> Regions { get; init; }
        public ImmutableArray<NativeBattleEffectUnknownRegion> UnknownRegions { get; init; } = [];
        public ImmutableDictionary<int, NativeBattleResourcePointer?>? ResourcePointers { get; init; }
        [JsonNumberHandling(JsonNumberHandling.Strict)]
        public int LogicalLength { get; init; } = NativeBattleEffectArena.Length;
        public ImmutableArray<NativeBattleTextureFileSource>? TextureFiles { get; init; }
        public NativeBattleStorageReference? StorageReference { get; init; }
    }
}

public sealed class NativeBattleEffectArenaSnapshotJsonConverter : JsonConverter<NativeBattleEffectArenaSnapshot>
{
    public override NativeBattleEffectArenaSnapshot Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => NativeBattleEffectArenaJsonConverter.ReadSnapshot(ref reader, options);
    public override void Write(Utf8JsonWriter writer, NativeBattleEffectArenaSnapshot value, JsonSerializerOptions options) => NativeBattleEffectArenaJsonConverter.WriteSnapshot(writer, value, options);
}
