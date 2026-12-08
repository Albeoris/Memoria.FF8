using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public static class BattleEnemyVariantMods
{
    private const string DocumentPath = "gameplay/battle-enemy-variants.json";
    private const int MaximumRulesBytes = 32_768;
    private const int MaximumPaletteBytes = 1_048_576;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

    private sealed record Source([property: JsonRequired] string Path, [property: JsonRequired] string Sha256);
    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] Source Rules, [property: JsonRequired] Source Palettes);

    public static bool TryPrepare(ModCatalogSnapshot catalog, out (EncodedResource Resource, string PackageId)? prepared, out ModDiagnostic? failure)
    {
        prepared = null;
        failure = null;
        ModFile? file = catalog.Files.FirstOrDefault(file => file.Format == ModFormat.Memoria && (file.CompatibilityContract == BattleEnemyVariantResources.Contract || file.CompatibilityContract is null && file.RelativePath.Equals(DocumentPath, StringComparison.OrdinalIgnoreCase)));
        if (file is null)
        {
            return true;
        }
        try
        {
            Document? document = JsonSerializer.Deserialize<Document>(VerifiedModTable.ReadBounded(file, 4096), Json);
            if (document is not { SchemaVersion: 1, Rules: { Path: not null, Sha256: not null }, Palettes: { Path: string palettePath, Sha256: not null } } || !palettePath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Enemy variants require versioned rules and binary palette references with SHA-256 digests.");
            }
            byte[] csv = VerifiedModTable.ReadCsv(catalog, file, document.Rules.Path, document.Rules.Sha256, MaximumRulesBytes);
            byte[] bank = VerifiedModTable.ReadSource(catalog, file, document.Palettes.Path, document.Palettes.Sha256, MaximumPaletteBytes);
            BattleEnemyVariantResources resources = new(ReadRules(csv), ReadPalettes(bank), document.Palettes.Sha256);
            resources.Validate();
            prepared = (new EncodedResource(BattleEnemyVariantResources.Key, BattleEnemyVariantResources.Contract, catalog.Generation, $"{file.PackageId}:{file.RelativePath}", JsonSerializer.SerializeToUtf8Bytes(resources)), file.PackageId);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            failure = new("Memoria.InvalidBattleEnemyVariants", exception.Message, file.PackageId, file.RelativePath);
            return false;
        }
    }

    internal static BattleEnemyVariantRules ReadRules(ReadOnlySpan<byte> data)
    {
        if (data.Length > MaximumRulesBytes)
        {
            throw new InvalidDataException("Enemy variant rules exceed their size limit.");
        }
        using StringReader csv = new(new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'));
        HashSet<string> properties = new(StringComparer.Ordinal);
        ImmutableSortedSet<int>.Builder models = ImmutableSortedSet.CreateBuilder<int>();
        ImmutableSortedSet<int>.Builder excluded = ImmutableSortedSet.CreateBuilder<int>();
        double chanceBase = 0;
        double chancePerLuck = 0;
        double chanceMax = 100;
        ushort experience = 100;
        ushort abilityPoints = 100;
        ushort drop = 100;
        ushort mug = 100;
        BattleEnemyVariantWeights? dropWeights = null;
        BattleEnemyVariantWeights? mugWeights = null;
        bool force = false;
        while (csv.ReadLine() is { } line)
        {
            string[] cells = line.Split('#', 2)[0].Split(';', StringSplitOptions.TrimEntries);
            string key = cells[0];
            switch (key)
            {
                case "" when cells.Length == 1:
                    continue;
                case "can_be_shiny":
                    ReadIds(cells, models);
                    continue;
                case "no_shiny_encounter":
                    ReadIds(cells, excluded);
                    continue;
            }
            if (!properties.Add(key))
            {
                throw new InvalidDataException($"Enemy variant property '{key}' appears more than once.");
            }
            switch (key)
            {
                case "chance_base":
                    chanceBase = ReadPercentage(cells);
                    break;
                case "chance_per_luck":
                    chancePerLuck = ReadPercentage(cells);
                    break;
                case "chance_max":
                    chanceMax = ReadPercentage(cells);
                    break;
                case "xp_percent":
                    experience = ReadNumber(cells);
                    break;
                case "ap_percent":
                    abilityPoints = ReadNumber(cells);
                    break;
                case "drop_rate_percent":
                    drop = ReadNumber(cells);
                    break;
                case "mug_rate_percent":
                    mug = ReadNumber(cells);
                    break;
                case "drop_weights":
                    dropWeights = ReadWeights(cells);
                    break;
                case "mug_weights":
                    mugWeights = ReadWeights(cells);
                    break;
                case "force" when cells is [_, "0" or "1"]:
                    force = cells[1] == "1";
                    break;
                default:
                    throw new InvalidDataException($"Enemy variant property '{key}' is not supported.");
            }
        }
        BattleEnemyVariantRules rules = new(chanceBase, chancePerLuck, chanceMax, models.ToImmutable(), excluded.ToImmutable(),
            new(experience, abilityPoints, drop, mug, dropWeights, mugWeights), force);
        rules.Validate();
        return rules;
    }

    internal static ImmutableArray<BattleEnemyVariantPalette> ReadPalettes(ReadOnlySpan<byte> bank)
    {
        if (bank.Length is < 12 or > MaximumPaletteBytes || !bank[..4].SequenceEqual("SHNY"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bank[4..]) != 1)
        {
            throw new InvalidDataException("Enemy variant palettes require a bounded version 1 palette bank.");
        }
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(bank[8..]);
        if (count > 4096)
        {
            throw new InvalidDataException("Enemy variant palette bank exceeds its row limit.");
        }
        int offset = 12;
        ImmutableArray<BattleEnemyVariantPalette>.Builder rows = ImmutableArray.CreateBuilder<BattleEnemyVariantPalette>((int)count);
        for (int row = 0; row < count; row++)
        {
            if (offset > bank.Length - 8)
            {
                throw new InvalidDataException("Enemy variant palette bank has an incomplete row.");
            }
            ushort model = BinaryPrimitives.ReadUInt16LittleEndian(bank[offset..]);
            ushort colors = BinaryPrimitives.ReadUInt16LittleEndian(bank[(offset + 2)..]);
            uint sourcePaletteDigest = BinaryPrimitives.ReadUInt32LittleEndian(bank[(offset + 4)..]);
            offset += 8;
            if (model > 239 || colors is < 1 or > 4096 || offset > bank.Length - colors * 2)
            {
                throw new InvalidDataException("Enemy variant palette row exceeds its model or color bounds.");
            }
            ImmutableArray<ushort>.Builder replacement = ImmutableArray.CreateBuilder<ushort>(colors);
            for (int color = 0; color < colors; color++, offset += 2)
            {
                replacement.Add(BinaryPrimitives.ReadUInt16LittleEndian(bank[offset..]));
            }
            rows.Add(new(model, sourcePaletteDigest, replacement.MoveToImmutable()));
        }
        if (offset != bank.Length)
        {
            throw new InvalidDataException("Enemy variant palette bank has trailing data.");
        }
        return rows.MoveToImmutable();
    }

    private static double ReadPercentage(string[] cells) => cells is [_, string value] && double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double result)
        ? result : throw new InvalidDataException("Enemy variant chance requires one finite percentage.");

    private static ushort ReadNumber(string[] cells) => cells is [_, string value] && ushort.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ushort result)
        ? result : throw new InvalidDataException("Enemy variant rewards require an unsigned numeric percentage.");

    private static BattleEnemyVariantWeights ReadWeights(string[] cells)
    {
        if (cells.Length != 5 || cells.Skip(1).Any(value => !ushort.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            throw new InvalidDataException("Enemy variant reward weights require four unsigned numbers.");
        }
        return new(ushort.Parse(cells[1], CultureInfo.InvariantCulture), ushort.Parse(cells[2], CultureInfo.InvariantCulture), ushort.Parse(cells[3], CultureInfo.InvariantCulture), ushort.Parse(cells[4], CultureInfo.InvariantCulture));
    }

    private static void ReadIds(string[] cells, ImmutableSortedSet<int>.Builder result)
    {
        if (cells.Length < 2)
        {
            throw new InvalidDataException("Enemy variant lists must contain at least one ID.");
        }
        foreach (string value in cells.Skip(1))
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || !result.Add(id))
            {
                throw new InvalidDataException("Enemy variant lists require distinct unsigned IDs.");
            }
        }
    }
}
