using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Memoria.AutoPlay;
using Memoria.FF7.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CompactAutoplaySaveTests
{
    [Fact]
    public void Compact_autoplay_receipts_keep_legacy_order_optional_targets_and_independent_lists()
    {
        AutoPlayUnavailableAttempt first = new("source", "destination", "guard", "older");
        AutoPlayUnavailableAttempt last = new("source", "destination", "guard", "latest", "variant");
        Ff7AutoPlayState autoplay = new();
        autoplay.Coverage.Visits.Add(new()
        {
            Visit = new("visit", "region"),
            Events =
            [
                new() { Event = new("event", AutoPlayEventKind.Interaction), UnavailableAttempts = [first, last] },
                new() { Event = new("other", AutoPlayEventKind.Interaction), UnavailableAttempts = [first] }
            ]
        });
        CombinedSessionSave saved = new() { ActiveGame = SessionGame.Ff7, Ff7 = CrossoverSaveAdapterTests.Ff7Fixture() with { AutoPlay = autoplay } };
        using MemoryStream legacy = new();
        WriteRawSave(legacy, JsonSerializer.SerializeToUtf8Bytes(saved, new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } }), packed: false);
        CombinedSessionSave expanded = CombinedSessionCodec.Read(legacy);
        using MemoryStream compact = new();
        CombinedSessionCodec.Write(compact, saved);
        compact.Position = 0;
        CombinedSessionSave restored = CombinedSessionCodec.Read(compact);
        Assert.Equal(JsonSerializer.Serialize(expanded), JsonSerializer.Serialize(restored));
        List<AutoPlayEventCoverage<Ff7AutoPlayDeferral>> events = restored.Ff7!.AutoPlay!.Coverage.Visits[0].Events;
        Assert.Equal(new[] { first, last }, events[0].UnavailableAttempts);
        Assert.Equal(last, events[0].UnavailableAttempts.Last());
        events[0].UnavailableAttempts.Clear();
        Assert.Equal(first, Assert.Single(events[1].UnavailableAttempts));
        Assert.Equal(last, autoplay.Coverage.Visits[0].Events[0].UnavailableAttempts.Last());

        compact.Position = "MEMORIA-CROSSOVER\0"u8.Length;
        using BinaryReader reader = new(compact, System.Text.Encoding.UTF8, leaveOpen: true);
        Assert.True(reader.ReadInt32() < 0);
        compact.Position += 32;
        using BrotliStream payload = new(compact, CompressionMode.Decompress, leaveOpen: true);
        JsonNode damaged = JsonNode.Parse(payload)!;
        JsonNode missingOwner = damaged.DeepClone();
        Assert.True(missingOwner["History"]!["Events"]![0]!.AsObject().Remove("Visit"));
        using MemoryStream ownerless = new();
        WriteRawSave(ownerless, JsonSerializer.SerializeToUtf8Bytes(missingOwner), packed: true);
        Assert.Throws<InvalidDataException>(() => CombinedSessionCodec.Read(ownerless));
        damaged["History"]!["Events"]![0]!["Receipts"]![0]![0] = int.MaxValue;
        using MemoryStream invalid = new();
        WriteRawSave(invalid, JsonSerializer.SerializeToUtf8Bytes(damaged), packed: true);
        Assert.Throws<InvalidDataException>(() => CombinedSessionCodec.Read(invalid));
    }

    private static void WriteRawSave(MemoryStream target, byte[] payload, bool packed)
    {
        using BinaryWriter writer = new(target, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write("MEMORIA-CROSSOVER\0"u8);
        writer.Write(packed ? -payload.Length : payload.Length);
        writer.Write(SHA256.HashData(payload));
        using (BrotliStream compressed = new(target, CompressionLevel.Fastest, leaveOpen: true))
        {
            compressed.Write(payload);
        }
        target.Position = 0;
    }

}
