using System.Collections.Immutable;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF8.Tests;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuestExperienceTests
{
    [Fact]
    public void Personal_progress_crosses_each_band_and_scales_only_the_converted_gain()
    {
        NativeCharacterVitals vitals = Party();
        NativeCharacterVital guest = vitals.Records[0] with { Experience = 6500 };
        CrossoverGuestExperience conversion = Conversion();
        // The synthetic curve charges 6² then 7². A half bar leaves 18 points to go.
        Assert.Equal(((ushort)500, 0m), conversion.Award(0, vitals, guest, 18, 1));
        Assert.Equal(((ushort)1500, 0m), conversion.Award(0, vitals, guest, 67, 1));
        Assert.Equal(((ushort)3000, 0m), conversion.Award(0, vitals, guest, 67, 2));
        Assert.Equal(((ushort)1000, 0m), conversion.Award(0, vitals, guest with { Experience = 0 }, 1, 1));
        Assert.Equal(((ushort)1, 0m), conversion.Award(0, vitals, guest with { Experience = 98999 }, 9999, 2));
        Assert.Equal(((ushort)1, 0m), conversion.Award(0, vitals, guest with { Experience = 98999 }, 100, 0.5m));
        Assert.Equal(((ushort)0, 0m), conversion.Award(0, vitals, guest with { Experience = 99000 }, 9999, 1));
        Assert.Equal(((ushort)1000, 0m), conversion.Award(0, vitals with { MaximumCharacterLevel = 300 }, guest with { Experience = 298000 }, 298 * 298, 1));
    }

    [Fact]
    public void Fractions_follow_guest_identity_across_party_changes_and_disabled_rewards()
    {
        NativeCharacterVitals vitals = Party();
        vitals.Records[0] = vitals.Records[0] with { Experience = 60000 };
        vitals.Records[1] = vitals.Records[1] with { Experience = 6500 };
        GameplaySaveComponentDocument document = CompletedSaveFixture.Document() with { NewGamePlusRewards = new() { ExperienceTenths = 15 } };
        CrossoverGuestExperience conversion = Conversion();
        Ff7BattleReward reward = new(0, 1, 0, []);
        GameplayTuning tuning = new() { ExperienceMultiplier = 99 };
        CrossoverGuestBattleRewards first = CrossoverGuestBattleRewards.Project(reward, false, document, tuning, vitals, [0, 1], conversion: conversion);
        Assert.DoesNotContain((byte)0, first.Experience.Characters.Keys);
        Assert.Equal((ushort)41, first.Experience.Characters[1]);
        Assert.Equal(1000m / 3600 * 1.5m, first.ExperienceRemainders![0], 12);
        Assert.Equal(2m / 3, first.ExperienceRemainders[1], 12);
        ImmutableDictionary<int, decimal> saved = first.ExperienceRemainders;
        conversion = conversion with { Remainders = saved, Bindings = [conversion.Bindings[0] with { HostSlot = 2, StoryCharacter = 6 }] };
        CrossoverGuestBattleRewards suppressed = CrossoverGuestBattleRewards.Project(reward, true, document, tuning, vitals, [0], conversion: conversion);
        Assert.Null(suppressed.ExperienceRemainders);
        foreach (ushort status in new ushort[] { 1, 4 })
        {
            vitals.Records[0] = vitals.Records[0] with { Status = status };
            CrossoverGuestBattleRewards blocked = CrossoverGuestBattleRewards.Project(reward, false, document, tuning, vitals, [0], conversion: conversion);
            Assert.Empty(blocked.Experience.Characters);
            Assert.Same(saved, blocked.ExperienceRemainders);
        }
        vitals.Records[0] = vitals.Records[0] with { Status = 0 };
        CrossoverGuestBattleRewards next = CrossoverGuestBattleRewards.Project(reward with { Experience = 3 }, false, document with { NewGamePlusRewards = null }, new(), vitals, [0], conversion: conversion);
        Assert.Equal((ushort)1, next.Experience.Characters[0]);
        Assert.Equal(0.25m, next.ExperienceRemainders![0], 12);
        Assert.Equal(saved[1], next.ExperienceRemainders[1]);
    }

    [Fact]
    public void Personal_boost_and_block_apply_after_conversion_and_leave_guardian_shares_alone()
    {
        NativeCharacterVitals vitals = Party();
        vitals = vitals with { Definitions = vitals.Definitions with { CharacterStatusPassiveFlags = ImmutableArray.CreateRange(Enumerable.Repeat(1u, 20)) } };
        NativeCharacterVital guest = vitals.Records[0];
        vitals.Records[0] = guest with { Experience = 6500, Junction = guest.Junction with { Abilities = 58 } };
        GameplaySaveComponentDocument document = CompletedSaveFixture.Document() with { NewGamePlusRewards = null };
        Ff7BattleReward victory = new(0, 67, 0, []);
        CrossoverGuestExperience conversion = Conversion();
        CrossoverGuestBattleRewards boosted = CrossoverGuestBattleRewards.Project(victory, false, document, new() { ExperienceBoostPassiveMask = 1 }, vitals, [0], conversion: conversion);
        CrossoverGuestBattleRewards blocked = CrossoverGuestBattleRewards.Project(victory, false, document, new() { ExperienceBlockPassiveMask = 1 }, vitals, [0], conversion: conversion);
        Assert.Equal((ushort)3000, boosted.Experience.Characters[0]);
        Assert.Empty(blocked.Experience.Characters);
        Assert.Equal((ushort)67, boosted.Experience.GuardianForces[0]);
        Assert.Equal(boosted.Experience.GuardianForces, blocked.Experience.GuardianForces);
    }

    [Fact]
    public void Installed_cloud_curve_advances_the_entire_roster_and_split_rewards_match_one_victory()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root) && Directory.Exists(ff8Root), "Select both original game installations.");
        Ff7Installation installed = Ff7Installation.Discover(ff7Root!);
        var kernel = KernelArchive.Read(File.ReadAllBytes(installed.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7NativeGrowth growth = new(KernelGrowthTables.Read(kernel[2].Data.Span));
        using GameAssets game = new(ff8Root!);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        CrossoverGuestExperience conversion = Conversion() with { Growth = growth };
        for (byte id = 0; id < vitals.Definitions.Characters.Length; id++)
        {
            NativeStatCurve curve = vitals.Definitions.Characters[id];
            for (int level = 2; level < 100; level++)
            {
                uint start = NativeStatDefinitions.ExperienceForLevel(level, curve);
                uint end = NativeStatDefinitions.ExperienceForLevel(level + 1, curve);
                NativeCharacterVital guest = vitals.Records[0] with { CharacterId = id, Experience = start };
                uint cost = growth.Threshold(0, level - 1) - growth.Threshold(0, level - 2);
                Assert.Equal((checked((ushort)(end - start)), 0m), conversion.Award(id, vitals, guest, cost, 1));
            }
        }
        NativeCharacterVital squall = vitals.Records[0] with { Experience = 6500 };
        Assert.Equal(((ushort)1500, 0m), conversion.Award(0, vitals, squall, 455, 1));
        Assert.Equal((ushort)23481, conversion.Award(0, vitals, squall, 61828, 1).Points);
        Assert.Equal((ushort)53495, conversion.Award(0, vitals, squall, 518920, 1).Points);
        for (int i = 0; i < 455; i++)
        {
            (ushort points, decimal carry) = conversion.Award(0, vitals, squall, 1, 1);
            conversion = conversion with { Remainders = conversion.Remainders.SetItem(0, carry) };
            squall = squall with { Experience = squall.Experience + points };
        }
        Assert.Equal(8000u, squall.Experience);
        Assert.Equal(0m, conversion.Remainders[0]);
    }

    private static NativeCharacterVitals Party()
    {
        NativeCharacterVitals vitals = CompletedSaveFixture.State().CharacterVitals!;
        NativeStatCurve curve = vitals.Definitions.Characters[0] with { ExperienceStep = 100 };
        return vitals with { Definitions = vitals.Definitions with { Characters = Enumerable.Repeat(curve, 11).ToImmutableArray() } };
    }

    internal static Ff7NativeGrowth SquareCostGrowth()
    {
        byte[] section = new byte[3988];
        for (int band = 0; band < 8; band++)
        {
            section[0x21C + band * 2] = 10;
        }
        return new(KernelGrowthTables.Read(section));
    }

    private static CrossoverGuestExperience Conversion()
    {
        Ff7BattleGuestVitalsBinding first = new(Guid.NewGuid(), new string('0', 64), 0, 0, 0, 0, 100, 100, 7, 1, 1, 1);
        Ff7BattleGuestVitalsBinding second = first with { HostSlot = 1, StoryCharacter = 1, OriginCharacter = 1, OriginRow = 1 };
        return new(new(0, 1), SquareCostGrowth(), [first, second], ImmutableDictionary<int, decimal>.Empty);
    }
}
