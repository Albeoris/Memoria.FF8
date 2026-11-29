using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicFieldPetrifyRecoveryTests
{
    [Fact]
    public void NativeReserveEsunaClearsActivePetrifyBeforeOrdinaryFieldRecovery()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicFieldPetrifyRecoveryTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        NativeCharacterVitals before = original.CharacterVitals!;
        Assert.Equal(669, original.FieldId);
        Assert.Equal(177, original.AppliedBattleResultIds.Length);
        Assert.Null(original.PendingBattleEncounter);
        Assert.True(before.DreamEnabled);
        Assert.Equal(new byte[] { 2, 0 }, before.GetBattlePartyRows(3));
        Assert.Equal((8, 713, 4), ((int)before.Records[0].CharacterId, (int)before.Records[0].HitPoints.Minimum, (int)before.Records[0].Status));
        Assert.Equal(0, before.GetMagicCount(0, 27));
        Assert.Equal(0, before.GetMagicCount(2, 27));
        Assert.Equal(4, before.GetMagicCount(1, 27));
        Assert.True(before.IsMenuCharacterAvailable(1, original.WorldControls));

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-field-petrify");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(before.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);

        GameSession blocked = new(original);
        using (GameWorld world = new(blocked, directory, resources: resources.Resources))
        {
            world.EnsureField();
            NativeInputConfiguration input = blocked.InputConfiguration!;
            blocked.SetInputConfiguration(input with { Options = input.Options | ((uint)(NativeCommandSeal.Magic | NativeCommandSeal.Item) << 24) });
            Assert.True(world.Events.CanOpenFieldMenu);
            Assert.False(world.TryApplyStrategicFieldRecovery());
            Assert.Equal(before.Records[0].Status, blocked.State.CharacterVitals!.Records[0].Status);
            Assert.Equal(4, blocked.State.CharacterVitals.GetMagicCount(1, 27));
        }

        GameSession session = new(original);
        using (GameWorld world = new(session, directory, resources: resources.Resources))
        {
            world.EnsureField();
            Assert.True(world.Events.CanOpenFieldMenu);
            Assert.True(world.TryApplyStrategicFieldRecovery());
            PlayerActionObservation command = Assert.Single(world.Events.ActionLog, input => input.Action.Kind == PlayerActionKind.UseFieldMagic);
            Assert.Equal("1:27:0", command.Action.Text);
            Assert.True(command.Result.Accepted);
            NativeCharacterVitals healed = session.State.CharacterVitals!;
            Assert.Equal(0, healed.Records[0].Status);
            Assert.Equal(before.Records[0].HitPoints, healed.Records[0].HitPoints);
            Assert.Equal(before.Records[2].Status, healed.Records[2].Status);
            Assert.Equal(before.Records[2].HitPoints, healed.Records[2].HitPoints);
            Assert.Equal(before.CombatParty, healed.CombatParty);
            Assert.Equal(3, healed.GetMagicCount(1, 27));
            Assert.Equal(0, healed.GetMagicCount(0, 27));
            Assert.Equal(before.GetMagicCount(3, 27), healed.GetMagicCount(3, 27));
            Assert.Equal(original.Economy!.Items, session.State.Economy!.Items);
            Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
            Assert.Equal(original.FieldId, session.State.FieldId);
        }
    }
}
