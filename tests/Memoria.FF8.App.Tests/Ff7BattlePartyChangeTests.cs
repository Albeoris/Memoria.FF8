using System.Reflection;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattlePartyChangeTests
{
    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void LastPartyAcceptsTwoIncludingAVisitor(MenuPresentation layout)
    {
        (Ff7Installation installation, string ff8) = Resources();
        using GameAssets game = new(ff8);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = initial with { Progress = initial.Progress with { Party = [255, 255, 255], AvailableCharacters = 3, LockedCharacters = 0 } },
            Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)],
            MixedCombat = new(0)
        }, GameplaySaveSessionLoaderTests.Document(game, false));
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8);
        scene.ConfigureCharacterIdentity(ff8);
        scene.ConfigureSharedDialogueDefaults(batch, ff8, Path.Combine(TestResources.ArtifactDirectory, Guid.NewGuid().ToString("N")));
        Set(scene, "dialoguePreferences", new Func<UiPreferences>(() => new() { MenuPresentation = layout }));
        scene.Continue(source);
        Ff7Session host = scene.Session!;
        FieldHostRequest request = new(1L << 40, host.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(7, 8));
        Assert.False(host.Host.Execute(request).Completed);
        scene.Update(new GameTime(), default);
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Assert.Equal("ff7-story-party", menu.ScreenId);
        menu.BuildView().Resize(960, 720);
        Assert.False(menu.Entries.Single(entry => entry.Id == "confirm").Enabled);
        Choose(0, "ff7-character/0");
        Assert.NotEqual("Cloud", menu.Entries.Single(entry => entry.Id == "slot-0").Label);
        Choose(1, "ff7-character/1");
        Assert.True(menu.Entries.Single(entry => entry.Id == "confirm").Enabled);
        Choose(1, "remove");
        Assert.False(menu.Entries.Single(entry => entry.Id == "confirm").Enabled);
        Choose(1, "ff7-character/1");
        menu.SelectEntry("ff7-story-party", "confirm");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal([0, 1, 255], host.Progress.Party);
        Assert.True(host.Host.Execute(request).Completed);

        void Choose(int slot, string entry)
        {
            menu.SelectEntry("ff7-story-party", "slot-" + slot);
            menu.Navigate(MenuInput.Confirm);
            Assert.Equal("ff7-story-party-reserve", menu.ScreenId);
            menu.SelectEntry("ff7-story-party-reserve", entry);
            menu.Navigate(MenuInput.Confirm);
        }
    }

    [Fact]
    public void PartySwitchKeepsGuestCostsAndVitalsWithoutVictoryRewards()
    {
        (Ff7Installation installation, string ff8) = Resources();
        using GameAssets game = new(ff8);
        using Ff7Session original = Ff7Session.NewGame(installation);
        original.SetFullCombatEnabled(true);
        original.Host.StartEncounter(new(original.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(928)), 0);
        Ff7BattleSession host = original.Battle!;
        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        NativeCharacterVitals origin = installed.DeepCopy().AcquireGuardianForce(0);
        int row = origin.FindPhysicalRow(0);
        origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { GuardianForces = 1 } };
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, false) with { Characters = GameplaySaveCharacters.Capture(origin) };
        document.Economy.Items[0] = new(1, 3);
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff7, Ff7 = original.Capture(), MixedCombat = new(0) }, document);
        using CrossoverMixedBattle mixed = new(ff8, source, host);
        Ff7BattleSnapshot pending = host.Capture();
        pending = pending with { PartyChange = pending.PartyChange! with { Pending = true } };
        Ff7BattleActorState guest = pending.Actors[0];
        pending.Actors[0] = guest with { Actor = guest.Actor with { HitPoints = guest.Actor.HitPoints - 11 } };
        CombinedSessionSave checkpoint = source with { Ff7 = original.Capture() with { Battle = pending }, MixedBattlePayload = mixed.Capture() };
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        using Ff7Session copied = Ff7Session.Restore(installation, checkpoint.Ff7!);
        Ff7BattleSession battle = copied.Battle!;
        using CrossoverMixedBattle resumed = new(ff8, checkpoint, battle);
        resumed.Actions.ReserveItem(new(battle.RequestId, battle.Tick, 0, 0, 1) { AutoPotion = true });
        resumed.Actions.CompleteCancelledAutoPotion(1);
        int? track = battle.MusicTrack;
        Answer(scene, battle, new(0, 0, false, false, false, false, MenuVertical: 1));
        Answer(scene, battle, new(0, 0, true, false, false, false));
        Assert.True(battle.PartyChangeAccepted);
        Assert.True(battle.RewardsSuppressed);
        Assert.Equal(track, battle.MusicTrack);
        for (int tick = 0; tick < 200 && !battle.ResultReady; tick++)
        {
            copied.AdvanceTick(advanceClock: false);
        }
        Assert.True(battle.ResultReady);
        Assert.NotEqual(Ff7BattleOutcome.Victory, battle.Capture().Camera?.TerminalOutcome);
        CrossoverBattleVitalsSettlementResult settled = resumed.Settle(checkpoint with { Ff7 = copied.Capture() }, installation);
        GameplaySaveComponentDocument resulting = CrossoverSaveAdapter.ReadFf8(settled.Save);
        NativeCharacterVitals final = resulting.RestoreCharacterVitals(installed);
        Assert.Equal((int)guest.Actor.HitPoints - 11, settled.Receipt.SettledHp);
        Assert.Equal(origin.Records[row].Experience, final.Records[row].Experience);
        NativeGuardianForceVital initialGf = origin.GuardianForces[0];
        NativeGuardianForceVital finalGf = final.GuardianForces[0];
        Assert.Equal(initialGf.Experience, finalGf.Experience);
        Assert.Equal(initialGf.HitPoints, finalGf.HitPoints);
        Assert.Equal(initialGf.LearnedBank, finalGf.LearnedBank);
        Assert.Equal(initialGf.AbilityProgress.ToArray(), finalGf.AbilityProgress.ToArray());
        Assert.Equal(new NativeItemStock(1, 2), resulting.Economy.Items[0]);
        Assert.Equal(original.Progress.Inventory, settled.Save.Ff7!.Progress.Inventory);
        Assert.Equal(0U, Assert.Single(settled.Save.Ff7.Progress.CompletedBattles).Reward.Experience);
        Assert.Equal(0, Assert.Single(settled.Save.Ff7.Progress.EnemyGroups!).Group);
        Assert.Same(settled.Save, CrossoverBattleVitalsSettlement.PrepareResult(settled.Save, installation, game).Save);

        using Ff7Session pointer = Ff7Session.Restore(installation, checkpoint.Ff7!);
        scene.DrawPartyChange(new BattleUiTests.TestCanvas(), new UiTheme(), new(new(0, 0, 960, 672)), 1f);
        UiRect target = Assert.Single(scene.BattlePointerRows, option => option.Argument == 1).Bounds;
        Set(scene, "pointerState", new MouseState((int)target.X + 3, (int)target.Y + 3, 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
        Answer(scene, pointer.Battle!, default, click: true);
        Assert.True(pointer.Battle!.PartyChangeAccepted);

        using Ff7Session automatic = Ff7Session.Restore(installation, checkpoint.Ff7!);
        Ff7AutoPlayController controller = new(automatic, _ => default);
        controller.Start();
        Set(scene, "autoPlay", controller);
        Answer(scene, automatic.Battle!, default);
        Assert.True(automatic.Battle!.PartyChangeAccepted);
    }

    private static void Answer(Ff7Scene scene, Ff7BattleSession battle, InputFrame input, bool click = false)
    {
        Set(scene, "semanticInput", input);
        typeof(Ff7Scene).GetMethod("ReadPartyChange", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(scene, [battle, click]);
    }

    private static void Set(Ff7Scene scene, string name, object value)
    {
        typeof(Ff7Scene).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, value);
    }

    private static (Ff7Installation, string) Resources()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7) && Directory.Exists(ff8), "Select both original game installations.");
        return (Ff7Installation.Discover(ff7!), ff8!);
    }
}
