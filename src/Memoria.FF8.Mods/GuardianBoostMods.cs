using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public static class GuardianBoostMods
{
    private const string DocumentPath = "gameplay/guardian-boost.json";
    private const int MaximumTableBytes = 32_768;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] string SourcePath, [property: JsonRequired] string SourceSha256, int StepsPerSecond = 15);

    public static bool TryPrepare(ModCatalogSnapshot catalog, out (EncodedResource Resource, string PackageId)? prepared, out ModDiagnostic? failure)
    {
        prepared = null;
        failure = null;
        ModFile? file = catalog.Files.FirstOrDefault(file => file.Format == ModFormat.Memoria && (file.CompatibilityContract == NativeGuardianBoostResources.Contract || file.CompatibilityContract is null && file.RelativePath.Equals(DocumentPath, StringComparison.OrdinalIgnoreCase)));
        if (file is null)
        {
            return true;
        }
        try
        {
            Document? document = JsonSerializer.Deserialize<Document>(VerifiedModTable.ReadBounded(file, 4096), Json);
            if (document is not { SchemaVersion: 1, SourcePath: not null, SourceSha256: not null })
            {
                throw new InvalidDataException("GF Boost requires a versioned CSV reference with its SHA-256.");
            }
            NativeGuardianBoostProfile profile = ReadTable(VerifiedModTable.ReadCsv(catalog, file, document.SourcePath, document.SourceSha256, MaximumTableBytes), document.StepsPerSecond);
            prepared = (new EncodedResource(NativeGuardianBoostResources.Key, NativeGuardianBoostResources.Contract, catalog.Generation, $"{file.PackageId}:{file.RelativePath}", JsonSerializer.SerializeToUtf8Bytes(profile)), file.PackageId);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            failure = new("Memoria.InvalidGuardianBoost", exception.Message, file.PackageId, file.RelativePath);
            return false;
        }
    }

    internal static NativeGuardianBoostProfile ReadTable(ReadOnlySpan<byte> data, int stepsPerSecond = 15)
    {
        if (data.Length > MaximumTableBytes)
        {
            throw new InvalidDataException("GF Boost rules exceed their size limit.");
        }
        using StringReader csv = new(new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'));
        Dictionary<string, int> values = new(StringComparer.Ordinal);
        SortedDictionary<byte, NativeGuardianBoostTier> tiers = [];
        while (csv.ReadLine() is { } line)
        {
            string[] cells = line.Split('#', 2)[0].Split(';', StringSplitOptions.TrimEntries);
            if (cells is [""])
            {
                continue;
            }
            if (cells.Length is 4 or 5 && cells[0] == "tier" && byte.TryParse(cells[1], NumberStyles.None, CultureInfo.InvariantCulture, out byte boundary) &&
                ushort.TryParse(cells[2], NumberStyles.None, CultureInfo.InvariantCulture, out ushort safePercent) &&
                ushort.TryParse(cells[3], NumberStyles.None, CultureInfo.InvariantCulture, out ushort redPercent))
            {
                byte? warning = null;
                if (cells.Length == 5)
                {
                    if (!byte.TryParse(cells[4], NumberStyles.None, CultureInfo.InvariantCulture, out byte steps))
                    {
                        throw new InvalidDataException("A GF Boost tier warning must be an integer from 0 to 255.");
                    }
                    warning = steps;
                }
                if (!tiers.TryAdd(boundary, new(boundary, safePercent, redPercent, warning)))
                {
                    throw new InvalidDataException("GF Boost tiers require distinct thresholds.");
                }
                continue;
            }
            if (cells is [string key, string amount] && int.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out int value) &&
                ValidSetting(key, value) && values.TryAdd(key, value))
            {
                continue;
            }
            throw new InvalidDataException("GF Boost CSV contains an invalid or repeated setting.");
        }
        byte maximum = (byte)values.GetValueOrDefault("max", 250);
        NativeGuardianBoostProfile profile = new((byte)Math.Min(maximum, values.GetValueOrDefault("start", 75)), (byte)Math.Min(maximum, values.GetValueOrDefault("reset", 75)),
            maximum, (byte)values.GetValueOrDefault("unused", 100), values.GetValueOrDefault("show_base") != 0,
            (short)values.GetValueOrDefault("min_safe", 4), (short)values.GetValueOrDefault("min_x", 4), tiers.Values.ToImmutableArray(),
            stepsPerSecond, (byte)values.GetValueOrDefault("warn", stepsPerSecond == 30 ? 10 : 0), values.GetValueOrDefault("fade") != 0);
        profile.Validate();
        return profile;
    }

    private static bool ValidSetting(string key, int value)
    {
        return key switch
        {
            "start" or "reset" or "max" or "unused" => value is >= 1 and <= byte.MaxValue,
            "show_base" or "fade" => value is 0 or 1,
            "warn" => value is >= 0 and <= byte.MaxValue,
            "min_safe" or "min_x" => value is >= 1 and <= byte.MaxValue,
            "log_rolls" => value == 0,
            _ => false
        };
    }
}
