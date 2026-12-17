using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class SnapshotBufferTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LargeFieldDocumentsKeepWriterChunksBoundedAndPreserveEncoding(bool indent)
    {
        JsonElement scene = JsonSerializer.SerializeToElement(Enumerable.Repeat("Hello <garden> 日本語", 30000));
        GameState state = GameSession.CreateColdProcess().State with { EventState = scene };
        JsonSerializerOptions options = new() { WriteIndented = indent, Converters = { new ImmutableBytesJsonConverter() } };
        using RecordingStream output = new();
        SnapshotStorage.WritePayload(output, state, options);

        byte[] expected = JsonSerializer.SerializeToUtf8Bytes(state, options);
        Assert.True(output.GetBuffer().AsSpan(0, (int)output.Length).SequenceEqual(expected));
        Assert.True(output.MaximumWrite <= 65536, $"Largest write was {output.MaximumWrite} bytes.");
    }

    [Theory]
    [InlineData(0, 64)]
    [InlineData(96, 96)]
    public void EmbeddedDocumentHonorsSerializerDepthLimit(int maxDepth, int nestedArrays)
    {
        using JsonDocument document = JsonDocument.Parse(new string('[', nestedArrays) + new string(']', nestedArrays), new JsonDocumentOptions { MaxDepth = nestedArrays });
        GameState state = GameSession.CreateColdProcess().State with { EventState = document.RootElement };
        JsonSerializerOptions options = new() { MaxDepth = maxDepth };
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize(Stream.Null, state, options));
        Assert.Throws<JsonException>(() => SnapshotStorage.WritePayload(Stream.Null, state, options));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12287)]
    [InlineData(12288)]
    [InlineData(12289)]
    [InlineData(65537)]
    public void BinaryChunksPreserveOneBase64StringAndItsPadding(int length)
    {
        byte[] bytes = new byte[length];
        new Random(7).NextBytes(bytes);
        JsonSerializerOptions options = new() { Converters = { new ImmutableBytesJsonConverter() } };
        string encoded = JsonSerializer.Serialize(bytes.ToImmutableArray(), options);
        Assert.Equal(JsonSerializer.Serialize(bytes), encoded);
        Assert.True(bytes.AsSpan().SequenceEqual(JsonSerializer.Deserialize<ImmutableArray<byte>>(encoded, options).AsSpan()));
    }

    [Fact]
    public void ArenaReaderKeepsHistoricalDefaultsAndRequiresAnExplicitRegionOwner()
    {
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web);
        const string legacy = """{"REGIONS":[{"offset":2,"data":[1,2,3]}],"unknownField":true}""";
        NativeBattleEffectArenaSnapshot arena = JsonSerializer.Deserialize<NativeBattleEffectArenaSnapshot>(legacy, options)!;
        Assert.Equal(NativeBattleEffectArena.Length, arena.LogicalLength);
        Assert.Empty(arena.UnknownRegions);
        Assert.Equal(new byte[] { 1, 2, 3 }, Assert.Single(arena.Regions).Data.ToArray());
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NativeBattleEffectArena>("{}", options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NativeBattleEffectArena>("""{"regions":[],"logicalLength":"128"}""", options));
    }

    [Fact]
    public void RejectedChunkIsNeverRetriedOnDispose()
    {
        JsonElement scene = JsonSerializer.SerializeToElement(Enumerable.Repeat("garden", 30000));
        GameState state = GameSession.CreateColdProcess().State with { EventState = scene };
        using RejectingStream output = new();
        IOException error = Assert.Throws<IOException>(() => SnapshotStorage.WritePayload(output, state, new()));
        Assert.Same(output.Failure, error);
        Assert.Equal(1, output.Attempts);
    }

    private sealed class RejectingStream : MemoryStream
    {
        public IOException Failure { get; } = new("Storage full.");
        public int Attempts { get; private set; }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Attempts++;
            throw Failure;
        }
    }

    private sealed class RecordingStream : MemoryStream
    {
        public int MaximumWrite { get; private set; }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            MaximumWrite = Math.Max(MaximumWrite, buffer.Length);
            base.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            MaximumWrite = Math.Max(MaximumWrite, count);
            base.Write(buffer, offset, count);
        }
    }
}
