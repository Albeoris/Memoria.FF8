using System.Collections.Immutable;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestBattleRewardPreview(string[] CharacterRows, ushort GuardianAbilityPoints, Ff7GuardianResultRow[] Guardians)
{
    internal bool HasGuardianPage => GuardianAbilityPoints > 0 || Guardians.Length > 0;
}

internal sealed record Ff7GuardianResultRow(int Id, string Name, byte Level, bool LeveledUp, ushort? AbilityPoints, int[] LearnedAbilities)
{
    internal int Portrait { get; init; } = Id;
}

internal sealed record CrossoverGuestBattleRewards(BattleExperienceAwards Experience, ushort AbilityPoints)
{
    internal IReadOnlyDictionary<int, ushort> GuardianAbilityPoints { get; init; } = new Dictionary<int, ushort>();
    internal ImmutableDictionary<int, decimal>? ExperienceRemainders { get; init; }
    internal ImmutableDictionary<int, decimal>? GuardianExperienceRemainders { get; init; }
    internal ImmutableDictionary<string, decimal>? AdditionalGuardianExperienceRemainders { get; init; }

    internal CrossoverGuestBattleRewardPreview Preview(NativeCharacterVitals before, NativeCharacterVitals after, IReadOnlyList<Ff7BattleGuestVitalsBinding> guests, Func<int, string> guardianName)
    {
        List<string> characterRows = [];
        foreach (Ff7BattleGuestVitalsBinding guest in guests)
        {
            uint previous = before.Records[guest.OriginRow].Experience;
            uint current = after.Records[guest.OriginRow].Experience;
            if (current > previous)
            {
                int previousLevel = before.CharacterLevel(before.Records[guest.OriginRow]);
                int currentLevel = after.CharacterLevel(after.Records[guest.OriginRow]);
                string level = currentLevel == previousLevel ? "" : $"   Lv {previousLevel} → {currentLevel}";
                characterRows.Add($"{guest.OriginName}   +{current - previous} EXP{level}");
            }
        }
        Dictionary<int, BattleGuardianForceRewardPresentation> growth = NativeBattleResultPresentation.BuildGuardianForces(before, after).ToDictionary(guardian => guardian.Id);
        Dictionary<int, ushort> learningAp = GuardianAbilityPoints.Where(entry =>
        {
            byte ability = before.GuardianForces[entry.Key].Learning;
            return ability != 0 && !before.GuardianForces[entry.Key].HasLearnedAbility(ability) && after.GuardianForceAbilities(entry.Key).Any(candidate => candidate.Ability == ability);
        }).ToDictionary();
        IEnumerable<int> adjustedAp = learningAp.Where(entry => entry.Value != AbilityPoints).Select(entry => entry.Key);
        Ff7GuardianResultRow[] guardianRows = growth.Keys.Union(adjustedAp).Order().Select(id =>
        {
            BattleGuardianForceRewardPresentation? notice = growth.GetValueOrDefault(id);
            byte level = notice?.FinalLevel ?? NativeStatDefinitions.Level(after.GuardianForces[id].Experience, after.Definitions.GuardianForces[id]);
            ushort? points = learningAp.TryGetValue(id, out ushort awarded) && awarded != AbilityPoints ? awarded : null;
            return new Ff7GuardianResultRow(id, guardianName(id), level, notice?.FinalLevel > notice?.PreviousLevel, points, notice?.LearnedAbilityIds ?? []) { Portrait = after.GuardianPortraitId(id) };
        }).ToArray();
        return new(characterRows.ToArray(), learningAp.Count > 0 ? AbilityPoints : (ushort)0, guardianRows);
    }

    internal NativeCharacterVitals Apply(NativeCharacterVitals vitals, GameAssets game, IReadOnlyList<byte> guestRows, int permanentStatIncrement)
    {
        if (Experience.Characters.Count > 0 || Experience.GuardianForces.Count > 0)
        {
            vitals = vitals.AwardBattleExperience(Experience.Characters, Experience.GuardianForces, game.ReadNativeBattleExperienceDefinition(), guestRows, permanentStatIncrement);
        }
        foreach ((int id, ushort points) in GuardianAbilityPoints)
        {
            vitals = vitals.AwardGuardianForceAbilityPoints(id, points);
        }
        return vitals;
    }

