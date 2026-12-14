using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class GuardianBoostRenderingTests(SharedInstalledBattleResourceFixture shared) : IClassFixture<SharedInstalledBattleResourceFixture>
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Installed_summon_renders_boost_for_mapped_hold_and_press_even_with_hidden_hud(bool controller, bool holdBeforeActivation)
    {
        string directory = TestResources.GameDirectory;
        InstalledBattleResourceFixture fixture = shared.Value;
        using GameAssets game = new(directory, resources: fixture.Host.Resources);
        using BattleAssets assets = new(game.GameDirectory, game.Resources, fixture.Host);
        BattleDefinition definition = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, 0, 116, out NativeBattleGraphicsDefinition graphics);
        definition = definition with { ActionDefinitions = [definition.ActionDefinitions[0] with { NativeGuardianBoostAvailable = true }] };
        BattleSession live = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        KeyboardInput keyboard = new();
        keyboard.Profile = keyboard.Profile.WithBinding(ControlAction.Select, ControlDevice.Keyboard, new InputChord([Keys.K], []), replaceConflicts: true).WithBinding(ControlAction.Card, ControlDevice.Keyboard, new InputChord([Keys.T], []));
        keyboard.Read(default, controller ? new GamePadState(default, default, 0, 0, Array.Empty<Buttons>()) : default, true);
        Sample(holdBeforeActivation, false);
        live.PublishNativeGuardianBoostMappedButtons(keyboard.HeldFieldButtons);
        for (int callback = 0; callback < 400 && (!live.NativeEntryReady || !live.Combatants.Single(actor => actor.Id == "party").IsReady); callback++)
        {
            live.Tick();
        }
        live.QueueAction("party", "enemy", BattleAbility.GuardianForce, 0);
        for (int callback = 0; callback < 1200 && live.NativeGuardianBoost is not { Phase: 4, InputGrace: > 1 }; callback++)
        {
            live.Tick();
        }
        Assert.IsType<NativeBattleGuardianBoost>(live.NativeGuardianBoost);
        Sample(true, false);
        live.PublishNativeGuardianBoostMappedButtons(keyboard.HeldFieldButtons);
        live.Tick();
        Assert.True(live.Presentation!.UiState.GuardianBoostOwnsInput);
        Assert.True(live.Presentation.UiState.CommandMenuHidden);
        AssertBoost(live, true);
        Sample(true, true);
        Assert.True(keyboard.GuardianBoostRequested);
        Assert.True(live.PressNativeGuardianBoost());
        BattleSession restored = live.ForkForContinuation();
        live.Tick();
        restored.Tick();
        Assert.Equal((ushort)76, live.NativeGuardianBoost!.DisplayPercent);
        Assert.Equal(live.NativeGuardianBoost, restored.NativeGuardianBoost);
        AssertBoost(restored, true);
        Sample(true, true);
        Assert.False(keyboard.GuardianBoostRequested);
        Sample(false, false);
        live.PublishNativeGuardianBoostMappedButtons(keyboard.HeldFieldButtons);
        live.Tick();
        AssertBoost(live, false);

        void Sample(bool hold, bool press)
        {
            Keys[] keys = hold ? press ? [Keys.K, Keys.T] : [Keys.K] : [];
            Buttons[] buttons = hold ? press ? [Buttons.Back, Buttons.X] : [Buttons.Back] : [];
            keyboard.Read(controller ? default : new KeyboardState(keys), controller ? new GamePadState(default, default, 0, 0, buttons) : default, true);
        }

        void AssertBoost(BattleSession battle, bool visible)
        {
            BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { }, readPresentationUi: () => battle.Presentation!.UiState) { NativeButtonBindingHint = keyboard.NativeButtonBindingPrompt };
            UiView view = hud.BuildView();
            view.Resize(960, 672);
            BattleUiTests.TestCanvas canvas = new();
            view.Draw(canvas, new UiTheme());
            Assert.Equal(visible, canvas.Texts.Contains("GF Boost"));
            if (visible)
            {
                Assert.Contains(canvas.Texts, text => text.Contains("PRESS", StringComparison.Ordinal) && text.Contains(keyboard.NativeButtonBindingPrompt(0x80), StringComparison.Ordinal));
                Assert.Contains(battle.NativeGuardianBoost!.DisplayPercent + "%", canvas.Texts);
                using SKBitmap bitmap = new(960, 672);
                using BattlePreviewCanvas raster = new(bitmap, game.GameDirectory);
                view.Draw(raster, new UiTheme());
                Assert.NotEqual(SKColors.Transparent, bitmap.GetPixel(48, 552));
            }
        }
    }
}
