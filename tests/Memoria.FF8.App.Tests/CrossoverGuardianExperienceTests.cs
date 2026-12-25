using System.Collections.Immutable;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF8.Tests;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuardianExperienceTests
{
    [Fact]
    public void Each_guardian_uses_its_own_level_and_follows_its_owner_change()
    {
        NativeCharacterVitals vitals = Party();
        vitals.Records[0] = vitals.Records[0] with { Experience = 99000, Junction = vitals.Records[0].Junction with { GuardianForces = 7 } };
        vitals.Records[1] = vitals.Records[1] with { Junction = vitals.Records[1].Junction with { GuardianForces = 0 } };
        vitals.Records[2] = vitals.Records[2] with { Junction = vitals.Records[2].Junction with { GuardianForces = 0 } };
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Experience = 4500 };
        vitals.GuardianForces[1] = vitals.GuardianForces[1] with { Experience = 9500 };
        vitals.GuardianForces[2] = vitals.GuardianForces[2] with { HitPoints = 0 };
        GameplaySaveComponentDocument document = CompletedSaveFixture.Document() with { NewGamePlusRewards = null };
        CrossoverGuardianExperience conversion = Conversion();
        GameplayTuning tuning = new() { ExperienceMultiplier = 0 };
        Ff7BattleReward victory = new(0, 3, 0, []);
        CrossoverGuestBattleRewards first = CrossoverGuestBattleRewards.Project(victory, false, document, tuning, vitals, [0], guardianConversion: conversion);
        Assert.Empty(first.Experience.Characters);
        Assert.Equal((ushort)5, first.Experience.GuardianForces[0]);
        Assert.Equal((ushort)1, first.Experience.GuardianForces[1]);
        Assert.DoesNotContain((byte)2, first.Experience.GuardianForces.Keys);
        Assert.Equal(0.25m, Assert.Single(first.GuardianExperienceRemainders!).Value);

        vitals.GuardianForces[1] = vitals.GuardianForces[1] with { Experience = 9501 };
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = 5 } };
        vitals.Records[1] = vitals.Records[1] with { Experience = 1, Junction = vitals.Records[1].Junction with { GuardianForces = 2 } };
        conversion = conversion with { Remainders = first.GuardianExperienceRemainders! };
        CrossoverGuestBattleRewards next = CrossoverGuestBattleRewards.Project(victory, false, document, tuning, vitals, [1], guardianConversion: conversion);
        Assert.Equal((ushort)4, next.Experience.GuardianForces[1]);
        Assert.Empty(next.GuardianExperienceRemainders!);
    }

    [Fact]
    public void Fractional_guest_experience_follows_the_package_identity_across_a_guardian_reorder()
    {
        GuardianDefinition extra = new() { Id = "tests/echo", Name = "Echo", Effects = [new(GuardianEffectKind.Native)] };
        NativeCharacterVitals vitals = Party().WithGuardianRoster([extra]).AcquireGuardianForce(16);
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = 1u << 16 } };
        vitals.GuardianForces[16] = vitals.GuardianForces[16] with { Experience = 9500, HitPoints = 1 };
        GameplaySaveComponentDocument document = CompletedSaveFixture.Document() with { NewGamePlusRewards = null };
        GameplayTuning tuning = new() { ExperienceMultiplier = 0 };
        CrossoverGuestBattleRewards first = CrossoverGuestBattleRewards.Project(new(0, 1, 0, []), false, document, tuning, vitals, [0], guardianConversion: Conversion());
        Assert.Empty(first.GuardianExperienceRemainders!);
        Assert.Equal(0.25m, first.AdditionalGuardianExperienceRemainders![extra.Id]);
        Assert.Equal((ushort)1, first.Experience.GuardianForces[16]);

        vitals.GuardianForces[16] = vitals.GuardianForces[16] with { Experience = 9501 };
        NativeCharacterVitals reordered = vitals.WithGuardianRoster([extra with { Id = "tests/other" }, extra]);
        CrossoverGuardianExperience conversion = Conversion() with { AdditionalRemainders = first.AdditionalGuardianExperienceRemainders };
        CrossoverGuestBattleRewards next = CrossoverGuestBattleRewards.Project(new(0, 3, 0, []), false, document, tuning, reordered, [0], guardianConversion: conversion);
        Assert.Equal((ushort)4, next.Experience.GuardianForces[17]);
        Assert.Empty(next.AdditionalGuardianExperienceRemainders!);
    }

    [Fact]
    public void Repeated_single_point_shares_cross_the_same_bands_as_a_single_reward()
    {
        NativeCharacterVitals vitals = Party();
        CrossoverGuardianExperience conversion = Conversion();
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Experience = 0 };
        // Three GFs share the cost of the first five levels, 1² + 2² + 3² + 4² + 5².
        Assert.Equal(((ushort)2500, 0m), conversion.Award(0, vitals, 3, 165, 1));
        for (int i = 0; i < 165; i++)
        {
            (ushort points, decimal carry) = conversion.Award(0, vitals, 3, 1, 1);
            conversion = conversion with { Remainders = conversion.Remainders.SetItem(0, carry) };
            vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Experience = vitals.GuardianForces[0].Experience + points };
        }
        Assert.Equal(2500u, vitals.GuardianForces[0].Experience);
        Assert.Equal(0m, conversion.Remainders[0]);
    }

    [Fact]
    public void Guardian_bonuses_and_new_game_plus_apply_after_conversion_without_rescaling_carry()
    {
        NativeCharacterVitals vitals = Party();
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Experience = 0 };
        GameplaySaveComponentDocument document = CompletedSaveFixture.Document() with { NewGamePlusRewards = new() { ExperienceTenths = 15 } };
        CrossoverGuardianExperience conversion = Conversion();
        GuardianForceGrowthRule growth = new(1);
        Assert.True(growth.AppliesTo(vitals.GuardianForces[0]));
        GameplayTuning tuning = new() { GuardianExperienceMultiplier = 99 };
        Ff7BattleReward victory = new(0, 5, 0, []);
        CrossoverGuestBattleRewards boosted = CrossoverGuestBattleRewards.Project(victory, false, document, tuning, vitals, [0], growth, guardianConversion: conversion);
        Assert.Equal((ushort)3000, boosted.Experience.GuardianForces[0]);
        conversion = conversion with { Remainders = conversion.Remainders.Add(0, 0.25m) };
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Experience = 9500 };
        CrossoverGuestBattleRewards partial = CrossoverGuestBattleRewards.Project(victory with { Experience = 1 }, false, document, tuning, vitals, [0], growth, guardianConversion: conversion);
        Assert.Equal((ushort)4, partial.Experience.GuardianForces[0]);
        Assert.Empty(partial.GuardianExperienceRemainders!);
        Assert.Equal(((ushort)0, 0.25m), conversion.Award(0, vitals, 1, 500, 0));
        Assert.Equal(((ushort)0, 0.25m), conversion.Award(0, vitals, 1, 0, 2));
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Experience = 49499 };
        Assert.Equal(((ushort)1, 0m), conversion.Award(0, vitals, 1, 100, 0.5m));
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Experience = 49500 };
        Assert.Equal(((ushort)0, 0m), conversion.Award(0, vitals, 1, 100, 1));
    }

    [Fact]
    public void Installed_prices_cover_every_guardian_and_match_the_progression_examples()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root) && Directory.Exists(ff8Root), "Select both original game installations.");
        Ff7Installation installed = Ff7Installation.Discover(ff7Root!);
        var kernel = KernelArchive.Read(File.ReadAllBytes(installed.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7NativeGrowth growth = new(KernelGrowthTables.Read(kernel[2].Data.Span));
        using GameAssets game = new(ff8Root!);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        CrossoverGuardianExperience conversion = Conversion() with { Growth = growth };
        NativeGuardianForceVital shiva = vitals.GuardianForces[1];
        foreach ((uint reward, int single, int three) in new (uint, int, int)[] { (5199, 13, 9), (61828, 29, 21), (518920, 59, 41), (2452173, 98, 69) })
        {
            Assert.Equal(single, NativeStatDefinitions.Level(shiva.Experience + conversion.Award(1, vitals, 1, reward, 1).Points, vitals.Definitions.GuardianForces[1]));
            Assert.Equal(three, NativeStatDefinitions.Level(shiva.Experience + conversion.Award(1, vitals, 3, reward, 1).Points, vitals.Definitions.GuardianForces[1]));
        }
        for (int id = 0; id < vitals.GuardianForces.Length; id++)
        {
            NativeStatCurve native = vitals.Definitions.GuardianForces[id];
            for (int level = 1; level < 100; level++)
            {
                uint start = NativeStatDefinitions.ExperienceForLevel(level, native);
                uint cost = NativeStatDefinitions.ExperienceForLevel(level + 1, native) - start;
                vitals.GuardianForces[id] = vitals.GuardianForces[id] with { Experience = start };
                uint reward = checked(growth.LevelCost(0, level) * cost / 100);
                Assert.Equal(((ushort)cost, 0m), conversion.Award(id, vitals, 5, reward, 1));
            }
        }
    }

    private static NativeCharacterVitals Party()
    {
        NativeCharacterVitals vitals = CompletedSaveFixture.State().CharacterVitals!;
        NativeStatCurve curve = vitals.Definitions.GuardianForces[0] with { ExperienceStep = 50 };
        return vitals with { Definitions = vitals.Definitions with { GuardianForces = Enumerable.Repeat(curve, 16).ToImmutableArray() } };
    }

    private static CrossoverGuardianExperience Conversion()
    {
        return new(new(0, 500), CrossoverGuestExperienceTests.SquareCostGrowth(), ImmutableDictionary<int, decimal>.Empty);
    }
}