    internal static CrossoverGuestBattleRewards Project(Ff7BattleReward reward, bool rewardsSuppressed, GameplaySaveComponentDocument document, GameplayTuning tuning, NativeCharacterVitals vitals, IReadOnlyList<byte> guestRows, GuardianForceGrowthRule? growth = null, CrossoverGuestExperience? conversion = null, CrossoverGuardianExperience? guardianConversion = null)
    {
        Dictionary<byte, ushort> characters = [];
        Dictionary<byte, ushort> guardianForces = [];
        if (rewardsSuppressed)
        {
            return new(new(characters, guardianForces), 0);
        }

        NewGamePlusRewardRules? newGamePlus = document.NewGamePlusRewards;
        ImmutableDictionary<int, decimal>? remainders = conversion?.Remainders;
        ImmutableDictionary<int, decimal>? guardianRemainders = guardianConversion?.Remainders;
        ImmutableDictionary<string, decimal>? additionalRemainders = guardianConversion?.AdditionalRemainders;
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
                    ushort points;
                    if (conversion is null)
                    {
                        points = ScaleExperience((long)reward.Experience * bonus, tuning.ExperienceMultiplier, newGamePlus);
                    }
                    else
                    {
                        int identity = conversion.Bindings.Single(binding => binding.OriginRow == row).OriginCharacter;
                        decimal multiplier = bonus * (newGamePlus is null ? tuning.ExperienceMultiplier : newGamePlus.ExperienceTenths / 10m);
                        (points, decimal carry) = conversion.Award(identity, vitals, character, reward.Experience, multiplier);
                        remainders = carry == 0 ? remainders!.Remove(identity) : remainders!.SetItem(identity, carry);
                    }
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
            int[] assigned = character.Junction.GuardianForceAssignments.Where(vitals.IsGuardianAvailable).ToArray();
            foreach (int id in assigned)
            {
                NativeGuardianForceVital guardian = vitals.GuardianForces[id];
                if (guardian.HitPoints == 0)
                {
                    continue;
                }
                ushort points;
                if (guardianConversion is null)
                {
                    long share = reward.Experience / assigned.Length;
                    if (growth?.AppliesTo(guardian) == true)
                    {
                        share = growth.ScaleSharedExperience(share);
                    }
                    points = ScaleExperience(share, tuning.GuardianExperienceMultiplier, newGamePlus);
                }
                else
                {
                    int bonus = growth?.AppliesTo(guardian) == true ? growth.SharedExperienceMultiplier : 1;
                    decimal multiplier = bonus * (newGamePlus is null ? tuning.GuardianExperienceMultiplier : newGamePlus.ExperienceTenths / 10m);
                    (points, decimal carry) = guardianConversion.Award(id, vitals, assigned.Length, reward.Experience, multiplier);
                    if (id < 16)
                    {
                        guardianRemainders = carry == 0 ? guardianRemainders!.Remove(id) : guardianRemainders!.SetItem(id, carry);
                    }
                    else
                    {
                        string identity = vitals.GetGuardianDefinition(id)!.Id;
                        additionalRemainders = carry == 0 ? additionalRemainders!.Remove(identity) : additionalRemainders!.SetItem(identity, carry);
                    }
                }
                if (points > 0)
                {
                    guardianForces[checked((byte)id)] = points;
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
        return new(new(characters, guardianForces), guardianAbilityPoints.Count == 0 ? (ushort)0 : abilityPoints)
        {
            GuardianAbilityPoints = guardianAbilityPoints,
            ExperienceRemainders = remainders,
            GuardianExperienceRemainders = guardianRemainders,
            AdditionalGuardianExperienceRemainders = additionalRemainders
        };
    }

    private static ushort ScaleExperience(long subtotal, int multiplier, NewGamePlusRewardRules? newGamePlus)
    {
        return newGamePlus?.ScaleExperience(checked((int)Math.Min(int.MaxValue, subtotal))) ?? checked((ushort)Math.Min(ushort.MaxValue, subtotal * multiplier));
    }
}
