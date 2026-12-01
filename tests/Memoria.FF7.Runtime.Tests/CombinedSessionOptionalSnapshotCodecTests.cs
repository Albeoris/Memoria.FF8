using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Memoria.AutoPlay;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class CombinedSessionOptionalSnapshotCodecTests
{
    private static readonly JsonSerializerOptions WireOptions = new() { Converters = { new JsonStringEnumConverter() } };
    private static ReadOnlySpan<byte> Signature => "MEMORIA-CROSSOVER\0"u8;

    public static void Run(Ff7SessionSave field)
    {
        Ff7WorldProcess world = new(0, 27, 4, new(1, "fixture", 27, 8, false, [3, 5], [], new(0, 23, 0, 7, false, -1, []), []), [new(0, X: 1536, Z: 96)], 0, true, 1, 0, null, [], 0, new(), 0, 16);
        Ff7AutoPlayState autoPlay = new() { DestinationField = 19, Status = "fixture" };
        AutoPlayEventCoverage<Ff7AutoPlayDeferral> coverage = new() { Event = new("exit", AutoPlayEventKind.Interaction) };
        autoPlay.Coverage.Visits.Add(new() { Visit = new("fixture", "fixture"), Events = [coverage] });
        CombinedSessionSave save = new() { ActiveGame = SessionGame.Ff7, Ff7 = field with { World = world, AutoPlay = autoPlay } };
        AssertPlainParity(save);

        coverage.UnavailableAttempts = [new("source", "destination", "guard", "fingerprint"), new("source", "destination", "guard", "fingerprint", "exit")];
        using MemoryStream legacy = WrapPlain(JsonSerializer.SerializeToUtf8Bytes(save, WireOptions));
        Check(JsonSerializer.Serialize(CombinedSessionCodec.Read(legacy), WireOptions) == JsonSerializer.Serialize(save, WireOptions), "Reading a plain save with uncompressed refusal receipts changed the planner state.");
        using MemoryStream packed = new();
        CombinedSessionCodec.Write(packed, save);
        byte[] bytes = packed.ToArray();
        Check(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(Signature.Length)) < 0, "The fixture did not exercise the compact container.");
        Ff7PackedAutoplayHistory history = Ff7PackedAutoplayHistory.Capture(autoPlay)!;
        JsonSerializerOptions packedOptions = new(WireOptions)
        {
            Converters = { new Ff7PackedAutoplayHistory.ReceiptConverter() },
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { OmitPackedReceipts } }
        };
        byte[] legacyPackedJson = JsonSerializer.SerializeToUtf8Bytes(new { Session = save, History = history }, packedOptions);
        using MemoryStream legacyPacked = Wrap(legacyPackedJson, packed: true);
        Check(legacyPacked.ToArray().AsSpan().SequenceEqual(bytes), "The compact codec changed the legacy JSON bytes or checksummed container.");
        using JsonDocument document = JsonDocument.Parse(Inflate(bytes));
        JsonElement row = document.RootElement.GetProperty("Session").GetProperty("Ff7").GetProperty("AutoPlay").GetProperty("Coverage").GetProperty("Visits")[0].GetProperty("Events")[0];
        Check(!row.TryGetProperty("UnavailableAttempts", out _) && document.RootElement.GetProperty("History").GetProperty("Events").GetArrayLength() == 1, "Compact receipts must be stored only in their history table.");
        packed.Position = 0;
        CombinedSessionSave restored = CombinedSessionCodec.Read(packed);
        Check(JsonSerializer.Serialize(restored, WireOptions) == JsonSerializer.Serialize(save, WireOptions), "Decoding compact receipt storage changed the world or planner state.");
        using MemoryStream rewritten = new();
        CombinedSessionCodec.Write(rewritten, restored);
        Check(rewritten.ToArray().AsSpan().SequenceEqual(bytes), "Reading then rewriting compact receipt storage changed the envelope.");

        JsonObject malformed = JsonSerializer.SerializeToNode(save, WireOptions)!.AsObject();
        malformed["Ff7"]!["World"] = new JsonArray();
        using MemoryStream invalid = WrapPlain(JsonSerializer.SerializeToUtf8Bytes(malformed));
        try
        {
            CombinedSessionCodec.Read(invalid);
            throw new InvalidOperationException("The codec accepted a malformed optional world snapshot.");
        }
        catch (InvalidDataException exception) when (exception.InnerException is JsonException)
        {
        }
    }

    private static void OmitPackedReceipts(JsonTypeInfo info)
    {
        if (info.Type == typeof(AutoPlayEventCoverage<Ff7AutoPlayDeferral>))
        {
            info.Properties.Single(property => property.Name == nameof(AutoPlayEventCoverage<Ff7AutoPlayDeferral>.UnavailableAttempts)).ShouldSerialize = static (_, _) => false;
        }
    }

    public static void RunInstalledEncounter()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed encounter codec: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        original.SetFullCombatEnabled(true);
        original.Host.StartEncounter(new(original.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(33)), 0);
        Ff7SessionSave snapshot = original.Capture();
        Check(snapshot.Battle?.FormationId == 33, "The fixture did not open the original encounter.");
        CombinedSessionSave restored = AssertPlainParity(new() { ActiveGame = SessionGame.Ff7, Ff7 = snapshot });
        using Ff7Session cold = Ff7Session.Restore(installation, restored.Ff7!);
        original.AdvanceTick(false);
        cold.AdvanceTick(false);
        Check(JsonSerializer.Serialize(original.Capture(), WireOptions) == JsonSerializer.Serialize(cold.Capture(), WireOptions), "The original encounter's next tick diverged after loading the snapshot.");
    }

    private static CombinedSessionSave AssertPlainParity(CombinedSessionSave save)
    {
        byte[] legacyJson = JsonSerializer.SerializeToUtf8Bytes(save, WireOptions);
        using MemoryStream legacy = WrapPlain(legacyJson);
        using MemoryStream current = new();
        CombinedSessionCodec.Write(current, save);
        Check(current.ToArray().AsSpan().SequenceEqual(legacy.ToArray()), "The plain codec changed the legacy JSON bytes or checksummed container.");
        CombinedSessionSave restored = CombinedSessionCodec.Read(legacy);
        Check(JsonSerializer.SerializeToUtf8Bytes(restored, WireOptions).AsSpan().SequenceEqual(legacyJson), "The plain codec changed the optional snapshots after deserialization.");
        return restored;
    }

    private static MemoryStream WrapPlain(byte[] json) => Wrap(json, packed: false);

    private static MemoryStream Wrap(byte[] json, bool packed)
    {
        MemoryStream destination = new();
        using (BinaryWriter writer = new(destination, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Signature);
            writer.Write(packed ? -json.Length : json.Length);
            writer.Write(SHA256.HashData(json));
        }
        using (BrotliStream compressed = new(destination, CompressionLevel.Optimal, leaveOpen: true))
        {
            compressed.Write(json);
        }
        destination.Position = 0;
        return destination;
    }

    private static byte[] Inflate(byte[] container)
    {
        using MemoryStream compressed = new(container, Signature.Length + sizeof(int) + 32, container.Length - Signature.Length - sizeof(int) - 32);
        using BrotliStream stream = new(compressed, CompressionMode.Decompress);
        using MemoryStream json = new();
        stream.CopyTo(json);
        return json.ToArray();
    }

    private static void Check(bool accepted, string message)
    {
        if (!accepted)
        {
            throw new InvalidOperationException(message);
        }
    }
}
