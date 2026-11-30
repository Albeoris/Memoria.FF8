using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleLaboratoryPanelTests
{
    [Fact]
    public void StartRequiresConfirmationRatherThanAnAdjustmentGesture()
    {
        int starts = 0;
        BattleDebugController editor = new(new BattleDefinition { Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy-0", Name = "Training opponent", ModelId = 1 }] }, new BattleDebugCatalog(), BattleAtbMode.Normal, (_, _) => starts++, () => { });
        editor.Navigate(MenuInput.Right);
        editor.Navigate(MenuInput.Left);
        Assert.Equal(0, starts);
        editor.Navigate(MenuInput.Confirm);
        Assert.Equal(0, starts);
        Adjust(editor, "Start scenario");
        Assert.Equal(1, starts);
    }

    [Fact]
    public void LocalPanelsKeepActorDetailsSeparateAndBackRestoresParticipantFocus()
    {
        BattleDebugController editor = Create();
        Assert.DoesNotContain(editor.Rows, row => row.Label == "Party 1");
        Adjust(editor, "Editor panel");
        Assert.Contains(editor.Rows, row => row.Label == "Party 1");
        Assert.DoesNotContain(editor.Rows, row => row.Label.Contains("Maximum HP", StringComparison.Ordinal));
        Adjust(editor, "Party 1");
        Assert.Contains(editor.Rows, row => row.Label == "Party 1 · Character / model");
        Assert.DoesNotContain(editor.Rows, row => row.Label == "Party 1 · Maximum HP");
        Adjust(editor, "Actor details");
        Assert.Contains(editor.Rows, row => row.Label == "Party 1 · Maximum HP");
        Assert.DoesNotContain(editor.Rows, row => row.Label == "Party 1 · Weapon");
        Adjust(editor, "Actor details");
        Assert.Contains(editor.Rows, row => row.Label == "Party 1 · Weapon");
        Adjust(editor, "Actor details");
        Assert.Equal("Off", Assert.Single(editor.Rows, row => row.Label == "Party 1 · Poison").Value);
        Adjust(editor, "Party 1 · Poison");
        Assert.Equal("On", Assert.Single(editor.Rows, row => row.Label == "Party 1 · Poison").Value);
        Assert.Equal((ushort)2, editor.Definition.Combatants[0].NativeStatus0);
        Assert.DoesNotContain(editor.Rows, row => row.Label is "Party 1 · Poison duration" or "Party 1 · Poison interval");
        editor.Navigate(MenuInput.Cancel);
        Assert.Equal("Party 1", editor.Rows[editor.SelectedIndex].Label);
        Assert.Contains(editor.Rows, row => row.Label == "Start scenario");
    }

    [Fact]
    public void OpeningSnapshotResetRestoresActorsAndStageButKeepsModeAndPresetSlot()
    {
        BattleDebugController editor = Create();
        Adjust(editor, "Scenario ATB mode");
        Adjust(editor, "Battle stage");
        Adjust(editor, "Party members");
        Adjust(editor, "Editor panel");
        Adjust(editor, "Editor panel");
        Adjust(editor, "Preset slot");
        Adjust(editor, "Editor panel");
        Adjust(editor, "Current party + last enemy");
        Assert.Equal(2, editor.Definition.StageId);
        Assert.Single(editor.Definition.Combatants, actor => actor.IsPlayer);
        Assert.Equal(BattleAtbMode.TurnBased, editor.Mode);
        Adjust(editor, "Editor panel");
        Adjust(editor, "Editor panel");
        Assert.StartsWith("2 ·", editor.Rows.Single(row => row.Label == "Preset slot").Value, StringComparison.Ordinal);
    }

    [Fact]
    public void StartingHealthPreviewTracksTheDraftWithoutLaunchingOrMutatingTheOpeningParty()
    {
        BattleDefinition original = new() { Combatants = [new() { Id = "party", Name = "Ally", IsPlayer = true, CurrentHp = 100, MaximumHp = 100 }, new() { Id = "enemy", Name = "Opponent", CurrentHp = 80, MaximumHp = 100 }] };
        int starts = 0;
        BattleDebugController editor = new(original, new(), BattleAtbMode.Normal, (_, _) => starts++, () => { });
        editor.OpenPanel(1);
        Adjust(editor, "Enemy 1");
        editor.OpenGroup(1);
        int hp = editor.Rows.ToList().FindIndex(row => row.Label == "Enemy 1 · HP at battle start");
        Assert.InRange(hp, 0, editor.Rows.Count - 1);
        editor.Select(hp, false);
        editor.Navigate(MenuInput.Left);
        Assert.Equal(70, editor.PreviewActor!.CurrentHp);
        Assert.Equal(100, editor.PreviewActor.MaximumHp);
        Assert.Equal(80, original.Combatants[1].CurrentHp);
        Assert.Equal(0, starts);
    }

    [Theory]
    [InlineData(1280, 720, 1f)]
    [InlineData(1280, 720, 1.5f)]
    [InlineData(3440, 1440, 1f)]
    [InlineData(3440, 1440, 1.5f)]
    public void ParticipantPropertiesAndStartingHealthRemainVisible(int width, int height, float textScale)
    {
        BattleDebugController editor = Create();
        editor.OpenPanel(1);
        Adjust(editor, "Enemy 1");
        editor.OpenGroup(1);
        editor.InterfaceLanguage = () => "ru";
        editor.TextScale = textScale;
        UiView view = editor.BuildView();
        view.Resize(width, height);
        _ = view.FocusedElement;
        UiSettingsWorkspace workspace = Assert.IsType<UiSettingsWorkspace>(Assert.Single(view.Root.Children));
        UiElement progress = Find(workspace.Inspector, "laboratory-starting-hp")!;
        Assert.False(workspace.Content.Bounds.IsEmpty);
        Assert.False(workspace.Inspector.Bounds.IsEmpty);
        Assert.True(workspace.Header.Bounds.Height < workspace.Content.Bounds.Height / 2);
        Assert.NotNull(progress);
        Assert.False(progress.Bounds.IsEmpty);
        Assert.True(progress.Bounds.Y < workspace.Inspector.Bounds.Bottom);
    }

    private static UiElement? Find(UiElement root, string id)
    {
        return root.Id == id ? root : root.Children.Select(child => Find(child, id)).FirstOrDefault(element => element is not null);
    }

    private static BattleDebugController Create()
    {
        BattleDefinition definition = new() { StageId = 2, Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy-0", Name = "Training opponent", ModelId = 1 }] };
        return new BattleDebugController(definition, new BattleDebugCatalog { StageIds = [2, 4] }, BattleAtbMode.Normal, (_, _) => { }, () => { });
    }

    private static void Adjust(BattleDebugController editor, string label)
    {
        int index = editor.Rows.Select((row, index) => (row, index)).Single(pair => pair.row.Label == label).index;
        editor.Select(index, true);
    }
}
