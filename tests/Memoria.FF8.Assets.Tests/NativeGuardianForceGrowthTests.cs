using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeGuardianForceGrowthTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR", 32, 32, 91, 2, 2, 1)]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR", 64, 192, 91, 2, 2, 1)]
    [InlineData("MEMORIA_FF8_GAME_DIR", 32, 32, 90, 3, 4, null)]
    public void Learned_Gf_growth_scales_shared_experience_and_ap_and_preserves_kill_credit(string installationVariable, int basePoints, int notice, int ability, int experienceMultiplier, int apMultiplier, int? displayShift)
    {
        string? directory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(directory), "Configure the corresponding installed game.");
        using GameAssets assets = new(directory!);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(0).AcquireGuardianForce(1).ToggleGuardianForceJunction(0, 0).ToggleGuardianForceJunction(0, 1).RebuildParty().Rest();
        const byte growthGuardian = 1;
        const byte ordinaryGuardian = 0;
        NativeGuardianForceVital learner = vitals.GuardianForces[growthGuardian];
        int learning = vitals.GuardianForceAbilities(growthGuardian).First(item => !item.Learned && item.Ability != ability).Ability;
        vitals.GuardianForces[growthGuardian] = learner with { LearnedBank = learner.LearnedBank with { High = learner.LearnedBank.High | (1UL << (ability - 64)) }, Learning = checked((byte)learning) };
        BattlePartyResult[] party = vitals.CombatParty.Where(row => row != 255).Select(row =>
        {
            NativeCharacterVital member = vitals.Records[row];
            return new BattlePartyResult(row, member.CharacterId, member.HitPoints.Minimum, member.HitPoints.Minimum, member.Status, member.Status, []);
        }).ToArray();
        byte level = NativeStatDefinitions.Level(vitals.Records[0].Experience, vitals.Definitions.Characters[vitals.Records[0].CharacterId]);
        BattleEnemyDefeat[] defeats = [new(0, level, BattleDefeatCredit.GuardianForce, 0, growthGuardian, false, -1) { NativeCommand = 254 }];
        Dictionary<int, BattleEnemyRewardDefinition> definitions = new()
        {
            [0] = new(10, 20, 20, 30, 255, false, 0, Enumerable.Repeat(new BattleStock(0, 0), 12).ToImmutableArray())
        };
        BattleEncounterOccurrence encounter = new("guardian-growth-fixture", 0, new string('A', 64), SceneKind.Field, 0, 0, new string('B', 64), null);
        ushort kills = learner.KillCount!.Value;
        BattleResult original = new(encounter, BattleOutcome.Victory, party, [], [0], [0, 1], false, BattleRewardPolicy.NativeCombat, defeats)
        {
            EnemySlotCount = 1,
            GuardianForceCounterChanges = [new(growthGuardian, kills, unchecked((ushort)(kills + 1)), learner.DeathCount, learner.DeathCount)]
        };
        GuardianForceGrowthRule rule = new(ability, experienceMultiplier, apMultiplier, displayShift, RespectSavedExperienceSetting: true);
        NativeEconomy economy = assets.ReadNewGameEconomy();
        Dictionary<int, int> points = new() { [0] = basePoints };
        NativeBattleExperienceDefinition experience = assets.ReadNativeBattleExperienceDefinition();
        BattleResultOwners Project(BattleResult result) => BattleResultProjection.Apply(result, vitals, economy, points, definitions, experience, null, false);

        Assert.False(rule.SuppressesSharedExperience(0x00020001));
        Assert.True(rule.SuppressesSharedExperience(0x00020101));
        BattleResult selected = JsonSerializer.Deserialize<BattleResult>(JsonSerializer.SerializeToUtf8Bytes(original with { GuardianForceGrowth = rule }))!;
        BattleRewardSummary baseline = Project(original).Rewards;
        BattleResultOwners grown = Project(selected);
        Assert.Equal(basePoints * apMultiplier, grown.Rewards.GuardianForceAbilityPoints[growthGuardian]);
        Assert.Equal(basePoints, grown.Rewards.GuardianForceAbilityPoints[ordinaryGuardian]);
        Assert.Equal<ushort?>((ushort)notice, grown.Rewards.AbilityPointsNotice);
        Assert.Equal(baseline.CharacterExperience.OrderBy(pair => pair.Key), grown.Rewards.CharacterExperience.OrderBy(pair => pair.Key));
        Assert.Equal(baseline.GuardianForceExperience[growthGuardian] + 40 * (experienceMultiplier - 1), grown.Rewards.GuardianForceExperience[growthGuardian]);
        Assert.Equal(baseline.GuardianForceExperience[ordinaryGuardian], grown.Rewards.GuardianForceExperience[ordinaryGuardian]);
        Assert.Equal(vitals.GuardianForces[growthGuardian].Experience + grown.Rewards.GuardianForceExperience[growthGuardian], grown.CharacterVitals.GuardianForces[growthGuardian].Experience);

        BattleRewardSummary suppressed = Project(selected with { SuppressGuardianSharedExperience = true }).Rewards;
        Assert.Equal(baseline.GuardianForceExperience[growthGuardian] - 40, suppressed.GuardianForceExperience[growthGuardian]);
        Assert.Equal(0, suppressed.GuardianForceExperience[ordinaryGuardian]);
        Assert.Equal(basePoints * apMultiplier, suppressed.GuardianForceAbilityPoints[growthGuardian]);
    }
}
