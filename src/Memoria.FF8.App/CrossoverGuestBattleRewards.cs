using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestBattleRewards(BattleExperienceAwards Experience, ushort AbilityPoints)
{
    internal IReadOnlyDictionary<int, ushort> GuardianAbilityPoints { get; init; } = new Dictionary<int, ushort>();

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

    internal static CrossoverGuestBattleRewards Project(Ff7BattleReward reward, bool rewardsSuppressed, GameplaySaveComponentDocument document, GameplayTuning tuning, NativeCharacterVitals vitals, IReadOnlyList<byte> guestRows, GuardianForceGrowthRule? growth = null)
    {
        Dictionary<byte, ushort> characters = [];
        Dictionary<byte, ushort> guardianForces = [];
        if (rewardsSuppressed)
        {
            return new(new(characters, guardianForces), 0);
        }

        NewGamePlusRewardRules? newGamePlus = document.NewGamePlusRewards;
        uint options = document.Progression?.Rules.Input?.Options ?? 0;
        bool suppressCharacterExperience = tuning.SuppressesCharacterExperience(options);
        bool suppressGuardianExperience = growth?.SuppressesSharedExperience(options) == true;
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
            if ((character.Status & 5) == 5 || suppressGuardianExperience)
            {
                continue;
            }
            int[] assigned = character.Junction.GuardianForceAssignments.ToArray();
            foreach (int id in assigned)
            {
                if (vitals.GuardianForces[id].HitPoints > 0)
                {
                    long share = reward.Experience / assigned.Length;
                    if (growth?.AppliesTo(vitals.GuardianForces[id]) == true)
                    {
                        share = growth.ScaleSharedExperience(share);
                    }
                    ushort points = ScaleExperience(share, tuning.GuardianExperienceMultiplier, newGamePlus);
                    if (points > 0)
                    {
                        guardianForces[checked((byte)id)] = points;
                    }
                }
            }
        }
        int baseAp = checked((int)Math.Min(int.MaxValue, reward.Ff8AbilityPoints));
        ushort abilityPoints = newGamePlus?.ScaleAbilityPoints(baseAp) ?? checked((ushort)Math.Min(ushort.MaxValue, (long)baseAp * tuning.ApMultiplier));
        Dictionary<int, ushort> guardianAbilityPoints = [];
        bool nativePoints = newGamePlus is null && tuning.ApMultiplier == 1;
        if (abilityPoints > 0)
        {
            foreach (int id in BattleResultProjection.EligibleGuardianForces(vitals, guestRows))
            {
                ushort earned = growth?.AppliesTo(vitals.GuardianForces[id]) == true ? growth.ScaleAbilityPoints(abilityPoints, nativePoints) : abilityPoints;
                if (earned > 0)
                {
                    guardianAbilityPoints.Add(id, earned);
                }
            }
        }
        return new(new(characters, guardianForces), guardianAbilityPoints.Count == 0 ? (ushort)0 : abilityPoints) { GuardianAbilityPoints = guardianAbilityPoints };
    }

    private static ushort ScaleExperience(long subtotal, int multiplier, NewGamePlusRewardRules? newGamePlus)
    {
        return newGamePlus?.ScaleExperience(checked((int)Math.Min(int.MaxValue, subtotal))) ?? checked((ushort)Math.Min(ushort.MaxValue, subtotal * multiplier));
    }
}
