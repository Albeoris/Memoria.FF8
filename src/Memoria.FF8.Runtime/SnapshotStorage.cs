using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record SaveBlockPreview(string? Name, uint? Experience, int? Level, int MaximumLevel, byte? Disc, uint? Gil, uint? NativeSerial = null);

/// <summary>Small display data; loading a selected save still validates its complete state.</summary>
public sealed record SaveSummary(SceneKind Scene, int FieldId, string FieldName, NativePlaytimeState? Playtime, int[] PartyPortraits, int? PlaceId, int? WorldX, int? WorldZ)
{
    public DateTimeOffset? SavedLocalAt { get; init; }
    public bool IsCompletedGame { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SaveBlockPreview? ClassicPreview { get; init; }

    public GameState ToLocationState()
    {
        return new GameState
        {
            Scene = Scene,
            FieldId = FieldId,
            FieldName = FieldName,
            EventState = PlaceId is int place ? JsonSerializer.SerializeToElement(new { Scene = new { PlaceId = place } }) : null,
            World = WorldX is int x && WorldZ is int z ? new WorldState { X = x, Z = z } : null
        };
    }

    public static SaveSummary Capture(GameState state)
    {
        int? placeId = null;
        if (state.EventState is { } vm && vm.TryGetProperty("Scene", out JsonElement scene) && scene.TryGetProperty("PlaceId", out JsonElement place) && place.TryGetInt32(out int id))
        {
            placeId = id;
        }
        int[] portraits = CapturePartyPortraits(state);
        SaveBlockPreview? preview = null;
        if (state.CharacterVitals is { } vitals && portraits.Length > 0 && vitals.Records.FirstOrDefault(record => record.CharacterId == portraits[0]) is { } lead)
        {
            int subject = GameNames.CharacterSubject(lead.CharacterId);
            string? name = state.GameplaySceneFacts?.Names.GetValueOrDefault(subject) ?? state.OriginalSave?.Names.GetValueOrDefault(subject);
            uint? gil = vitals.DreamEnabled ? state.Economy?.PastGil : state.Economy?.Gil;
            preview = new(name, lead.Experience, vitals.CharacterLevel(lead), vitals.MaximumCharacterLevel, state.DiscProcess?.SavedDisc204, gil);
        }
        return new(state.Scene, state.FieldId, state.FieldName, state.Playtime, portraits, placeId, state.World?.X, state.World?.Z) { IsCompletedGame = state.CompletedGame is not null, ClassicPreview = preview };
    }

    public static int[] CapturePartyPortraits(GameState state)
    {
        if (state.CharacterVitals is not { } vitals)
        {
            return [];
        }
        return CapturePartyPortraits(vitals.Records, vitals.CombatParty, vitals.AdditionalCombatParty, vitals.AdditionalCombatPartyMinimumCapacities, vitals.ExtendedRosterEnabled, vitals.DreamEnabled, state.GameplayPreferences.BattleAllyCount, state.WorldControls?.EventFlags104 ?? 0, state.Variables);
    }

    internal static int[] CapturePartyPortraits(NativeCharacterVital[] records, byte[] combatParty, byte[]? additionalCombatParty, ImmutableSortedDictionary<byte, byte>? minimumCapacities, bool extendedRosterEnabled, bool dreamEnabled, int savedCapacity, uint eventFlags, IReadOnlyDictionary<int, int> variables)
    {
        int capacity = BattlePartySelectionPolicy.ResolveSavedCapacity(dreamEnabled, savedCapacity, eventFlags, variables);
        return NativeCharacterVitals.GetBattlePartyRows(records, combatParty, additionalCombatParty, minimumCapacities, extendedRosterEnabled, dreamEnabled, capacity).Select(row => (int)records[row].CharacterId).ToArray();
    }
}

internal static class SnapshotStorage
{
    private static readonly byte[] Magic = "MFF8SAVE"u8.ToArray();
    private const int Version = 1;
    private const int HeaderSize = 88;
    private const int MaximumSummarySize = 65536;

    internal static void Write(Stream stream, GameState state, JsonSerializerOptions options, DateTimeOffset? savedLocalAt = null, bool preserveSavedLocalAt = false)
    {
        byte[] summary = JsonSerializer.SerializeToUtf8Bytes(SaveSummary.Capture(state) with { SavedLocalAt = preserveSavedLocalAt ? savedLocalAt : DateTimeOffset.Now }, options);
        if (summary.Length > MaximumSummarySize)
        {
            throw new InvalidDataException("Save display data exceeds its supported size.");
        }
        using BinaryWriter header = new(stream, Encoding.UTF8, leaveOpen: true);
        header.Write(Magic);
        header.Write(Version);
        header.Write(summary.Length);
        header.Write(0L);
        header.Write(SHA256.HashData(summary));
        header.Write(new byte[32]);
        header.Write(summary);
        using SHA256 hash = SHA256.Create();
        using (CryptoStream hashed = new(stream, hash, CryptoStreamMode.Write, leaveOpen: true))
        {
            using (GZipStream compressed = new(hashed, CompressionLevel.Fastest, leaveOpen: true))
            {
                WritePayload(compressed, state, options);
            }
            hashed.FlushFinalBlock();
        }
        long end = stream.Position;
        stream.Position = 16;
        header.Write(end - HeaderSize - summary.Length);
        stream.Position = 56;
        header.Write(hash.Hash!);
        stream.Position = end;
    }

