using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeFieldMemoryCheckpointEncodingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FieldMemoryBytesRoundTripWithDefaultAndExplicitCheckpointReaders(bool registered)
    {
        byte[] bytes = Enumerable.Range(0, 4096).Select(index => (byte)index).ToArray();
        NativeBattleRetainedMemory memory = NativeBattleRetainedMemory.FromColdProcess();
        NativeBattleEffectMemory effects = memory.EffectMemory!;
        memory = memory with { EffectMemory = effects with { Allocations = effects.Allocations.SetItem(0, new("retained-test-buffer", bytes.ToImmutableArray())) } };
        NativeFieldEyeProcess process = new(1, memory, null);
        JsonSerializerOptions options = new() { Converters = { new JsonStringEnumConverter() } };
        if (registered)
        {
            options.Converters.Add(new ImmutableBytesJsonConverter());
        }
        JsonElement encoded = JsonSerializer.SerializeToElement(process, options);
        JsonElement data = encoded.GetProperty("Memory").GetProperty("EffectMemory").GetProperty("Allocations")[0].GetProperty("Data");
        Assert.Equal(JsonValueKind.String, data.ValueKind);
        Assert.Equal(bytes, data.GetBytesFromBase64());
        NativeFieldEyeProcess restored = encoded.Deserialize<NativeFieldEyeProcess>(options)!;
        Assert.Equal(bytes, restored.Memory.EffectMemory!.Allocations[0]!.Data);

        JsonObject legacy = JsonObject.Create(encoded)!;
        legacy["Memory"]!["EffectMemory"]!["Allocations"]![0]!["Data"] = JsonSerializer.SerializeToNode(bytes.Select(value => (int)value).ToArray());
        NativeFieldEyeProcess old = legacy.Deserialize<NativeFieldEyeProcess>(options)!;
        Assert.Equal(bytes, old.Memory.EffectMemory!.Allocations[0]!.Data);
        Assert.True(JsonElement.DeepEquals(encoded, JsonSerializer.SerializeToElement(old, options)));
        Assert.Equal(registered ? 2 : 1, options.Converters.Count);
    }

    [Fact]
    public void FieldEncodingDoesNotChangeOrdinaryRootMemoryDisplaySerialization()
    {
        NativeBattleRetainedMemory memory = NativeBattleRetainedMemory.FromColdProcess();
        NativeBattleEffectMemory effects = memory.EffectMemory!;
        memory = memory with { EffectMemory = effects with { Allocations = effects.Allocations.SetItem(0, new("retained-test-buffer", ImmutableArray.Create<byte>(1, 2, 255))) } };
        JsonElement root = JsonSerializer.SerializeToElement(memory);
        Assert.Equal(JsonValueKind.Array, root.GetProperty("EffectMemory").GetProperty("Allocations")[0].GetProperty("Data").ValueKind);
        JsonElement field = JsonSerializer.SerializeToElement(new NativeFieldEyeProcess(1, memory, null));
        Assert.Equal(JsonValueKind.String, field.GetProperty("Memory").GetProperty("EffectMemory").GetProperty("Allocations")[0].GetProperty("Data").ValueKind);
        Assert.Equal(JsonValueKind.Array, JsonSerializer.SerializeToElement(memory).GetProperty("EffectMemory").GetProperty("Allocations")[0].GetProperty("Data").ValueKind);
    }
}
