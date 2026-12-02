using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicFieldResurrectionTests
{
    [Fact]
    public void PlayableFieldRevivesIncapacitatedAllyBeforeTheAuthoredBattle()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicFieldResurrectionTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(SceneKind.Field, original.Scene);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-field-resurrection");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        Assert.True(world.Events.CanOpenFieldMenu);
        Assert.True(world.PrepareStrategicAutoPlayParty(seedScan: false, saved.StrategicCombatActions));
        NativeCharacterVitals before = session.State.CharacterVitals!;
        int target = Assert.Single(before.GetBattlePartyRows(3), row => before.Records[row].HitPoints.IsZero);
        long frame = world.Events.Frame;

        Assert.True(world.TryApplyStrategicFieldRecovery());

        PlayerActionObservation command = Assert.Single(world.Events.ActionLog, observation => observation.Action.Kind == PlayerActionKind.UseFieldMagic);
        var (caster, spell, recipient) = NativeMagicMenuInput.Validate(command.Action);
        Assert.Equal(target, recipient);
        Assert.NotEqual(target, caster);
        Assert.True(NativeCharacterVitals.IsFieldResurrectionMagic(world.BattleResources.ReadPlayerNativeStatRules(before, caster).MagicRecords[spell][7]));
        NativeCharacterVitals after = session.State.CharacterVitals!;
        Assert.True(after.Records[target].HitPoints.IsPositive);
        Assert.Equal(0, after.Records[target].Status & 1);
        Assert.Equal(before.GetMagicCount(caster, spell) - 1, after.GetMagicCount(caster, spell));
        Assert.Equal(frame, world.Events.Frame);
        Assert.Equal(original.CrtRandom, session.State.CrtRandom);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Assert.Null(session.State.PendingBattleEncounter);
    }
}
