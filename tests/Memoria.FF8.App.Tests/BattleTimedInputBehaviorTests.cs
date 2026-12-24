using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleTimedInputBehaviorTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void DuelHudStacksLinkedButtonsInOneColumnAndListsTheCombinedPrompt()
    {
        BattleNativeLimitDefinition limit = new(1, 11, 0, 0, [.. new byte[32]])
        {
            DuelMoveSets = [0, 1, 255, 255, 1, 255, 255, 255],
            DuelTimersAndStarts = [100, 0, 100, 0, 100, 0, 100, 0]
        };
        byte[] record = new byte[32];
        record[16] = 0xC0;
        record.AsSpan(18, 8).Fill(255);
        BattleNativeAction move = new(241, 1, 22, 1)
        {
            Name = "Pair", RawRecord = [.. record], SupplementalRecord = [],
            MagicId = 0, AttackType = 0, Power = 0, HitCount = 1, TargetFlags = null, AttackFlags = 0,
            DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0,
            Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null
        };
        BattleSession session = new(new BattleDefinition
        {
            LimitProgress = new(new string('A', 64), 0, 2, 0, 0, [.. new byte[8]]) { Options978 = 0 },
            NativeActions = [move],
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, ModelId = 1, NativeLimit = limit }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.TurnBased);
        var states = (Dictionary<string, BattleNativeDuelState>)typeof(BattleSession).GetField("nativeDuelProcesses", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session)!;
        BattleTargetRequest target = new(new BattleTargetSelection.Explicit([new BattleEnemyActorReference("enemy")]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None);
        states["party"] = new(0, target, 400, 400, BattleNativeDuelPhase.Ready) { WidgetPhase = 4, Selection1D28DEF = 254, WidgetRevealQ12 = 4096 };
        KeyboardInput input = new() { Profile = ControlsProfile.CreateDefault().SwapDuelButtons(ControlDevice.Keyboard, ControlAction.Confirm, ControlAction.Menu) };
        BattleHudController hud = new(session, session.QueueAttack, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible)
        {
            NativeButtonBindingHint = input.NativeButtonBindingPrompt,
            DuelButtonBindingHint = input.DuelButtonBindingPrompt
        };
        BattleUiTests.TestCanvas canvas = new();
        hud.BuildView().Draw(canvas, new UiTheme());
        UiRect top = Assert.Single(canvas.TextDraws, draw => draw.Text == ButtonPromptText.Mark(input.NativeButtonBindingPrompt(0x20))).Bounds;
        UiRect bottom = Assert.Single(canvas.TextDraws, draw => draw.Text == ButtonPromptText.Mark(input.NativeButtonBindingPrompt(0x80))).Bounds;
        Assert.Equal(top.X, bottom.X);
        Assert.True(top.Bottom <= bottom.Y);
        Assert.Contains("Pair  " + ButtonPromptText.Mark(input.DuelButtonBindingPrompt(0xC0)), hud.ChoiceLabels);
        Assert.Equal(0, session.Frame);
    }

    [Fact]
    public void Closed_Duel_widget_releases_HUD_input_while_finisher_state_remains()
    {
        BattleSession battle = new(new BattleDefinition { Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "other", Name = "Other", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum }, new() { Id = "enemy", Name = "Enemy" }] }, BattleAtbMode.TurnBased);
        typeof(BattleCombatant).GetProperty(nameof(BattleCombatant.IsBusy))!.SetValue(battle.Combatants[0], true);
        var duels = (Dictionary<string, BattleNativeDuelState>)typeof(BattleSession).GetField("nativeDuelProcesses", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(battle)!;
        duels.Add("party", new(0, new BattleTargetRequest(new BattleTargetSelection.Explicit([new BattleEnemyActorReference("enemy")]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None), 400, 100, BattleNativeDuelPhase.Finisher) { WidgetPhase = 11, Selection1D28DEF = 255, Ui = new(BattleTimedInputUiPhase.Closing) });
        BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        Assert.Empty(hud.Commands);
        Assert.True(battle.GetDuelUi("party")!.OwnsInput);
        for (int poll = 0; poll < 40 && !duels["party"].WidgetClosed; poll++)
        {
            duels["party"] = NativeBattleDuelRules.AdvanceWidget(duels["party"], poll % BattlePresentationTiming.NativeUiServicePollsPerCallback == 0, 0, false, [], static () => throw new InvalidOperationException());
        }
        Assert.NotNull(battle.GetNativeDuel("party"));
        Assert.False(battle.GetDuelUi("party")!.OwnsInput);
        Assert.Null(hud.NativeDuelState);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(0, battle.Frame);
    }

    [Fact]
    public void Closed_native_UI_projection_round_trips_without_any_model_resources()
    {
        BattleTimedInputUi original = new(BattleTimedInputUiPhase.Closed);
        string json = JsonSerializer.Serialize(original);
        BattleTimedInputUi restored = JsonSerializer.Deserialize<BattleTimedInputUi>(json)!;
        Assert.Equal(original, restored);
        Assert.False(restored.OwnsInput);
        Assert.DoesNotContain("Native", json);
        Assert.DoesNotContain("Resource", json);
        Assert.DoesNotContain("OwnsInput", json);
    }

}
