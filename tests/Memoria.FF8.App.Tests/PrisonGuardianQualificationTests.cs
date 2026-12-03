using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class PrisonGuardianQualificationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PrisonMenuConsolidatesEarnedStockBeforeNativeAdmission(bool trained)
    {
        string fixture = trained ? "App.Tests.PrisonGuardianQualificationTests.3" : "App.Tests.PrisonGuardianQualificationTests.2";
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
        while (steps++ < 64 && (world.TryPrepareStrategicPrisonGuardian() || trained && world.TryPrepareStrategicArmoryMagic(preparePrisonDefense: true)))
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
            Assert.Contains(before.GuardianForceAbilities(8), ability => ability is { Ability: 6, Learned: false });
            Assert.DoesNotContain(before.GuardianForceAbilities(8), ability => ability.Ability == 55);
            Assert.Equal(23, after.Records[1].Junction.MagicJunctions[2]);
            Assert.InRange(ProjectVitality(1), 245, 255);
            Assert.Equal(255, ProjectVitality(0));
            Assert.Equal(0, session.State.Economy!.Items.Where(item => item.ItemId == 111).Sum(item => item.Count));
            Assert.Equal(35 + before.Records.Select((_, row) => before.GetMagicCount(row, 23)).Sum(),
                after.Records.Select((_, row) => after.GetMagicCount(row, 23)).Sum());
        }
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Assert.Equal(original.InputConfiguration!.CommandSeals, session.InputConfiguration!.CommandSeals);

        int ProjectVitality(int row)
        {
            NativeCharacterVital character = after.Records[row];
            return world.BattleResources.ReadPlayerNativeStatRules(after, row)
                .Project(after.GetMagicInventory(row), new BattleNativeCharacterGrowth(character.HitPointBonus, [.. character.StatBonuses])).Vitality;
        }
    }
}
