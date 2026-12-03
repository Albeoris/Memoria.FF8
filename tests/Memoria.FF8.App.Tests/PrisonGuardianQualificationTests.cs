using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class PrisonGuardianQualificationTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PrisonMenuConsolidatesEarnedStockBeforeNativeAdmission(bool trained, bool endurance)
    {
        string fixture = endurance ? "App.Tests.PrisonGuardianQualificationTests.4" : trained ? "App.Tests.PrisonGuardianQualificationTests.3" : "App.Tests.PrisonGuardianQualificationTests.2";
        string snapshot = TestResources.FixturePath(fixture);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("prison-guardian-native-preparation");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        for (int step = 0; trained && !world.Events.CanOpenFieldMenu && step < 32; step++)
        {
            world.Apply(new(PlayerActionKind.Wait));
        }
        Assert.True(world.Events.CanOpenFieldMenu);
        Assert.Null(session.State.PendingBattleEncounter);
        int steps = 0;
        while (steps++ < 64 && (world.TryPrepareStrategicPrisonGuardian(prepareEndurance: endurance) || trained && world.TryPrepareStrategicArmoryMagic(preparePrisonDefense: true)))
        {
        }
        Assert.True(steps < 64);
        NativeCharacterVitals before = original.CharacterVitals!;
        NativeCharacterVitals after = session.State.CharacterVitals!;
        Assert.True(after.Records[0].Junction.MagicJunctions[0] == 25, $"HP slot {after.Records[0].Junction.MagicJunctions[0]}, Full-life {after.GetMagicCount(0, 25)}, Bio {after.GetMagicCount(0, 12)}.");
        Assert.True(after.GetMagicMaximumHitPoints(0) > before.GetMagicMaximumHitPoints(0));
        Assert.All(after.GetBattlePartyRows(3), row => Assert.True(after.GetMagicCount(row, 13) > 0));
        foreach (int spell in trained ? new[] { 12, 13 } : new[] { 12, 13, 25 })
        {
            Assert.Equal(Enumerable.Range(0, before.Records.Length).Sum(row => before.GetMagicCount(row, spell)),
                Enumerable.Range(0, after.Records.Length).Sum(row => after.GetMagicCount(row, spell)));
        }
        if (trained)
        {
            Assert.True(AutoPlayController.CanTrainCastlePrisonEndurance(before));
            if (endurance)
            {
                Assert.True(before.GuardianForces[5].HasLearnedAbility(40));
                Assert.True(before.GuardianForces[8].HasLearnedAbility(55));
                Assert.Equal(40, (byte)(after.Records[0].Junction.Abilities >> 16));
                Assert.Equal(55, (byte)(after.Records[2].Junction.Abilities >> 8));
                Assert.NotEqual(0, after.Records[2].Junction.MagicJunctions[5]);
                Assert.True(ProjectStat(after, 2).Speed > ProjectStat(before, 2).Speed);
            }
            else
            {
                Assert.Contains(before.GuardianForceAbilities(8), ability => ability is { Ability: 6, Learned: false });
                Assert.DoesNotContain(before.GuardianForceAbilities(8), ability => ability.Ability == 55);
            }
            Assert.Equal(23, after.Records[1].Junction.MagicJunctions[2]);
            Assert.InRange(ProjectStat(after, 1).Vitality, 245, 255);
            Assert.Equal(255, ProjectStat(after, 0).Vitality);
            Assert.Equal(0, session.State.Economy!.Items.Where(item => item.ItemId == 111).Sum(item => item.Count));
            int refinedCuraga = original.Economy!.Items.Where(item => item.ItemId == 111).Sum(item => item.Count) * 5;
            Assert.Equal(refinedCuraga + before.Records.Select((_, row) => before.GetMagicCount(row, 23)).Sum(),
                after.Records.Select((_, row) => after.GetMagicCount(row, 23)).Sum());
        }
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Assert.Equal(original.InputConfiguration!.CommandSeals, session.InputConfiguration!.CommandSeals);

        BattleNativePlayerStatistics ProjectStat(NativeCharacterVitals vitals, int row)
        {
            NativeCharacterVital character = vitals.Records[row];
            return world.BattleResources.ReadPlayerNativeStatRules(vitals, row)
                .Project(vitals.GetMagicInventory(row), new BattleNativeCharacterGrowth(character.HitPointBonus, [.. character.StatBonuses]));
        }
    }
}
