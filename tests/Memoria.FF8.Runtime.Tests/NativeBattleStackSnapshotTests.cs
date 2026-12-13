using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleStackSnapshotTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Effect31RoundTripPreservesAllRowsPointersAndRegisterKnowledge(int format)
    {
        JsonSerializerOptions options = Options(format);
        NativeBattleStackBytes stack = Stack();
        NativeBattleEffect31State source = State(stack);
        JsonElement saved = JsonSerializer.SerializeToElement(source, options);
        JsonElement payload = saved.GetProperty(Name("CallbackStack", options)).GetProperty(Name("Observations", options));
        Assert.Equal(JsonValueKind.Object, payload.ValueKind);
        Assert.Equal(1, payload.GetProperty(Name("Version", options)).GetInt32());
        NativeBattleStackBytes restored = Read(saved, options);
        restored.Validate();
        Assert.Equal(Surface(stack, options), Surface(restored, options));
        Assert.Equal(stack.Pointers, restored.Pointers);
        Assert.Contains(restored.Observations, row => row.Operation == NativeBattleStackOperation.RegisterStore && row.RegisterKnownBytes!.Value.SequenceEqual(new[] { false, true, false, false }));
        Assert.Contains(restored.Observations, row => row.Pointer is { Offset: -8 });
        Assert.Equal(stack.Observations.Count, restored.Observations.Count);
        Assert.Equal(stack.Observations.Select(row => row.Order), restored.Observations.Select(row => row.Order));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void LegacyObservationArraysStillReadWithoutChangingTheirFacts(int format)
    {
        JsonSerializerOptions options = Options(format);
        NativeBattleStackBytes stack = Stack();
        JsonObject saved = JsonSerializer.SerializeToNode(State(stack), options)!.AsObject();
        saved[Name("CallbackStack", options)] = JsonSerializer.SerializeToNode(stack, options);
        NativeBattleStackBytes restored = JsonSerializer.Deserialize<NativeBattleEffect31State>(saved.ToJsonString(), options)!.ReadCallbackStack();
        Assert.Equal(Surface(stack, options), Surface(restored, options));
        restored.Validate();
    }

    [Fact]
    public void SmallHistoriesRetainTheOrdinaryArrayRepresentation()
    {
        NativeBattleStackBytes stack = NativeBattleEffect31Stack.Begin().StoreUInt32(-0xFC, 42, 0x508420, "small history");
        JsonElement saved = JsonSerializer.SerializeToElement(State(stack));
        Assert.Equal(JsonValueKind.Array, saved.GetProperty("CallbackStack").GetProperty("Observations").ValueKind);
        Assert.Equal(Surface(stack, Options(0)), Surface(Read(saved, Options(0)), Options(0)));
    }

    [Fact]
    public void TwoRestoredWritersCannotChangeAnEarlierIndependentSnapshot()
    {
        JsonSerializerOptions options = Options(1);
        NativeBattleStackBytes source = Stack();
        JsonElement saved = JsonSerializer.SerializeToElement(State(source), options);
        string before = Surface(source, options);
        NativeBattleStackBytes left = Read(saved, options);
        NativeBattleStackBytes right = Read(saved, options);
        left = left.StoreUInt32(-0xDC, 0x11223344, 0x508424, "left branch");
        right = right.StoreUInt32(-0xDC, 0x55667788, 0x508424, "right branch");
        left.Validate();
        right.Validate();
        Assert.Equal(0x11223344u, left.ReadUInt32(-0xDC));
        Assert.Equal(0x55667788u, right.ReadUInt32(-0xDC));
        Assert.Equal(before, Surface(source, options));
        Assert.Equal(before, Surface(Read(saved, options), options));
        Assert.Equal(source.Observations.Count + 1, left.Observations.Count);
        Assert.Equal(source.Observations.Count + 1, right.Observations.Count);
    }

    [Fact]
    public void CachedPayloadDoesNotRootItsImmutableHistoryOwner()
    {
        (WeakReference owner, JsonElement saved) = SaveWeakHistory();
        for (int attempt = 0; attempt < 3 && owner.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(owner.IsAlive);
        Assert.Equal(Stack().Observations.Count, Read(saved, Options(0)).Observations.Count);
        GC.KeepAlive(saved);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void InvalidPackedPayloadsFailClosed(int corruption)
    {
        JsonObject saved = JsonSerializer.SerializeToNode(State(Stack()))!.AsObject();
        JsonObject payload = saved["CallbackStack"]!["Observations"]!.AsObject();
        byte[] data = Convert.FromBase64String(payload["Data"]!.GetValue<string>());
        switch (corruption)
        {
            case 0:
                payload["Version"] = 2;
                break;
            case 1:
                payload["Count"] = int.MaxValue;
                break;
            case 2:
                data = data[..^1];
                break;
            case 3:
                data = [.. data, 0];
                break;
            case 4:
                data[0] = 255;
                break;
            case 5:
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(13, 4), int.MaxValue);
                break;
            case 6:
                data[17] = 9;
                break;
            case 7:
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(22, 4), int.MaxValue);
                break;
            default:
                data[26] = 16;
                break;
        }
        payload["Data"] = Convert.ToBase64String(data);
        Exception? error = Record.Exception(() => JsonSerializer.Deserialize<NativeBattleEffect31State>(saved.ToJsonString()));
        Assert.True(error is JsonException or InvalidDataException, error?.ToString() ?? "Corrupt payload was accepted.");
    }

    [Fact]
    public void InvalidLegacyRowsAndInvalidWriterOrdersRemainRejected()
    {
        NativeBattleStackBytes stack = Stack();
        JsonObject saved = JsonSerializer.SerializeToNode(State(stack))!.AsObject();
        JsonObject legacy = JsonSerializer.SerializeToNode(stack)!.AsObject();
        legacy["Observations"]![0]!.AsObject().Remove("Instruction");
        saved["CallbackStack"] = legacy;
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NativeBattleEffect31State>(saved.ToJsonString()));
        NativeBattleStackObservation changed = stack.Observations[0] with { Order = 2 };
        NativeBattleStackBytes invalid = stack with { Observations = stack.Observations.SetItem(0, changed) };
        Assert.Throws<InvalidDataException>(() => JsonSerializer.SerializeToElement(State(invalid)));
    }

    [Fact]
    public void RepeatedPublicationSharesTheEncodedPayloadButKeepsIndependentDocuments()
    {
        NativeBattleStackBytes stack = Stack();
        NativeBattleEffect31State state = State(stack);
        _ = JsonSerializer.SerializeToElement(state);
        long before = GC.GetAllocatedBytesForCurrentThread();
        JsonElement first = JsonSerializer.SerializeToElement(state);
        JsonElement second = JsonSerializer.SerializeToElement(state with { CallbackStack = stack with { FirstOffset = stack.FirstOffset } });
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        string legacy = JsonSerializer.Serialize(stack);
        Assert.True(allocated < legacy.Length * 4L, $"Repeated compact publications allocated {allocated} bytes for {legacy.Length} legacy characters.");
        Assert.Equal(Surface(Read(first, Options(0)), Options(0)), Surface(Read(second, Options(0)), Options(0)));
        FieldInfo parent = typeof(JsonElement).GetField("_parent", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.NotSame(parent.GetValue(first), parent.GetValue(second));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Owner, JsonElement Saved) SaveWeakHistory()
    {
        NativeBattleStackBytes stack = Stack();
        return (new(stack.Observations), JsonSerializer.SerializeToElement(State(stack)));
    }

    private static NativeBattleEffect31State State(NativeBattleStackBytes stack) => NativeBattleStorageSnapshots.Capture(NativeBattleEffect31State.FromColdProcess() with { CallbackStack = stack });
    private static NativeBattleStackBytes Read(JsonElement saved, JsonSerializerOptions options) => saved.Deserialize<NativeBattleEffect31State>(options)!.ReadCallbackStack();
    private static string Surface(NativeBattleStackBytes stack, JsonSerializerOptions options) => JsonSerializer.Serialize(stack, options);
    private static string Name(string name, JsonSerializerOptions options) => options.PropertyNamingPolicy?.ConvertName(name) ?? name;

    private static JsonSerializerOptions Options(int format)
    {
        JsonSerializerOptions options = new();
        if (format > 0)
        {
            options.IncludeFields = true;
            options.Converters.Add(new JsonStringEnumConverter());
            options.Converters.Add(new ImmutableBytesJsonConverter());
        }
        if (format == 2)
        {
            options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        }
        return options;
    }

    private static NativeBattleStackBytes Stack()
    {
        NativeBattleStackBytes stack = NativeBattleEffect31Stack.Begin();
        for (int index = 0; index < 256; index++)
        {
            stack = stack.StoreUInt32(-0xFC, (uint)index, 0x508420, "repeated physical store");
        }
        return stack.StoreUInt64(-0xF8, 0xFFEEDDCCBBAA9988, 0xF0842123, "wide signed-offset store")
            .StorePointer(-0xF4, new(NativeBattleStackPointerKind.Frame, "retained physical owner", -8), 0x508422, "symbolic pointer store")
            .StoreRegister32(-0xEC, 0x1200, 2, 0x508423, "partly known register")
            .Invalidate(-0xE8, 8, 0x508424, "unknown range");
    }
}
