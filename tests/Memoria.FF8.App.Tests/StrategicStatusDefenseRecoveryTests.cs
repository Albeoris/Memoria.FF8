using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicStatusDefenseRecoveryTests
{
    [Fact]
    public void EarnedStatusCureReachesTheProtectedCasterThroughOrdinaryFieldTransfer()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicStatusDefenseRecoveryTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Null(original.PendingBattleEncounter);
        NativeCharacterVitals source = original.CharacterVitals!;
        Assert.Equal(new byte[] { 1, 0, 2 }, source.CombatParty);
        Assert.Equal(28, source.GetMagicCount(1, 27));
        Assert.Equal(0, source.GetMagicCount(2, 27));
        Assert.Equal(42, source.Records[2].Junction.MagicJunctions[15]);

        string output = TestResources.ArtifactFile("status-defense-recovery");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(TestResources.GameDirectory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        using GameAssets selected = new(TestResources.GameDirectory, resources: resources.Resources);
        Assert.Equal(source.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameSession session = new(original);
        using GameWorld world = new(session, TestResources.GameDirectory, resources: resources.Resources, sharedAssets: selected);
        world.ReadStrategicAutoPlayPartyEnabled = () => true;
        world.EnsureField();
        Assert.True(world.Events.CanOpenFieldMenu);
        Assert.True(world.PrepareStrategicAutoPlayParty(seedScan: false));
        NativeCharacterVitals before = session.State.CharacterVitals!;
        long frame = world.Events.Frame;
        world.ReadStrategicAutoPlayPartyEnabled = () => false;
        Assert.False(world.TryTransferStrategicRecoveryMagic());
        Assert.Equal(0, session.State.CharacterVitals!.GetMagicCount(2, 27));
        world.ReadStrategicAutoPlayPartyEnabled = () => true;

        Assert.True(world.TryTransferStrategicRecoveryMagic(), "The protected native Magic caster must receive an earned accessible status cure through the ordinary transfer action.");

        NativeCharacterVitals after = session.State.CharacterVitals!;
        Assert.Equal(89, source.GetMagicCount(5, 27));
        int donorStock = before.GetMagicCount(5, 27);
        Assert.Equal(source.GetMagicCount(5, 27), donorStock);
        int transferAmount = donorStock / 2;
        Assert.Equal(44, transferAmount);
        Assert.True(before.IsMenuCharacterAvailable(5, session.State.WorldControls));
        Assert.False(NativeCharacterVitals.IsMagicJunctioned(before.Records[5], 27));
        Assert.True(MagicJunctionPolicy.CanAccess(before, 5, 27));
        Assert.Equal(donorStock - transferAmount, after.GetMagicCount(5, 27));
        Assert.Equal(28, after.GetMagicCount(1, 27));
        Assert.Equal(44, after.GetMagicCount(2, 27));
        Assert.True(MagicCastingService.Quote(after, 2, 27, MagicCastContext.Battle).Allowed);
        Assert.Equal(before.GetMagicCount(0, 27), after.GetMagicCount(0, 27));
        Assert.Equal(before.Records.SelectMany(record => record.MagicInventory).Where(stock => stock.SpellId == 27).Sum(stock => stock.Count), after.Records.SelectMany(record => record.MagicInventory).Where(stock => stock.SpellId == 27).Sum(stock => stock.Count));
        Assert.All(Enumerable.Range(0, before.Records.Length), row => Assert.Equal(before.Records[row].Junction, after.Records[row].Junction));
        Assert.All(Enumerable.Range(0, before.Records.Length), row => Assert.Equal(before.Records[row].MagicInventory.Where(stock => stock.SpellId is not 0 and not 27), after.Records[row].MagicInventory.Where(stock => stock.SpellId is not 0 and not 27)));
        Assert.Equal(before.CombatParty, after.CombatParty);
        Assert.Equal(frame, world.Events.Frame);
        Assert.Equal(original.CrtRandom, session.State.CrtRandom);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Assert.Equal(JsonSerializer.Serialize(original.Economy), JsonSerializer.Serialize(session.State.Economy));
        Assert.Contains(world.Events.ActionLog, observation => observation.Action.Kind == PlayerActionKind.TransferMagic && observation.Action.Value == 44 && observation.Action.Text == "5:27:2" && observation.Result.Accepted);
    }
}
