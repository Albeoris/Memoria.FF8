using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleReadyMenuTests
{
    [Fact]
    public void Raw_select_input_hides_the_menu_and_continuation_releases_it_on_the_same_callback()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets);
        battle.Tick();
        BattleHudController hud = Hud(battle);
        string actor = hud.SelectedActor!.Id;
        Assert.False(hud.CommandMenuHidden);
        battle.PublishNativeScanMappedButtons(0x100);
        for (int callback = 0; callback < 16 && !hud.CommandMenuHidden; callback++)
        {
            battle.Tick();
        }
        Assert.True(hud.CommandMenuHidden);
        Assert.Equal((ushort?)0x100, battle.Presentation!.Graphics.UiServices!.HeldButtons16);
        hud.Navigate(MenuInput.Confirm);
        hud.CycleCommandActor();
        Assert.False(hud.SelectingTarget);
        Assert.Equal(actor, hud.SelectedActor!.Id);

        BattleSession restored = battle.ForkForContinuation();
        Assert.True(Hud(restored).CommandMenuHidden);
        battle.PublishNativeScanMappedButtons(0);
        restored.PublishNativeScanMappedButtons(0);
        for (int callback = 0; callback < 16 && hud.CommandMenuHidden; callback++)
        {
            battle.Tick();
            restored.Tick();
            Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        }
        Assert.False(hud.CommandMenuHidden);
        Assert.False(Hud(restored).CommandMenuHidden);
        Assert.Equal(actor, hud.SelectedActor!.Id);
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.SelectingTarget);
    }

    [Fact]
    public void Native_Limit_selection_uses_logical_readiness_and_survives_HUD_recreation()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets, limits: true);
        Assert.True(battle.CanChoosePlayerCommand("party-0"));
        Assert.False(battle.HasNativeLimitSelection("party-0"));
        battle.SelectPlayerCommandActor("party-0");

        Assert.True(battle.HasNativeLimitSelection("party-0"));
        string selected = JsonSerializer.Serialize(battle.Capture());
        Hud(battle).BuildView();
        Assert.Equal(selected, JsonSerializer.Serialize(battle.Capture()));
        BattleSession restored = battle.ForkForContinuation();
        Hud(restored).BuildView();
        Assert.True(restored.HasNativeLimitSelection("party-0"));
        Assert.Equal(selected, JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void Raw_hud_switches_in_logical_party_order_even_when_presentation_order_differs()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        battle = RestoreBattle(WithPresentationReadyActors(snapshot, 1, 2, 0));
        BattleHudController hud = Hud(battle);
        Assert.Equal((sbyte?)1, battle.Presentation!.Graphics.UiServices!.Commands.SelectedActor);
        Assert.Equal(new[] { "party-0", "party-3", "party-4" }, battle.ReadyPlayerCommandOrder.Select(actor => actor.Id));
        Assert.Equal("party-0", hud.SelectedActor!.Id);
        hud.CycleCommandActor();
        Assert.Equal("party-3", hud.SelectedActor!.Id);
        hud.Navigate(MenuInput.PageLeft);
        Assert.Equal("party-0", hud.SelectedActor!.Id);
        string saved = JsonSerializer.Serialize(battle.Capture());
        hud.BuildView();
        Assert.Equal(saved, JsonSerializer.Serialize(battle.Capture()));
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal("party-0", Hud(restored).SelectedActor!.Id);
    }

    [Fact]
    public void A_defeated_actor_is_unavailable_even_while_presentation_marks_it_ready()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets);
        BattleSnapshot saved = battle.CaptureForContinuation();
        BattleCombatantSnapshot[] actors = saved.Combatants.ToArray();
        actors[0] = actors[0] with { CurrentHp = 0, Atb = 0, NativeAtb = actors[0].NativeAtb! with { Current = 0 }, NativeStatus = actors[0].NativeStatus! with { Saved = 1 } };
        battle = RestoreBattle(WithPresentationReadyActors(saved with { Combatants = actors }, 0));
        Assert.Equal(1u, battle.Presentation!.Graphics.UiServices!.ReadyMask);
        Assert.False(battle.CanChoosePlayerCommand("party-0"));
        Assert.Equal("party-3", Hud(battle).SelectedActor!.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_queued_actor_remains_busy_regardless_of_presentation_registration(bool presentationReady)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets);
        battle.Tick();
        battle.QueueAttack("party-0", "enemy");
        Assert.Single(battle.QueuedActions, command => command.ActorId == "party-0");
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        BattleSession restored = RestoreBattle(WithPresentationReadyActors(snapshot, presentationReady ? [0] : []));
        Assert.Equal(presentationReady ? 1u : 0u, restored.Presentation!.Graphics.UiServices!.ReadyMask);
        Assert.Single(restored.QueuedActions, command => command.ActorId == "party-0");
        Assert.False(restored.CanChoosePlayerCommand("party-0"));
        Assert.Equal("party-3", Hud(restored).SelectedActor!.Id);
    }

    private static BattleHudController Hud(BattleSession battle) => new(battle, battle.QueueAttack, () => { }, () => battle.AdvanceTurn());

    private static BattleSnapshot WithPresentationReadyActors(BattleSnapshot snapshot, params byte[] actors)
    {
        NativeBattleGraphicsState graphics = snapshot.ReadFixturePresentation().NativeGraphics!;
        NativeBattleUiServices ui = graphics.UiServices!;
        NativeBattleUiCommands commands = NativeBattleUiCommands.Clear();
        foreach (byte actor in actors)
        {
            commands = commands.Enqueue(actor, 17);
        }
        (commands, uint mask, _) = commands.Dispatch(0);
        return snapshot.WithFixturePresentation(facts => facts with { NativeGraphics = graphics with { UiServices = ui with { Commands = commands, ReadyMask = mask } } });
    }

    private static BattleSession Create(GameAssets game, BattleAssets assets, bool limits = false)
    {
        BattleEncounter encounter = assets.LoadEncounter(94);
        BattleCombatantDefinition[] actors = new[] { 0, 3, 4 }.Select(character => new BattleCombatantDefinition { Id = $"party-{character}", Name = $"Character{character}", IsPlayer = true, ModelId = character, WeaponId = assets.WeaponDefinitions.First(weapon => weapon.CharacterId == character).Id, InitialAtb = BattleSession.AtbMaximum, Speed = 1, NativeDeathCount = 0 }).Append(new() { Id = "enemy", Name = "Ifrit", ModelId = 61, Speed = 1, SceneSlot = encounter.Enemies.Single(enemy => enemy.ModelId == 61).Slot }).ToArray();
        if (limits)
        {
            actors[0] = actors[0] with { NativeLimit = assets.ReadNativeLimitDefinition(0) };
        }
        NativeBattleGraphicsDefinition graphics = assets.ReadNativeGraphicsDefinition(actors, game.ReadNativeBattleGraphicsRules(), encounter);
        NativeBattleGraphicsDefinition graphicsResources = graphics;
        BattleDefinition definition = new() { EncounterId = 94, StageId = encounter.StageId, NativeRetainedMemory = game.ReadColdProcessNativeBattleMemory(), NativeEntryWaveFile = assets.ReadNativeBattleFile(0xA5), NativeGlobalSoundProcess = NativeGlobalSoundProcess.FromBufferlessColdProcess(), NativeFlags = 0x80, NativeEntry = new(0, 0), NativeGlobalRandom = new(0), NativeClockRules = new(10), NativeBattleSpeed = 2, NativeSavedOptions = 1, NativeCommandSequences = game.ReadNativeBattleCommandSequences(), NativeStageSource = assets.LoadStage(encounter.StageId).NativeSource, NativeStageCameraBank = assets.LoadStage(encounter.StageId).NativeCameraBank, NativeStageCameraSelectors = [encounter.PrimaryCamera, encounter.AlternativeCamera], NativeStageCameraControl = assets.LoadStage(encounter.StageId).NativeCameraControl, Combatants = actors };
        definition = definition with { NativeLimitsDisabled = false, NativeCommandNames = assets.ReadNativeCommandNames(), NativeInputButtonMap = game.ReadNewGameInputConfiguration().ButtonMap };
        definition = NativeBattleComponentInputs.PrepareMusic(definition, game.GameDirectory, 0, 5, -1);
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphicsResources);
        for (int callback = 0; callback < 200 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        return battle;
    }
}
