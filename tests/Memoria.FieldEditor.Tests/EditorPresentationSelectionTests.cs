using Avalonia.Controls;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public void PresentationClipsBelongToTheirFieldModelOrEnemy()
    {
        EditorPresentationSelection selection = new(226, 4, null, 5);
        selection.FieldId = 219;
        Assert.Null(selection.ModelId);
        selection.SelectModel(4);
        Assert.Null(selection.ClipId);
        selection.SelectClip(6);
        selection.UseEnemy = true;
        selection.EnemyId = 4;
        Assert.Null(selection.ClipId);
        selection.SelectClip(8);
        selection.EnemyId = 5;
        Assert.Null(selection.ClipId);
        selection.EnemyId = 4;
        Assert.Equal(8, selection.ClipId);
        selection.UseEnemy = false;
        Assert.Equal(6, selection.ClipId);
        selection.FieldId = 226;
        Assert.Equal(4, selection.ModelId);
        Assert.Equal(5, selection.ClipId);
    }

    [Fact]
    public async Task PresentationRequiresReplacementOfMissingClipAndIgnoresLateDonorLoad()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            FieldActorPatch saved = new() { ObjectId = 11, Model = new() { FieldId = 226, ModelId = 10 }, AnimationId = ushort.MaxValue };
            document.SetPresentation(11, saved);
            await Dialog(window, "EditPresentationAsync", [document, 11], async form =>
            {
                ComboBox donor = ControlIn<ComboBox>(form, "PresentationField");
                ComboBox models = ControlIn<ComboBox>(form, "PresentationModel");
                ComboBox clips = ControlIn<ComboBox>(form, "PresentationClip");
                TextBox search = ControlIn<TextBox>(form, "PresentationFieldSearch");
                await Until(() => clips.ItemCount > 0, token, "load saved donor and available clips");
                Assert.Null(clips.SelectedItem);
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                Assert.Equal(saved, document.Presentation.Actor(11));
                clips.SelectedItem = ItemWithId(clips.Items, 0);
                search.Text = "219";
                await Until(() => donor.SelectedItem is null, token, "hide donor in a nonempty result");
                Assert.True(donor.ItemCount > 0);
                Assert.Null(donor.SelectedItem);
                Assert.Null(models.SelectedItem);
                Assert.Null(clips.SelectedItem);
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                search.Text = "";
                await Until(() => clips.ItemCount > 0, token, "clear donor filter");
                Assert.Same(ItemWithId(donor.Items, 226), donor.SelectedItem);
                Assert.Same(ItemWithId(models.Items, 10), models.SelectedItem);
                Assert.Same(ItemWithId(clips.Items, 0), clips.SelectedItem);

                donor.SelectedItem = ItemWithId(donor.Items, 219);
                Assert.Null(models.SelectedItem);
                donor.SelectedItem = ItemWithId(donor.Items, 226);
                await Until(() => clips.ItemCount > 0, token, "restore donor after superseded model read");
                Assert.Same(ItemWithId(models.Items, 10), models.SelectedItem);
                Assert.Same(ItemWithId(clips.Items, 0), clips.SelectedItem);
            }, token);
            FieldActorPatch repaired = saved with { AnimationId = 0 };
            Assert.Equal(repaired, document.Presentation.Actor(11));
            document.Undo();
            Assert.Equal(saved, document.Presentation.Actor(11));
            document.Redo();
            Assert.Equal(repaired, document.Presentation.Actor(11));
            document.Save();
            Assert.Equal(repaired, new EditorDocument(document.Field, document.Mod).Presentation.Actor(11));
        });
    }

    [Fact]
    public async Task PresentationRestoresExplicitEnemyAndClipAfterClearingSearch()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            FieldActorPatch saved = new() { ObjectId = 11, Model = new() { FieldId = 219, ModelId = ushort.MaxValue }, BattleEnemyId = 999, AnimationId = 0 };
            document.SetPresentation(11, saved);
            await Dialog(window, "EditPresentationAsync", [document, 11], async form =>
            {
                ComboBox models = ControlIn<ComboBox>(form, "PresentationModel");
                ComboBox enemy = ControlIn<ComboBox>(form, "PresentationEnemy");
                ComboBox clips = ControlIn<ComboBox>(form, "PresentationClip");
                TextBox search = ControlIn<TextBox>(form, "PresentationEnemySearch");
                await Until(() => enemy.ItemCount > 0, token, "load enemy catalog");
                Assert.Null(models.SelectedItem);
                Assert.Null(enemy.SelectedItem);
                models.SelectedItem = ItemWithId(models.Items, 4);
                Assert.Null(enemy.SelectedItem);
                enemy.SelectedItem = ItemWithId(enemy.Items, 51);
                await Until(() => clips.ItemCount > 0, token, "load chosen enemy clips");
                Assert.Null(clips.SelectedItem);
                clips.SelectedItem = ItemWithId(clips.Items, 0);
                search.Text = "no such enemy";
                await Until(() => enemy.ItemCount == 0, token, "hide selected enemy");
                Assert.Null(enemy.SelectedItem);
                Assert.Null(clips.SelectedItem);
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                Assert.Equal(saved, document.Presentation.Actor(11));
                search.Text = "";
                await Until(() => clips.ItemCount > 0, token, "clear enemy filter");
                Assert.Same(ItemWithId(enemy.Items, 51), enemy.SelectedItem);
                Assert.Same(ItemWithId(clips.Items, 0), clips.SelectedItem);
            }, token);
            Assert.Equal(saved with { Model = saved.Model with { ModelId = 4 }, BattleEnemyId = 51 }, document.Presentation.Actor(11));
        });
    }
}
