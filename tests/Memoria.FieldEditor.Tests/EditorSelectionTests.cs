using Avalonia.Controls;
using Avalonia.Headless;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task FilteredCatalogSelectsOnlyTheRequestedIdAcrossListReplacements()
    {
        using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
        await session.Dispatch(() =>
        {
            ListBox picker = new();
            EditorSelection.ShowMatches(picker, ["61"], 61, int.Parse);
            Assert.Equal("61", picker.SelectedItem);
            EditorSelection.ShowMatches(picker, ["0", "061"], 61, int.Parse);
            Assert.Equal("061", picker.SelectedItem);
            EditorSelection.ShowMatches(picker, ["0"], 61, int.Parse);
            Assert.Null(picker.SelectedItem);
            EditorSelection.ShowMatches(picker, ["0", "61"], null, int.Parse);
            Assert.Null(picker.SelectedItem);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task BattleSearchKeepsVisibleFormationAndRequiresReselectionWhenHidden()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            TextBox body = new();
            await Dialog(window, "ComposeBattleAsync", [document, body], async form =>
            {
                TextBox search = ControlIn<TextBox>(form, "FormationSearch");
                ListBox formations = ControlIn<ListBox>(form, "Formation");
                int total = formations.ItemCount;
                search.Text = "T-Rexaur";
                await Until(() => formations.ItemCount > 0 && formations.ItemCount < total, token, "filter formations");
                formations.SelectedItem = ItemWithId(formations.Items, 61);
                ControlIn<TextBox>(form, "BattleVictory").Text = "wait 15";
                search.Text = "";
                await Until(() => formations.ItemCount == total, token, "clear formation search");
                Assert.Same(ItemWithId(formations.Items, 61), formations.SelectedItem);

                search.Text = "0";
                await Until(() => formations.ItemCount == 1, token, "hide the selected formation");
                Assert.Null(formations.SelectedItem);
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                Assert.True(string.IsNullOrEmpty(body.Text));
                search.Text = "no such encounter";
                await Until(() => formations.ItemCount == 0, token, "empty formation list");
                search.Text = "";
                await Until(() => formations.ItemCount == total, token, "restore formation list");
                Assert.Null(formations.SelectedItem);
                formations.SelectedItem = ItemWithId(formations.Items, 61);
            }, token);
            Assert.Contains("battle 61 0", body.Text!, StringComparison.Ordinal);
            Assert.Contains("wait 15", body.Text!, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task NpcFiltersRestoreDonorModelAndAllThreeEditedClips()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            FieldEditorPick location = new(null, 186, new(1234, 76, -242));
            FieldScriptActorModel? expected = null;
            await Dialog(window, "CreateNpcAsync", [location], async form =>
            {
                TextBox fieldSearch = ControlIn<TextBox>(form, "NpcFieldSearch");
                ComboBox donor = ControlIn<ComboBox>(form, "NpcField");
                TextBox modelSearch = ControlIn<TextBox>(form, "NpcModelSearch");
                ListBox models = ControlIn<ListBox>(form, "NpcModel");
                fieldSearch.Text = "219";
                await Until(() => donor.SelectedItem?.ToString()?.StartsWith("219 ·", StringComparison.Ordinal) == true && models.SelectedItem is not null, token, "select exact donor ID");
                models.SelectedIndex = models.ItemCount - 1;
                ComboBox idle = ControlIn<ComboBox>(form, "NpcIdle");
                ComboBox walk = ControlIn<ComboBox>(form, "NpcWalk");
                ComboBox run = ControlIn<ComboBox>(form, "NpcRun");
                idle.SelectedIndex = idle.ItemCount - 1;
                walk.SelectedIndex = 0;
                run.SelectedIndex = 0;
                expected = new() { FieldId = 219, ModelId = Id(models.SelectedItem!), IdleAnimation = Id(idle.SelectedItem!), WalkAnimation = Id(walk.SelectedItem!), RunAnimation = Id(run.SelectedItem!) };

                fieldSearch.Text = "no such field";
                await Until(() => donor.ItemCount == 0, token, "empty donor list");
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                fieldSearch.Text = "";
                await Until(() => donor.ItemCount > 1, token, "clear donor filter");
                Assert.Same(ItemWithId(donor.Items, 219), donor.SelectedItem);
                modelSearch.Text = "no such model";
                await Until(() => models.ItemCount == 0, token, "empty model list");
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                modelSearch.Text = "";
                await Until(() => models.ItemCount > 0, token, "clear model filter");
                Assert.Same(ItemWithId(models.Items, expected.ModelId), models.SelectedItem);
                Assert.NotNull(ControlIn<Image>(form, "NpcPreview").Source);
            }, token);
            Assert.Equal(expected, Assert.Single(document.Npcs).Model);
            document.Undo();
        });

        static int Id(object item) => Assert.IsType<int>(item.GetType().GetProperty("Id")!.GetValue(item));
    }

    [Fact]
    public async Task CardSelectionUpdatesSuggestionsButKeepsManualFlagAndRenewsConsent()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            document.Declare(new("myReward", FieldScriptVariableScope.Global));
            TextBox body = new();
            await Dialog(window, "ComposeCardAsync", [document, body], async form =>
            {
                ComboBox card = ControlIn<ComboBox>(form, "RewardCard");
                TextBox flag = ControlIn<TextBox>(form, "RewardFlag");
                CheckBox consent = ControlIn<CheckBox>(form, "ConfirmRewardFlag");
                ControlIn<CheckBox>(form, "RewardOnce").IsChecked = true;
                card.SelectedIndex = 4;
                Assert.Equal("card4Received", flag.Text);
                flag.Text = "myReward";
                await Until(() => consent.IsVisible, token, "review existing flag");
                consent.IsChecked = true;
                card.SelectedIndex = 35;
                Assert.Equal("myReward", flag.Text);
                Assert.False(consent.IsChecked);
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                consent.IsChecked = true;
            }, token);
            Assert.Contains("give-card 35", body.Text!, StringComparison.Ordinal);
            Assert.Contains("set global myReward 1", body.Text!, StringComparison.Ordinal);
            Assert.Single(document.Patch.Variables);
            document.Undo();
        });
    }
}
