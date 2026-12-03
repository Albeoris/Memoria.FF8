using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class PrisonGuardianQualificationTests
{
    [Fact]
    public void PrisonMenuConsolidatesEarnedStockBeforeNativeAdmission()
    {
        string snapshot = TestResources.FixturePath("App.Tests.PrisonGuardianQualificationTests.2");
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
        Assert.True(world.Events.CanOpenFieldMenu);
        Assert.Null(session.State.PendingBattleEncounter);
        int steps = 0;
        while (steps++ < 32 && world.TryPrepareStrategicPrisonGuardian())
        {
        }
        Assert.True(steps < 32);
        NativeCharacterVitals before = original.CharacterVitals!;
        NativeCharacterVitals after = session.State.CharacterVitals!;
        Assert.Equal(25, after.Records[0].Junction.MagicJunctions[0]);
        Assert.True(after.GetMagicMaximumHitPoints(0) > before.GetMagicMaximumHitPoints(0));
        Assert.All(after.GetBattlePartyRows(3), row => Assert.True(after.GetMagicCount(row, 13) > 0));
        foreach (int spell in new[] { 12, 13, 25 })
        {
            Assert.Equal(Enumerable.Range(0, before.Records.Length).Sum(row => before.GetMagicCount(row, spell)),
                Enumerable.Range(0, after.Records.Length).Sum(row => after.GetMagicCount(row, spell)));
        }
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Assert.Equal(original.InputConfiguration!.CommandSeals, session.InputConfiguration!.CommandSeals);
    }
}
