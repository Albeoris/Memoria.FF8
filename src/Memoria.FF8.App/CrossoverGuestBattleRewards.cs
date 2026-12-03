using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestBattleRewards(BattleExperienceAwards Experience, ushort AbilityPoints)
{
    internal IEnumerable<string> ExperienceRows(IReadOnlyList<Ff7BattleGuestVitalsBinding> guests, Func<int, string> guardianName)
    {
        foreach (Ff7BattleGuestVitalsBinding guest in guests)
        {
            if (Experience.Characters.TryGetValue(checked((byte)guest.OriginRow), out ushort experience))
            {
                yield return $"{guest.OriginName}   +{experience} EXP";
            }
        }
        foreach ((byte guardian, ushort experience) in Experience.GuardianForces.OrderBy(reward => reward.Key))
        {
            yield return $"{guardianName(guardian)}   +{experience} EXP";
        }
    }

    internal static CrossoverGuestBattleRewards Project(Ff7BattleReward reward, bool rewardsSuppressed, GameplaySaveComponentDocument document, GameplayTuning tuning, NativeCharacterVitals vitals, IReadOnlyList<byte> guestRows)
    {
        Dictionary<byte, ushort> characters = [];
        Dictionary<byte, ushort> guardianForces = [];
        if (rewardsSuppressed)
        {
            return new(new(characters, guardianForces), 0);
        }

        NewGamePlusRewardRules? newGamePlus = document.NewGamePlusRewards;
        bool suppressCharacterExperience = tuning.SuppressesCharacterExperience(document.Progression?.Rules.Input?.Options ?? 0);
        foreach (byte row in guestRows)
        {
            NativeCharacterVital character = vitals.Records[row];
            if (!suppressCharacterExperience && (character.Status & 5) == 0)
            {
                uint passive = (tuning.ExperienceBoostPassiveMask | tuning.ExperienceBlockPassiveMask) == 0 ? 0 : vitals.Definitions.EquippedStatusPassiveFlags(character.Junction.Abilities);
                if ((passive & tuning.ExperienceBlockPassiveMask) == 0)
                {
                    int bonus = (passive & tuning.ExperienceBoostPassiveMask) != 0 ? 2 : 1;
                    ushort points = ScaleExperience((long)reward.Experience * bonus, tuning.ExperienceMultiplier, newGamePlus);
                    if (points > 0)
                    {
                        characters.Add(row, points);
                    }
                }
            }
            if ((character.Status & 5) == 5)
            {
                continue;
            }
            int[] assigned = character.Junction.GuardianForceAssignments.ToArray();
            foreach (int id in assigned)
            {
                if (vitals.GuardianForces[id].HitPoints > 0)
                {
                    ushort points = ScaleExperience(reward.Experience / assigned.Length, tuning.GuardianExperienceMultiplier, newGamePlus);
                    if (points > 0)
                    {
                        guardianForces[checked((byte)id)] = points;
                    }
                }
            }
        }
        int baseAp = checked((int)Math.Min(int.MaxValue, reward.Ff8AbilityPoints));
        ushort abilityPoints = newGamePlus?.ScaleAbilityPoints(baseAp) ?? checked((ushort)Math.Min(ushort.MaxValue, (long)baseAp * tuning.ApMultiplier));
        return new(new(characters, guardianForces), abilityPoints);
    }

    private static ushort ScaleExperience(long subtotal, int multiplier, NewGamePlusRewardRules? newGamePlus)
    {
        return newGamePlus?.ScaleExperience(checked((int)Math.Min(int.MaxValue, subtotal))) ?? checked((ushort)Math.Min(ushort.MaxValue, subtotal * multiplier));
    }
}
