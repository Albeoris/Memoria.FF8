using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeGuardianForceGrowthTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void SharedExperienceReceiptsPreserveEarlierBasesAndTheEscapeFraction(string installationVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(directory), "Configure the corresponding installed game.");
        using GameAssets assets = new(directory!);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(0).ToggleGuardianForceJunction(0, 0).RebuildParty().Rest();
        int level = vitals.CharacterLevel(vitals.Records[0]);
        BattleEnemyRewardDefinition original = new(8, 20, 20, 30, 255, false, 0, Enumerable.Repeat(new BattleStock(0, 0), 12).ToImmutableArray());
        Dictionary<int, BattleEnemyRewardDefinition> definitions = new() { [0] = original, [1] = original, [2] = original };
        BattleEnemyDefeat[] defeats =
        [
            new(0, level, BattleDefeatCredit.Unattributed, null, null, false, -1) { SharedExperience = new(5, 16, 80) },
            new(1, level, BattleDefeatCredit.Unattributed, null, null, false, -1) { SharedExperience = new(5, 16, 320) }
        ];
        BattleEnemyRemainingExperience[] escaped = [new(2, level, 100, 50, 5) { SharedExperience = 320 }];
        GameplayTuning tuning = new() { SharedExperienceOnDefeat = new(0x20000000, 4) };
        var saved = JsonSerializer.SerializeToUtf8Bytes((defeats, escaped, tuning), new JsonSerializerOptions { IncludeFields = true });
        var (restoredDefeats, restoredEscape, restoredTuning) = JsonSerializer.Deserialize<(BattleEnemyDefeat[], BattleEnemyRemainingExperience[], GameplayTuning)>(saved, new JsonSerializerOptions { IncludeFields = true });
        BattleExperienceAwards experience = NativeBattleRewardDistribution.Experience(restoredDefeats, vitals, definitions, false, restoredEscape, restoredTuning, [0]);
        const ushort total = 4 * (80 + 320 + 160);
        Assert.Equal(total, experience.Characters[0]);
        Assert.Equal(total, experience.GuardianForces[0]);
        Assert.Throws<InvalidDataException>(() => NativeBattleRewardDistribution.Experience(defeats, vitals, definitions, false, escaped, new(), [0]));
    }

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

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void CharacterExperienceSeparatesShareAndKillerCreditAndRestoresTheSavedSetting(string installationVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(directory), "Configure the corresponding installed game.");
        using GameAssets assets = new(directory!);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(0).ToggleGuardianForceJunction(0, 0).RebuildParty().Rest();
        const byte boostAbility = 65;
        const byte blockAbility = 66;
        const uint boostMask = 0x80;
        const uint blockMask = 0x100;
        NativeStatDefinitions definitions = vitals.Definitions with
        {
            CharacterStatusPassiveFlags = vitals.Definitions.CharacterStatusPassiveFlags.SetItem(boostAbility - 58, boostMask).SetItem(blockAbility - 58, blockMask)
        };
        vitals = vitals with { Definitions = definitions };
        NativeCharacterVital member = vitals.Records[0];
        GameplayTuning tuning = new() { ExperienceBoostPassiveMask = boostMask, ExperienceBlockPassiveMask = blockMask, UseSavedExperienceSetting = true };
        uint option = assets.ReadNewGameInputConfiguration().Options | 0x34000000u;
        NativeInputConfiguration input = assets.ReadNewGameInputConfiguration() with { Options = option };
        NativeInputConfiguration disabled = JsonSerializer.Deserialize<NativeInputConfiguration>(JsonSerializer.SerializeToUtf8Bytes(input.WithExperienceDisabled(true)))!;
        disabled.Validate();
        Assert.True(disabled.ExperienceDisabled);
        Assert.Equal(input.CommandSeals, disabled.CommandSeals);
        Assert.Equal(input.Options, disabled.WithExperienceDisabled(false).Options);
        Assert.False(tuning.SuppressesCharacterExperience(input.Options));
        Assert.False(tuning.SuppressesCharacterExperience(input.Options | 0x200));
        Assert.True(tuning.SuppressesCharacterExperience(disabled.Options));

        byte level = NativeStatDefinitions.Level(member.Experience, definitions.Characters[member.CharacterId]);
        BattleEnemyDefeat[] defeats = [new(0, level, BattleDefeatCredit.Character, 0, null, false, -1) { NativeCommand = 1 }];
        Dictionary<int, BattleEnemyRewardDefinition> rewards = new()
        {
            [0] = new(10, 5, 20, 30, 255, false, 0, Enumerable.Repeat(new BattleStock(0, 0), 12).ToImmutableArray())
        };
        BattleExperienceAwards Award(uint abilities, bool noExperience = false, ushort status = 0)
        {
            vitals.Records[0] = member with { Junction = member.Junction with { Abilities = abilities }, Status = status };
            return NativeBattleRewardDistribution.Experience(defeats, vitals, rewards, false, tuning: tuning, suppressCharacterExperience: noExperience);
        }

        Assert.Equal(60, Award(0).Characters[0]);
        Assert.Equal(80, Award(boostAbility).Characters[0]);
        Assert.False(Award(blockAbility).Characters.ContainsKey(0));
        Assert.False(Award((uint)(boostAbility << 8) | blockAbility).Characters.ContainsKey(0));
        Assert.False(Award(boostAbility, status: 4).Characters.ContainsKey(0));
        BattleExperienceAwards off = Award(boostAbility, tuning.SuppressesCharacterExperience(disabled.Options));
        Assert.False(off.Characters.ContainsKey(0));
        Assert.Equal(Award(0).GuardianForces[0], off.GuardianForces[0]);
    }


    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void SharedExperienceClampsTheScaleBeforeHpFractionAndUsesTheSignedFallback(string installationVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(directory), "Configure the corresponding installed game.");
        using GameAssets assets = new(directory!);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        int partyLevel = vitals.CharacterLevel(vitals.Records[0]);
        Assert.InRange(partyLevel, 6, 12);
        GameplayTuning tuning = new() { SharedExperienceScaleLimit = 25000 };
        Dictionary<int, BattleEnemyRewardDefinition> rewards = new()
        {
            [0] = new(0, 10000, 20, 30, 255, false, 0, Enumerable.Repeat(new BattleStock(0, 0), 12).ToImmutableArray())
        };
        BattleEnemyDefeat[] defeated = [new(0, 100, BattleDefeatCredit.Unattributed, null, null, false, -1) { NativeCommand = 1 }];
        Assert.Equal(25000, NativeBattleRewardDistribution.Experience(defeated, vitals, rewards, false, tuning: tuning).Characters[0]);

        int Sample(int level, int maximum, int current, GameplayTuning? rules)
        {
            BattleEnemyRemainingExperience[] escaped = [new(0, level, maximum, current, null)];
            return NativeBattleRewardDistribution.Experience([], vitals, rewards, false, escaped, rules).Characters[0];
        }

        Assert.Equal(21474, Sample(100, 100000, 10000, tuning));
        Assert.Equal(12500, Sample(100, 100000, 50000, tuning));
        Assert.Equal(21474, Sample(1, 100001, 50000, tuning));
        Assert.Equal(1, Sample(1, 100001, 50000, null));
        Assert.Equal(25000, Sample(100, 100000, 0, tuning));
    }

}
