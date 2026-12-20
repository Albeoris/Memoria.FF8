using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeStatBonusGroup(string Source, int HitPoints, ImmutableArray<int> Stats);

/// <summary>Permanent growth by origin. Unknown source identifiers remain ordinary permanent growth.</summary>
public sealed record NativeStatBonusSources(ImmutableArray<NativeStatBonusGroup> Groups)
{
    public const string LevelUp = "level-up";
    public const string Items = "items";
    public const string Devour = "devour";
    public const string Initial = "initial";

    public void Validate()
    {
        const string invalid = "Stat bonus sources require distinct identifiers and bounded HP and six statistics.";
        if (Groups.IsDefault)
        {
            throw new InvalidDataException(invalid);
        }

        HashSet<string>? largeSourceSet = Groups.Length > 8 ? new(StringComparer.Ordinal) : null;
        for (int index = 0; index < Groups.Length; index++)
        {
            NativeStatBonusGroup group = Groups[index];
            if (group is null || string.IsNullOrWhiteSpace(group.Source) || group.HitPoints is < 0 or > 9999 || group.Stats.IsDefault || group.Stats.Length != 6)
            {
                throw new InvalidDataException(invalid);
            }
            foreach (int value in group.Stats)
            {
                if (value is < 0 or > 255)
                {
                    throw new InvalidDataException(invalid);
                }
            }
            if (largeSourceSet is not null)
            {
                if (!largeSourceSet.Add(group.Source))
                {
                    throw new InvalidDataException(invalid);
                }
                continue;
            }
            for (int previous = 0; previous < index; previous++)
            {
                if (string.Equals(Groups[previous].Source, group.Source, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(invalid);
                }
            }
        }
    }

    public static NativeStatBonusSources FromInitial(ushort hp, IReadOnlyList<byte> stats)
    {
        return new([new(Initial, hp, stats.Select(value => (int)value).ToImmutableArray())]);
    }

    public static NativeStatBonusSources FromLegacy(ushort hp, IReadOnlyList<byte> stats, bool hpBonus = true, IReadOnlyList<bool>? statBonus = null)
    {
        int levelHp = hpBonus ? Math.Min((int)hp, 2970) : 0;
        ImmutableArray<int> levelStats = Enumerable.Range(0, 6).Select(index => (statBonus?[index] ?? index < 4) ? Math.Min((int)stats[index], 99) : 0).ToImmutableArray();
        return new([new(LevelUp, levelHp, levelStats), new(Items, hp - levelHp, Enumerable.Range(0, 6).Select(index => stats[index] - levelStats[index]).ToImmutableArray())]);
    }

    public BattleNativeCharacterGrowth Total(bool excludeLevelUp = false)
    {
        Span<byte> stats = stackalloc byte[6];
        ushort hp = ReadTotals(stats, excludeLevelUp);
        return new(hp, ImmutableArray.Create<byte>(stats));
    }

    internal bool MatchesTotal(ushort hp, ReadOnlySpan<byte> expectedStats)
    {
        Span<byte> stats = stackalloc byte[6];
        return ReadTotals(stats, excludeLevelUp: false) == hp && stats.SequenceEqual(expectedStats);
    }

    private ushort ReadTotals(Span<byte> stats, bool excludeLevelUp)
    {
        Validate();
        stats.Clear();
        int hp = 0;
        foreach (NativeStatBonusGroup group in Groups)
        {
            if (excludeLevelUp && group.Source == LevelUp)
            {
                continue;
            }
            hp = Math.Min(9999, hp + group.HitPoints);
            for (int index = 0; index < stats.Length; index++)
            {
                stats[index] = (byte)Math.Min(255, stats[index] + group.Stats[index]);
            }
        }
        return (ushort)hp;
    }

    public NativeStatBonusSources Add(string source, int hp, IReadOnlyList<int> stats, bool levelBased)
    {
        Validate();
        if (hp < 0 || stats.Count != 6 || stats.Any(value => value < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(stats));
        }
        NativeStatBonusGroup current = Groups.FirstOrDefault(group => group.Source == source) ?? new(source, 0, [0, 0, 0, 0, 0, 0]);
        // Hidden level growth must never consume room available to item or Devour growth.
        BattleNativeCharacterGrowth used = levelBased && source == LevelUp ? new((ushort)current.HitPoints, current.Stats.Select(value => (byte)value).ToImmutableArray()) : Total(levelBased);
        NativeStatBonusGroup updated = current with
        {
            HitPoints = Math.Min(9999, current.HitPoints + Math.Min(hp, 9999 - used.HitPointBonus)),
            Stats = Enumerable.Range(0, 6).Select(index => Math.Min(255, current.Stats[index] + Math.Min(stats[index], 255 - used.StatBonuses[index]))).ToImmutableArray()
        };
        return new(Groups.Where(group => group.Source != source).Append(updated).ToImmutableArray());
    }

    public bool EquivalentTo(NativeStatBonusSources other)
    {
        return Groups.Length == other.Groups.Length && Groups.All(group => other.Groups.Any(candidate => group.Source == candidate.Source && group.HitPoints == candidate.HitPoints && group.Stats.AsSpan().SequenceEqual(candidate.Stats.AsSpan())));
    }
}

public sealed partial record NativeCharacterVitals
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LevelBasedStatBonuses { get; init; }

    public BattleNativeCharacterGrowth EffectiveGrowth(NativeCharacterVital character)
    {
        int level = EffectiveStatLevel(character);
        return character.Growth.Effective(LevelBasedStatBonuses, level, character.Junction.Abilities, Definitions.SuppressedLevelUpBonusFlags, Definitions.FindStatPolicy(character.CharacterId));
    }

    public int EffectiveStatLevel(NativeCharacterVital character)
    {
        return Definitions.EffectiveStatLevel(character.CharacterId, CharacterLevel(character));
    }
}
