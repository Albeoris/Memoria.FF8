using System.Collections.Immutable;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestExperience(Ff7GuestExperienceCurve Curve, Ff7NativeGrowth Growth, IReadOnlyList<Ff7BattleGuestVitalsBinding> Bindings, ImmutableDictionary<int, decimal> Remainders)
{
    internal static CrossoverGuestExperience? Create(Ff7GuestExperienceCurve? curve, Ff7BattleSession host, ImmutableDictionary<int, decimal>? remainders)
    {
        return curve is null ? null : new(curve, host.CharacterGrowth, host.GuestVitalsBindings, remainders ?? ImmutableDictionary<int, decimal>.Empty);
    }

    internal (ushort Points, decimal Remainder) Award(int identity, NativeCharacterVitals vitals, NativeCharacterVital character, uint reward, decimal multiplier)
    {
        CrossoverExperienceCurve curve = new(Growth, Curve.CharacterId, Curve.LevelOffset);
        return curve.Award(vitals.Definitions.Characters[character.CharacterId], character.Experience, vitals.MaximumCharacterLevel, Remainders.GetValueOrDefault(identity), reward, multiplier);
    }
}

internal sealed record CrossoverGuardianExperience(Ff7GuardianExperienceCurve Curve, Ff7NativeGrowth Growth, ImmutableDictionary<int, decimal> Remainders)
{
    internal ImmutableDictionary<string, decimal> AdditionalRemainders { get; init; } = ImmutableDictionary<string, decimal>.Empty;

    internal static CrossoverGuardianExperience? Create(Ff7GuardianExperienceCurve? curve, Ff7BattleSession host, ImmutableDictionary<int, decimal>? remainders, ImmutableDictionary<string, decimal>? additions)
    {
        return curve is null ? null : new(curve, host.CharacterGrowth, remainders ?? ImmutableDictionary<int, decimal>.Empty)
        {
            AdditionalRemainders = additions ?? ImmutableDictionary<string, decimal>.Empty
        };
    }

    internal (ushort Points, decimal Remainder) Award(int id, NativeCharacterVitals vitals, int assigned, uint reward, decimal multiplier)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(assigned, 1);
        CrossoverExperienceCurve curve = new(Growth, Curve.CharacterId, 0, Curve.BaseExperience);
        decimal remainder = id < 16 ? Remainders.GetValueOrDefault(id) : AdditionalRemainders.GetValueOrDefault(vitals.GetGuardianDefinition(id)!.Id);
        return curve.Award(vitals.Definitions.GuardianForces[id], vitals.GuardianForces[id].Experience, GameplayLevelRules.DefaultMaximumLevel, remainder, reward, multiplier, assigned);
    }
}

internal readonly record struct CrossoverExperienceCurve(Ff7NativeGrowth Growth, int CharacterId, int LevelOffset, int? BaseExperience = null)
{
    internal (ushort Points, decimal Remainder) Award(NativeStatCurve native, uint experience, int maximum, decimal carry, uint reward, decimal multiplier, int assigned = 1)
    {
        int level = NativeStatDefinitions.Level(experience, native, maximum);
        if (level >= maximum)
        {
            return (0, 0);
        }
        if (reward == 0 || multiplier == 0)
        {
            return (0, carry);
        }

        decimal initial = experience + carry;
        decimal target = Advance(native, level, maximum, initial, reward, assigned);
        decimal earned = carry + (target - initial) * multiplier;
        // A recurring fraction can land infinitesimally below an exact whole point.
        if (decimal.Round(earned, 12) == decimal.Round(earned))
        {
            earned = decimal.Round(earned);
        }
        uint room = NativeStatDefinitions.ExperienceForLevel(maximum, native) - experience;
        ushort points = checked((ushort)Math.Min(Math.Min(room, ushort.MaxValue), decimal.Floor(earned)));
        return (points, points == room ? 0 : earned - decimal.Floor(earned));
    }

    private decimal Advance(NativeStatCurve native, int level, int maximum, decimal initial, uint reward, int assigned)
    {
        uint start = NativeStatDefinitions.ExperienceForLevel(level, native);
        // Keep the entire GF share as a ratio, even when the party earns less EXP than it has GFs.
        decimal remaining = (decimal)reward * (BaseExperience ?? 1);
        while (true)
        {
            uint end = NativeStatDefinitions.ExperienceForLevel(level + 1, native);
            decimal cost = Growth.LevelCost(CharacterId, Math.Max(1, level - LevelOffset));
            if (BaseExperience.HasValue)
            {
                cost *= assigned * (end - start);
            }
            if (initial > start)
            {
                // Project the starting bar only once. Subsequent levels consume whole FFVII costs.
                remaining += decimal.Round((initial - start) * cost / (end - start), 14);
            }
            // Extend the last price until after scaling, including reduced New Game+ rewards.
            if (remaining < cost || level + 1 == maximum)
            {
                return start + remaining * (end - start) / cost;
            }
            remaining -= cost;
            start = end;
            level++;
        }
    }
}
