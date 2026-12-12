using System.Collections.Immutable;
using Memoria.FF8.GameUi;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class BattlePresentationRegressionTests
{
    [Theory]
    [InlineData(94, (ushort)132, 560, (byte)250, (byte)10)]
    [InlineData(27, (ushort)22, 1085, (byte)20, (byte)20)]
    public void Timer_display_survives_original_opening_and_its_first_consumer(int formationId, ushort flags, int remaining, byte x, byte y)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory, game.Resources);
        BattleDefinition definition = NativeBattleMusicSessionPresentationTests.CreateDefinition(game, assets, out NativeBattleGraphicsDefinition graphics);
        BattleEncounter formation = assets.LoadEncounter(formationId);
        BattleStage stage = assets.LoadStage(formation.StageId);
        var enemy = formation.Enemies.First();
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        BattleNativePlayerStatRules rules = assets.ReadPlayerNativeStatRules(vitals, 0);
        BattleNativeCharacterGrowth growth = new(vitals.Records[0].HitPointBonus, vitals.Records[0].StatBonuses.ToImmutableArray());
        BattleNativePlayerStatistics stats = rules.Project(vitals.Records[0].MagicInventory, growth);
        NativeBattleStatusAllocation status = assets.ReadPlayerNativeStatusData(vitals, 0);
        BattleCombatantDefinition party = definition.Combatants[0] with { NativePlayerStatRules = rules, NativeGrowth = growth, NativeMagicInventory = vitals.Records[0].MagicInventory.ToArray(), Level = rules.Level, CurrentHp = stats.MaximumHp, MaximumHp = stats.MaximumHp, Attack = stats.Strength, Defense = stats.Vitality, Magic = stats.Magic, Spirit = stats.Spirit, Speed = stats.Speed, Luck = stats.Luck, Hit = stats.Hit, Evasion = stats.Evasion, ElementDefenses = stats.ElementDefenses.ToArray(), ElementAttack = stats.ElementAttack, ElementAttackPercent = stats.ElementAttackPercent, NativeStatus0 = status.Saved, NativeStatus1 = status.Battle, NativeStatusResistances = status.Resistances.ToArray() };
        BattleCombatantDefinition[] actors = [party, new() { Id = "enemy", Name = "Target", ModelId = enemy.ModelId, SceneSlot = enemy.Slot, Information246 = assets.ReadEnemyNativeInformation246(enemy.ModelId), Information254 = assets.ReadEnemyNativeEntryFlags(enemy.ModelId), NativeStatusResistances = assets.ReadEnemyNativeStatusData(enemy.ModelId).Resistances.ToArray(), Speed = 1 }];
        graphics = assets.ReadNativeGraphicsDefinition(actors, game.ReadNativeBattleGraphicsRules(), formation);
        definition = definition with { Combatants = actors, EncounterId = formationId, StageId = formation.StageId, NativeGlobalMessages = assets.ReadNativeGlobalBattleMessages(), NativeMessageSpeed = game.ReadNewGameInputConfiguration().BattleMessageSpeed, NativeStageSource = stage.NativeSource, NativeStageCameraBank = stage.NativeCameraBank, NativeStageCameraSelectors = [formation.PrimaryCamera, formation.AlternativeCamera], NativeStageCameraControl = stage.NativeCameraControl, NativeFlags = flags, NativeExamTimerAtEntry = NativeExamTimerState.FromColdProcess().SetRemaining(remaining).Display(x, y) };
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        for (int callback = 0; callback < 200 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        for (int callback = 0; callback < 10; callback++)
        {
            battle.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
        }
        Assert.True(battle.NativeExamTimer!.DisplayEnabled);
        Assert.Equal((byte)128, battle.NativeExamTimer.ReadDisplayColor4A6EB0());
        Assert.Equal((x, y), (battle.NativeExamTimer.DisplayX, battle.NativeExamTimer.DisplayY));
        BattleSession restored = NativeBattleTypedFixture.RestoreBattle(battle.CaptureForContinuation());
        battle.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
        restored.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
        Assert.True(battle.NativeExamTimer.DisplayEnabled);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(battle.NativeExamTimer), System.Text.Json.JsonSerializer.Serialize(restored.NativeExamTimer));
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(960, 672)]
    [InlineData(2560, 1440)]
    public void Scaled_notice_preserves_controller_prompts_and_complete_escape_instruction(int width, int height)
    {
        string left = ButtonPromptText.MarkController(Buttons.LeftTrigger, "LT", ControllerPresentation.Xbox);
        string right = ButtonPromptText.MarkController(Buttons.RightTrigger, "RT", ControllerPresentation.Xbox);
        DialogueDocument document = DialogueTextFormatter.Parse($"Press {left}, {right} buttons to escape.");
        CaptureCanvas canvas = new();
        IUiCanvas scaled = UiView.TransformCanvas(canvas, 2, 0, 0);

        UiRect panel = TopMessagePopup.Draw(scaled, new UiTheme(), document, new(0, 0, width, height), 10);

        string[] prompts = canvas.Texts.Where(row => ButtonPromptText.Contains(row.Text)).Select(row => ButtonPromptText.PlainText(row.Text)).ToArray();
        Assert.Equal(["LT", "RT"], prompts);
        Assert.Equal("Press LT, RT buttons to escape.", string.Concat(canvas.Texts.Select(row => ButtonPromptText.PlainText(row.Text))));
        Assert.All(canvas.Texts, row => Assert.True(row.Bounds.Right <= panel.Right * 2 + 0.01f));

    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Information_selection_surface_is_painted_before_its_text()
    {
        NativeTutorialDocumentElement document = new("Basic Terms{Line}Elemental{Line}Status{Line}Menu", 24, SystemFontCatalog.DefaultFamily);
        UiButton link = new() { DrawBackground = false, HighlightSelection = false };
        document.AddLink(2, link);
        UiView view = new(document) { DesignWidth = 960, DesignHeight = 672 };
        view.Resize(960, 672);
        Assert.True(view.Focus(link));
        CaptureCanvas canvas = new();

        view.Draw(canvas, new UiTheme());

        Assert.Contains("fill", canvas.Operations);
        Assert.True(canvas.Operations.LastIndexOf("fill") < canvas.Operations.IndexOf("Status"));
        Assert.Equal((byte)255, Assert.Single(canvas.Texts, row => row.Text == "Status").Color.A);

    }

    private sealed class CaptureCanvas : IUiCanvas
    {
        public List<(string Text, UiRect Bounds, UiColor Color)> Texts { get; } = [];
        public List<string> Operations { get; } = [];
        public UiSize MeasureText(string text, float size, float maximumWidth)
        {
            return MonoGameUiCanvas.MeasurePlainText(text, size, maximumWidth, SystemFontCatalog.DefaultFamily);
        }
        public void Fill(UiRect bounds, UiColor color)
        {
            Operations.Add("fill");
        }
        public void Text(string text, float size, UiRect bounds, UiColor color)
        {
            Texts.Add((text, bounds, color));
            Operations.Add(text);
        }
        public void Text(string text, float size, UiRect bounds, UiColor color, UiAlignment alignment)
        {
            Text(text, size, bounds, color);
        }
        public void Image(UiImageSource source, UiRect bounds)
        {
        }
        public void MenuPointer(UiRect bounds)
        {
        }
        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
        {
        }
        public void PushClip(UiRect bounds)
        {
        }
        public void PopClip()
        {
        }
    }
}
