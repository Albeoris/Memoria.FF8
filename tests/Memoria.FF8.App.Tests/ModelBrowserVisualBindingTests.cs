using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class ModelBrowserVisualBindingTests
{
    [Fact]
    public void ActionControlsChooseAuthoredRestOrNativeIndependentlyForEachBank()
    {
        EditableModel native = Model("battle", new EditableAnimation("Idle", []));
        EditableModel victory = Model("battle", new EditableAnimation("Celebrate", []));
        EditableModel visual = Model("battle", new EditableAnimation("Bow", []) { StableId = "bow" });
        ModelVisualEditor editor = new("battle/example", native, visual, new([new(0, "id:root")], []))
        {
            DiscoverBanks = () => ["embedded", "victory-0"],
            ReadBank = bank => bank == "victory-0" ? victory : throw new InvalidDataException(bank)
        };
        ModelBrowserController browser = Browser(editor);
        Confirm(browser, "model-visual-edit");
        Confirm(browser, "model-visual-slot-0");
        Confirm(browser, "model-visual-choice-id:bow");
        Confirm(browser, "model-visual-banks");
        Confirm(browser, "model-visual-bank-victory-0");
        Assert.Same(victory, editor.ActionSource);
        Assert.Equal("Celebrate", editor.ActionLabel(0));
        Confirm(browser, "model-visual-slot-0");
        Confirm(browser, "model-visual-still");
        Assert.Null(Assert.Single(editor.Mapping.Resolve(visual, 1, 1, "victory-0").Slots).VisualClip);
        Confirm(browser, "model-visual-slot-0");
        Confirm(browser, "model-visual-native");
        FieldVisualBinding external = editor.Mapping.Resolve(visual, 1, 1, "victory-0");
        Assert.Empty(external.Slots);
        Assert.Equal(new FieldVisualJointBinding(0, 0), Assert.Single(external.Joints));
        Assert.Equal(0, Assert.Single(editor.Mapping.Resolve(visual, 1, 1).Slots).VisualClip);
        Assert.Null(editor.Error);
    }

    [Fact]
    public void ReimportReportsTheMissingSavedClipUntilItsReplacementIsChosen()
    {
        const string target = "field/example/1";
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            GlobalSettingsPaths settings = new(isolatedDirectory: directory);
            string source = Path.Combine(directory, "actor.vrm");
            string otherSource = Path.Combine(directory, "stand-in.glb");
            EditableModel native = Model("field", new EditableAnimation("Idle", []));
            EditableModel original = Model("field", new EditableAnimation("Greeting", []) { StableId = "wave" });
            ModelVisualEditor editor = new(target, native, original, new([], [new(0, "id:wave")]));
            ModelBrowserController browser = Browser(editor);
            Assert.Null(editor.Error);
            Confirm(browser, "model-visual-package-asset");
            ModelVisualSource.Save(settings, target, source, editor.Mapping, editor.PackageAsset);
            ModelVisualSource.Save(settings, target, otherSource, new([], [], true));
            Assert.Equal(otherSource, ModelVisualSource.Read(settings, target)?.Source);
            Assert.Null(ModelVisualSource.Read(settings, "field/example/2", source));
            browser.CloseAssetPanel();
            browser.HasVisualSource = id => ModelVisualSource.Read(settings, id, source) is not null;
            browser.ReimportVisual = (entry, variant) =>
            {
                Assert.Equal("original", variant.Id);
                ModelVisualSource saved = Assert.IsType<ModelVisualSource>(ModelVisualSource.Read(settings, entry.Id, source));
                Assert.True(saved.PackageAsset);
                EditableModel revised = Model("field", new EditableAnimation("Greeting", []) { StableId = "salute" });
                browser.VisualEditor = new(entry.Id, native, revised, saved.Mapping);
                browser.OpenAssetPanel(importing: true);
            };
            Confirm(browser, "model-visual-reimport");
            ModelVisualEditor reopened = Assert.IsType<ModelVisualEditor>(browser.VisualEditor);
            Assert.Contains("id:wave", reopened.Error);
            Assert.True(reopened.Expanded);
            Confirm(browser, "model-visual-slot-0");
            Confirm(browser, "model-visual-choice-id:salute");
            Assert.Null(reopened.Error);
            Assert.Equal("id:salute", Assert.Single(reopened.Mapping.Slots).ClipKey);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ComparingTheOriginalPreservesTheCurrentActionClockUntilAnotherActionIsSelected()
    {
        EditableModel native = Model("field", new("Idle", []), new("Walk", []));
        ModelVisualEditor editor = new("field/example/1", native, native, new([], [], true));
        ModelBrowserController browser = Browser(editor);
        browser.SetFieldPreview(2, false, slot: 1);
        browser.SetClipTiming(2, 1f / 30);
        browser.AdvancePlayback(0.375f);
        int revision = browser.PlaybackRevision;
        Confirm(browser, "model-visual-compare");
        Assert.True(editor.CompareOriginal);
        Assert.Equal(1, editor.PreviewRevision);
        browser.SetFieldPreview(2, true, slot: browser.FieldActionSlot, preservePhase: true);
        Assert.Equal(1, browser.FieldActionSlot);
        Assert.Equal(0.375f, browser.PlaybackSeconds);
        Assert.Equal(0.375f, browser.PlaybackElapsed);
        Assert.Equal(revision, browser.PlaybackRevision);
        Confirm(browser, "model-visual-compare");
        Assert.False(editor.CompareOriginal);
        Confirm(browser, "model-visual-edit");
        Confirm(browser, "model-visual-slot-0");
        Assert.Equal(0, browser.FieldActionSlot);
        Assert.Equal(0f, browser.PlaybackSeconds);
        Assert.Equal(0f, browser.PlaybackElapsed);
    }

    [Fact]
    public void ActorAssetInstallUsesSiblingPathsAndRejectsOtherGlobalReplacements()
    {
        const string target = "field/example/1";
        byte[] geometry = [1, 2];
        byte[] springs = [3];
        ModelModInstallPlan plan = new([new($"models/{target}.geometry.glb", geometry), new($"models/{target}.springs.glb", springs)]);
        ModelModInstallPlan local = RecreateGame.PackageVisualPlan(plan, target, "actors/visitor.vrm");
        Assert.Collection(local.Files,
            file =>
            {
                Assert.Equal("visuals/visitor.glb", file.RelativePath);
                Assert.Same(geometry, file.Content);
            },
            file =>
            {
                Assert.Equal("visuals/visitor.springs.glb", file.RelativePath);
                Assert.Same(springs, file.Content);
            });
        Assert.Throws<InvalidDataException>(() => RecreateGame.PackageVisualPlan(plan, "field/example/2", "visitor.vrm"));
    }

    private static EditableModel Model(string kind, params EditableAnimation[] clips)
    {
        EditableBone root = new("Root", -1, Vector3.Zero, Quaternion.Identity, Vector3.One) { NativeIndex = 0, StableId = "root" };
        return new("Actor", kind, [root], [], [], clips, default);
    }

    private static ModelBrowserController Browser(ModelVisualEditor editor)
    {
        ModelBrowserEntry entry = new(editor.Target, "Actor", editor.Native.Kind, "", [new("original", "Original")]);
        ModelBrowserController browser = new([entry], () => { }, (_, _) => { }, (_, _) => { }) { VisualEditor = editor };
        browser.OpenAssetPanel(importing: true);
        return browser;
    }

    private static void Confirm(ModelBrowserController browser, string id)
    {
        UiView view = browser.BuildView();
        UiElement? Find(UiElement element) => element.Id == id ? element : element.Children.Select(Find).FirstOrDefault(child => child is not null);
        UiElement control = Assert.IsAssignableFrom<UiElement>(Find(view.Root));
        Assert.True(view.Focus(control), id);
        Assert.True(view.Key(UiKey.Confirm), id);
    }
}
