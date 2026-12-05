using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Defines two motor envelopes per profile, measured in queue samples.</summary>
public sealed class VibrationProfileCatalog
{
    private const string ResourceName = "Memoria.FF8.VibrationProfiles.json";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };
    private static readonly Lazy<VibrationProfileCatalog> DefaultCatalog = new(() =>
    {
        using Stream stream = typeof(VibrationProfileCatalog).Assembly.GetManifestResourceStream(ResourceName) ?? throw new InvalidOperationException("The built-in vibration profiles are missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Read(buffer.ToArray());
    });

    private readonly Dictionary<int, (ImmutableArray<NativeVibrationBank> Banks, int DefaultVariant)> battleEffects = [];

    public static VibrationProfileCatalog BuiltIn => DefaultCatalog.Value;
    public NativeVibrationBank Field { get; }
    public NativeVibrationBank BattleTrigger { get; }
    public NativeVibrationBank System { get; }
    public NativeVibrationBank World { get; }

    private VibrationProfileCatalog(CatalogDocument document)
    {
        if (document.Version != 1 || document.BattleEffects is null)
        {
            throw new InvalidDataException("Vibration profiles require a version 1 catalog and a battle effect list.");
        }
        Field = BuildBank(document.Field, "field");
        BattleTrigger = BuildBank(document.BattleTrigger, "battleTrigger");
        System = BuildBank(document.System, "system");
        World = BuildBank(document.World, "world");
        foreach (EffectDocument group in document.BattleEffects)
        {
            if (group?.Ids is not { Length: > 0 } ids || group.Banks is not { Length: > 0 } banks || banks.Length != 1 && banks.Length != ids.Length)
            {
                throw new InvalidDataException("Each battle effect group requires its effect IDs and either one shared bank or one variant per ID.");
            }
            ImmutableArray<NativeVibrationBank> variants = banks.Select((bank, index) => BuildBank(bank, $"battleEffects/{ids[0]}/{index}")).ToImmutableArray();
            for (int index = 0; index < ids.Length; index++)
            {
                if (ids[index] <= 0 || !battleEffects.TryAdd(ids[index], (variants, variants.Length == 1 ? 0 : index)))
                {
                    throw new InvalidDataException($"Invalid or repeated vibration effect ID {ids[index]}.");
                }
            }
        }
    }

    public static VibrationProfileCatalog Read(ReadOnlySpan<byte> data)
    {
        try
        {
            CatalogDocument document = JsonSerializer.Deserialize<CatalogDocument>(data, JsonOptions) ?? throw new InvalidDataException("The vibration catalog is empty.");
            return new VibrationProfileCatalog(document);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Invalid vibration catalog at {exception.Path}.", exception);
        }
    }

    public NativeVibrationBank? GetBattleEffect(int effectId, int? variant = null)
    {
        if (!battleEffects.TryGetValue(effectId, out var group))
        {
            return null;
        }
        int selected = variant ?? group.DefaultVariant;
        return (uint)selected < group.Banks.Length ? group.Banks[selected] : null;
    }

    private static NativeVibrationBank BuildBank(BankDocument? document, string name)
    {
        if (document?.Size is not (>= 1 and <= 256) || document.Profiles is null)
        {
            throw new InvalidDataException($"Vibration bank {name} requires a size from 1 through 256 and its keyed profiles.");
        }
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int[] offsets = new int[document.Size];
        stream.SetLength(offsets.Length * sizeof(int));
        stream.Position = stream.Length;
        foreach ((int pattern, int[][] motors) in document.Profiles.OrderBy(profile => profile.Key))
        {
            if ((uint)pattern >= offsets.Length || motors is not { Length: 2 })
            {
                throw new InvalidDataException($"Vibration profile {name}/{pattern} needs a valid index and envelopes for both motors.");
            }
            byte[] large = EncodeEnvelope(motors[0], $"{name}/{pattern}/large");
            byte[] small = EncodeEnvelope(motors[1], $"{name}/{pattern}/small");
            offsets[pattern] = checked((int)stream.Position);
            writer.Write((ushort)large.Length);
            writer.Write((ushort)small.Length);
            writer.Write(large);
            writer.Write(small);
        }
        stream.Position = 0;
        foreach (int offset in offsets)
        {
            writer.Write(offset);
        }
        byte[] bytes = stream.ToArray();
        NativeVibrationBank bank = new(Convert.ToHexString(SHA256.HashData(bytes)), ImmutableArray.CreateRange(offsets), ImmutableArray.CreateRange(bytes)) { HasIndependentBinding = true };
        bank.Validate();
        return bank;
    }

    private static byte[] EncodeEnvelope(int[]? points, string name)
    {
        if (points is null || points.Length != 0 && (points.Length < 3 || points.Length >= ushort.MaxValue || points.Length % 2 == 0))
        {
            throw new InvalidDataException($"Vibration envelope {name} must be empty or specify a start level and at least one transition.");
        }
        if (points.Length == 0)
        {
            return [];
        }
        byte[] stream = new byte[points.Length + 1];
        for (int index = 0; index < points.Length; index += 2)
        {
            int level = points[index];
            int steps = index + 1 == points.Length ? 256 : points[index + 1];
            if (level is < 0 or > 510 || level % 2 != 0 || steps is < 1 or > 256 || steps == 256 && index + 1 != points.Length)
            {
                throw new InvalidDataException($"Vibration envelope {name} requires even levels 0 through 510 and transitions of 1 through 255 samples.");
            }
            stream[index] = (byte)(level / 2);
            stream[index + 1] = (byte)(steps - 1);
        }
        return stream;
    }

    private sealed record CatalogDocument(int Version, BankDocument? Field, BankDocument? BattleTrigger, BankDocument? System, BankDocument? World, EffectDocument[]? BattleEffects);
    private sealed record BankDocument(int Size, Dictionary<int, int[][]>? Profiles);
    private sealed record EffectDocument(int[] Ids, BankDocument[] Banks);
}