    internal static void WritePayload(Stream stream, GameState state, JsonSerializerOptions options)
    {
        using SnapshotJsonBuffer output = new(stream);
        using Utf8JsonWriter writer = new(output, new JsonWriterOptions
        {
            Encoder = options.Encoder,
            Indented = options.WriteIndented,
            IndentCharacter = options.IndentCharacter,
            IndentSize = options.IndentSize,
            NewLine = options.NewLine,
            // The serializer's default is 64, while an unconfigured Utf8JsonWriter permits 1000.
            MaxDepth = options.MaxDepth == 0 ? 64 : options.MaxDepth
        });
        try
        {
            WriteState(writer, state, options);
        }
        catch
        {
            // Dispose flushes pending bytes. A failed write may have already committed a prefix.
            writer.Reset();
            throw;
        }
    }

    private static void WriteState(Utf8JsonWriter writer, GameState state, JsonSerializerOptions options)
    {
        if (state.PendingScriptedWorldEndpoint is not null || state.RequiresLegacyLimitInitialization)
        {
            JsonObject saved = JsonSerializer.SerializeToNode(state, options)!.AsObject();
            state.PendingScriptedWorldEndpoint?.Attach(saved);
            if (state.RequiresLegacyLimitInitialization)
            {
                saved[nameof(GameState.LimitProgress)] = state.LegacyLimitSource is { } source ? JsonObject.Create(source) : null;
            }
            JsonSerializer.Serialize(writer, saved, options);
            return;
        }
        JsonSerializer.Serialize(writer, state, options);
    }

    internal static GameState Read(Stream stream, JsonSerializerOptions options, Func<NativeLimitProgress>? initializeLegacyAngelo = null)
    {
        return ReadPayload(stream, options, payload => SnapshotDefaults.Deserialize(payload, options, initializeLegacyAngelo));
    }

    internal static T ReadProjection<T>(Stream stream, JsonSerializerOptions options) where T : class
    {
        return ReadPayload(stream, options, payload => JsonSerializer.Deserialize<T>(payload, options) ?? throw new InvalidDataException("Empty snapshot projection."));
    }

    private static T ReadPayload<T>(Stream stream, JsonSerializerOptions options, Func<Stream, T> read)
    {
        Header? header = ReadHeader(stream, options);
        if (header is null)
        {
            return read(stream);
        }
        using SHA256 hash = SHA256.Create();
        using CryptoStream hashed = new(stream, hash, CryptoStreamMode.Read, leaveOpen: true);
        T state;
        using (GZipStream compressed = new(hashed, CompressionMode.Decompress, leaveOpen: true))
        {
            state = read(compressed);
            compressed.CopyTo(Stream.Null);
        }
        hashed.CopyTo(Stream.Null);
        if (!CryptographicOperations.FixedTimeEquals(hash.Hash!, header.PayloadHash))
        {
            throw new InvalidDataException("Save payload checksum does not match.");
        }
        return state;
    }

    internal static SaveSummary? ReadSummary(Stream stream, JsonSerializerOptions options)
    {
        return ReadHeader(stream, options)?.Summary;
    }

    private static Header? ReadHeader(Stream stream, JsonSerializerOptions options)
    {
        Span<byte> magic = stackalloc byte[8];
        int count = stream.Read(magic);
        if (count != magic.Length || !magic.SequenceEqual(Magic))
        {
            stream.Position = 0;
            return null;
        }
        try
        {
            using BinaryReader reader = new(stream, Encoding.UTF8, leaveOpen: true);
            if (reader.ReadInt32() != Version)
            {
                throw new InvalidDataException("Unsupported save container version.");
            }
            int summaryLength = reader.ReadInt32();
            long payloadLength = reader.ReadInt64();
            if (summaryLength is < 1 or > MaximumSummarySize || payloadLength < 1 || stream.Length - HeaderSize - summaryLength != payloadLength)
            {
                throw new InvalidDataException("Invalid or truncated save container.");
            }
            byte[] summaryHash = reader.ReadBytes(32);
            byte[] payloadHash = reader.ReadBytes(32);
            byte[] summaryBytes = reader.ReadBytes(summaryLength);
            if (!CryptographicOperations.FixedTimeEquals(summaryHash, SHA256.HashData(summaryBytes)))
            {
                throw new InvalidDataException("Save display checksum does not match.");
            }
            SaveSummary summary = JsonSerializer.Deserialize<SaveSummary>(summaryBytes, options) ?? throw new InvalidDataException("Empty save display data.");
            if (!Enum.IsDefined(summary.Scene) || summary.FieldName is null || summary.PartyPortraits is null || summary.PartyPortraits.Length > NativeCharacterVitals.ExtendedRecordCount || summary.PartyPortraits.Any(id => id is < 0 or > 255))
            {
                throw new InvalidDataException("Invalid save display data.");
            }
            summary.Playtime?.Validate();
            return new(summary, payloadHash);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("Truncated save container header.", exception);
        }
    }

    private sealed record Header(SaveSummary Summary, byte[] PayloadHash);
}
