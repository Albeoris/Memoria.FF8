using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF7.Runtime;

namespace Memoria.FF8.Mods;

internal sealed class Ff7GuestBalanceDocument
{
    private static readonly string[] ArmorIds = Enumerable.Range(0, 32).Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray();
    private static readonly string[] Stats = ["hp", "str", "vit", "mag", "spr", "spd", "eva", "hit", "luck"];
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public int SchemaVersion { get; init; }
    public int? LevelAllowance { get; init; }
    public bool? ScaleWeaponUpgrade { get; init; }
    public bool? BaseOnlyOffensivePercent { get; init; }
    public int? OffensiveBonusPercent { get; init; }
    public Dictionary<string, int> ArmorRanks { get; init; } = [];
    public Dictionary<string, int> JunctionMaxima { get; init; } = [];
    public Dictionary<string, int> SourceMaxima { get; init; } = [];
    public Dictionary<string, decimal> RankExponents { get; init; } = [];
    public Ff7GuestDefenseTier[]? DefenseTiers { get; init; }

    // Explicit null disables conversion. Omission inherits the next package's curve.
    internal bool SpecifiesExperienceCurve { get; private init; }
    public Ff7GuestExperienceCurve? ExperienceCurve
    {
        get;
        init
        {
            field = value;
            SpecifiesExperienceCurve = true;
        }
    }

    internal bool SpecifiesGuardianExperienceCurve { get; private init; }
    public Ff7GuardianExperienceCurve? GuardianExperienceCurve
    {
        get;
        init
        {
            field = value;
            SpecifiesGuardianExperienceCurve = true;
        }
    }

    public static Ff7GuestBalanceDocument Read(ModFile file)
    {
        byte[] bytes = VerifiedModTable.ReadBounded(file, 32 * 1024);
        string json = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        Ff7GuestBalanceDocument? document = JsonSerializer.Deserialize<Ff7GuestBalanceDocument>(json, Options);
        if (document is not { SchemaVersion: 1 })
        {
            throw new InvalidDataException("FFVIII guest balance requires schemaVersion 1.");
        }
        if (document.LevelAllowance is < 0 or > Ff7EnemyLevelRules.HighestLevel)
        {
            throw new InvalidDataException($"Guest levelAllowance must be between 0 and {Ff7EnemyLevelRules.HighestLevel}.");
        }
        document.ExperienceCurve?.Validate();
        document.GuardianExperienceCurve?.Validate();
        if (document.OffensiveBonusPercent is < 0 or > 100)
        {
            throw new InvalidDataException("Guest offensiveBonusPercent must be between 0 and 100.");
        }
        Validate(document.ArmorRanks, "armorRanks", ArmorIds, 0, 100);
        Validate(document.JunctionMaxima, "junctionMaxima", Stats, 0, 255, 9999);
        Validate(document.SourceMaxima, "sourceMaxima", Stats, 1, 255, 9999);
        Validate(document.RankExponents, "rankExponents", Stats, 1m, 2m);
        if (document.DefenseTiers is { } tiers)
        {
            if (tiers.Length == 0 || tiers[0]?.Rank != 0)
            {
                throw new InvalidDataException("Guest defenseTiers must start at armor rank 0.");
            }
            int previous = -1;
            foreach (Ff7GuestDefenseTier tier in tiers)
            {
                if (tier is null || tier.Rank <= previous || tier.Rank > 100 || tier.ElementalSlots is < 0 or > 4 || tier.StatusSlots is < 0 or > 4)
                {
                    throw new InvalidDataException("Guest defenseTiers require increasing armor ranks up to 100 and 0–4 elemental and status slots.");
                }
                previous = tier.Rank;
            }
        }
        return document;
    }

    private static void Validate<T>(Dictionary<string, T> values, string property, string[] keys, T minimum, T maximum, T? hpMaximum = null) where T : struct, INumber<T>
    {
        foreach ((string key, T value) in values)
        {
            if (!keys.Contains(key) || value < minimum || value > (key == "hp" ? hpMaximum ?? maximum : maximum))
            {
                throw new InvalidDataException($"Unsupported guest balance entry {property}.{key} = {value}.");
            }
        }
    }

    public static Ff7GuestBalance Compose(IReadOnlyList<Ff7GuestBalanceDocument> documents)
    {
        // Catalog order is highest priority first. Each armor ID and statistic has its own owner.
        static InvalidDataException Missing(string property) => new($"The combined FFVIII guest balance is missing {property}.");

        IReadOnlyList<T> Resolve<T>(string property, string[] keys, Func<Ff7GuestBalanceDocument, Dictionary<string, T>> select) where T : struct
        {
            T[] values = new T[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                Dictionary<string, T>? row = documents.Select(select).FirstOrDefault(map => map.ContainsKey(key));
                values[i] = row?[key] ?? throw Missing($"{property}.{key}");
            }
            return Array.AsReadOnly(values);
        }

        int allowance = documents.Select(d => d.LevelAllowance).FirstOrDefault(value => value.HasValue) ?? throw Missing("levelAllowance");
        bool scaleWeapon = documents.Select(d => d.ScaleWeaponUpgrade).FirstOrDefault(value => value.HasValue) ?? throw Missing("scaleWeaponUpgrade");
        bool baseOnly = documents.Select(d => d.BaseOnlyOffensivePercent).FirstOrDefault(value => value.HasValue) ?? throw Missing("baseOnlyOffensivePercent");
        int offensiveBonusPercent = documents.Select(d => d.OffensiveBonusPercent).FirstOrDefault(value => value.HasValue) ?? Ff7GuestBalance.DefaultOffensiveBonusPercent;
        Ff7GuestDefenseTier[] tiers = documents.Select(d => d.DefenseTiers).FirstOrDefault(value => value is not null) ?? throw Missing("defenseTiers");
        IReadOnlyList<int> maxima = Resolve("junctionMaxima", Stats, d => d.JunctionMaxima);
        IReadOnlyList<int> source = Resolve("sourceMaxima", Stats, d => d.SourceMaxima);
        for (int i = 0; i < Stats.Length; i++)
        {
            if (maxima[i] > source[i])
            {
                throw new InvalidDataException($"The combined guest junctionMaxima.{Stats[i]} exceeds sourceMaxima.{Stats[i]}.");
            }
        }
        return new(allowance, Resolve("armorRanks", ArmorIds, d => d.ArmorRanks), maxima, source, Array.AsReadOnly(tiers), scaleWeapon, baseOnly, Resolve("rankExponents", Stats, d => d.RankExponents))
        {
            OffensiveBonusPercent = offensiveBonusPercent,
            ExperienceCurve = documents.FirstOrDefault(d => d.SpecifiesExperienceCurve)?.ExperienceCurve,
            GuardianExperienceCurve = documents.FirstOrDefault(d => d.SpecifiesGuardianExperienceCurve)?.GuardianExperienceCurve
        };
    }
}
