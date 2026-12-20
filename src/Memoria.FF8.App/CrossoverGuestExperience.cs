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
        int level = vitals.CharacterLevel(character);
        if (level >= vitals.MaximumCharacterLevel)
        {
            return (0, 0);
        }
        decimal carry = Remainders.GetValueOrDefault(identity);
        if (reward == 0 || multiplier == 0)
        {
            return (0, carry);
        }

        NativeStatCurve native = vitals.Definitions.Characters[character.CharacterId];
        decimal initial = character.Experience + carry;
        decimal target = Advance(native, level, vitals.MaximumCharacterLevel, initial, reward);
        decimal earned = carry + (target - initial) * multiplier;
        // A recurring fraction can land infinitesimally below an exact whole point.
        if (decimal.Round(earned, 12) == decimal.Round(earned))
        {
            earned = decimal.Round(earned);
        }
        uint room = NativeStatDefinitions.ExperienceForLevel(vitals.MaximumCharacterLevel, native) - character.Experience;
        ushort points = checked((ushort)Math.Min(Math.Min(room, ushort.MaxValue), decimal.Floor(earned)));
        return (points, points == room ? 0 : earned - decimal.Floor(earned));
    }

    private decimal Advance(NativeStatCurve native, int level, int maximum, decimal initial, uint reward)
    {
        uint start = NativeStatDefinitions.ExperienceForLevel(level, native);
        decimal remaining = reward;
        while (true)
        {
            uint end = NativeStatDefinitions.ExperienceForLevel(level + 1, native);
            uint cost = Growth.LevelCost(Curve.CharacterId, Math.Max(1, level - Curve.LevelOffset));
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
