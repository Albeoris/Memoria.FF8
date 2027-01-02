using Memoria.FF8.GameUi;
using Memoria.FF8.Localization.Authoring;
using Memoria.FF8.Mods;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class ModWorkshopTests
{
    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void Workshop_groups_original_entries_and_reveals_translation_order_in_a_small_view(MenuPresentation presentation)
    {
        MenuController menu = Create();
        menu.Presentation = presentation;
        menu.Open("mods-create", true);
        menu.Data.Settings["Text scale"] = "150%";
        menu.PrepareViewport(640, 448);

        (string Family, string[] Entries)[] routes =
        [
            ("lighting", ["mods-lighting-create", "mods-lighting-edit"]),
            ("scene", ["mods-scene3d-create", "mods-scene3d-edit"]),
            ("gf", ["mods-create-new", "mods-edit-existing", "mods-edit-playthrough"]),
            ("localization", ["mods-localization-new", "mods-localization-patch", "mods-localization-convert", "mods-localization-stack"])
        ];
        foreach ((string family, string[] entries) in routes)
        {
            UiView view = menu.BuildView();
            UiElement category = Control(view, "workshop-family-" + family);
            Assert.True(view.Focus(category));
            menu.Navigate(MenuInput.Confirm);
            Assert.Equal("mods-create", menu.ScreenId);
            view = menu.BuildView();
            UiScrollPanel commands = Assert.IsType<UiScrollPanel>(Control(view, "workshop-commands"));
            foreach (string entry in entries)
            {
                UiElement command = Control(view, entry);
                Assert.True(command.Bounds.X >= commands.Bounds.X);
                Assert.True(command.Bounds.Right <= commands.Bounds.Right);
            }
            Assert.True(commands.Bounds.Height >= 0.75f * 448);
        }

        menu.SelectEntry("mods-create", "mods-localization-stack");
        UiView orderView = menu.BuildView();
        UiElement order = Control(orderView, "mods-localization-stack");
        UiScrollPanel pane = Assert.IsType<UiScrollPanel>(Control(orderView, "workshop-commands"));
        Assert.Same(order, orderView.FocusedElement);
        Assert.True(pane.Bounds.Intersect(order.Bounds).Height > 0);
        CaptureWorkshop(menu, 640, 448, "workshop-" + presentation);
        orderView.Pointer(order.Bounds.X + 20, pane.Bounds.Intersect(order.Bounds).Y + 5, true);
        Assert.Equal("localization-stack", menu.ScreenId);
        menu.Back();
        Assert.Equal("mods-localization-stack", menu.BuildView().FocusedElement?.Id);
    }

    [Theory]
    [InlineData(640, 448, 100)]
    [InlineData(640, 448, 150)]
    [InlineData(1280, 720, 100)]
    [InlineData(1280, 720, 150)]
    public void Workshop_rail_and_commands_cover_three_quarters_of_the_window(int width, int height, int scale)
    {
        MenuController menu = Create();
        menu.Open("mods-create", true);
        menu.Data.Settings["Text scale"] = scale + "%";
        menu.PrepareViewport(width, height);
        menu.OpenModWorkshop("localization");
        CaptureWorkshop(menu, width, height, $"workshop-{width}x{height}-{scale}");
        UiView view = menu.BuildView();
        UiRect rail = Control(view, "workshop-families").Bounds;
        UiRect commands = Control(view, "workshop-commands").Bounds;
        float percent = (rail.Width * rail.Height + commands.Width * commands.Height) / (width * height) * 100;
        Console.WriteLine($"Workshop {width}×{height}, {scale}% text: rail {rail.Width:F1}×{rail.Height:F1}, commands {commands.Width:F1}×{commands.Height:F1}, area {percent:F2}%");
        Assert.True(percent >= 75);
        if (width == 1280 && scale == 150 && Environment.GetEnvironmentVariable("MEMORIA_FF8_WORKSHOP_RENDER_DIR") is not null)
        {
            menu.ConnectLocalizationText((_, fallback) => fallback, () => "ru");
            CaptureWorkshop(menu, width, height, "workshop-ru");
        }
    }

    [Fact]
    public void Preparing_a_working_copy_has_no_side_effect_until_the_write_command()
    {
        MenuController menu = Create();
        List<string> writes = [];
        menu.Open("mods-create");

        void PrepareCopy()
        {
            menu.OpenWorkshopPackageForm("Protected (copy)", _ => "Mods/Memoria", "mods-create", name =>
            {
                writes.Add(name);
                return true;
            }, "Bundled/Protected");
        }

        PrepareCopy();
        Assert.Equal("workshop-package", menu.ScreenId);
        Assert.Empty(writes);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("mods-create", menu.ScreenId);
        Assert.Empty(writes);

        PrepareCopy();
        menu.SelectEntry("workshop-package", "name");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("workshop-package-characters", menu.ScreenId);
        Assert.True(menu.EnterLocalizationCharacter('!'));
        menu.Back();
        Assert.Empty(writes);
        menu.SelectEntry("workshop-package", "write");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("Protected (copy)!", Assert.Single(writes));
        Assert.Equal("mods-create", menu.ScreenId);
    }

    [Theory]
    [InlineData(640, 448)]
    [InlineData(1280, 720)]
    public void Scene_editor_keeps_its_live_canvas_clear_of_commands(int width, int height)
    {
        MenuController menu = Create();
        menu.Register(new()
        {
            Id = "field-scene-3d-edit",
            Title = "Edit 3D field scene",
            Help = "Edit the current field.",
            Entries = _ =>
            [
                new("import", "Import GLB from Blender", "", Action: new("field-scene-3d", "import")),
                new("inspection", "Preview camera", "", Action: new("field-scene-3d", "inspection")),
                new("close", "Close editor", "", Action: new("field-scene-3d", "close")),
                new("save", "Save scene", "", Action: new("field-scene-3d", "save"))
            ]
        });
        menu.Open("field-scene-3d-edit", true);
        menu.Data.Settings["Text scale"] = "150%";
        menu.PrepareViewport(width, height);

        UiView view = menu.BuildView();
        UiRect canvas = menu.GetScene3DWorkshopCanvas();
        Assert.True(canvas.Width > 200 && canvas.Height > 100);
        foreach (string id in new[] { "scene3d-navigation", "scene3d-inspector", "close", "save" })
        {
            Assert.True(canvas.Intersect(Control(view, id).Bounds).IsEmpty);
        }

        Assert.True(view.Focus(Control(view, "scene3d-group-preview")));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("inspection", menu.BuildView().FocusedElement?.Id);
        Assert.Equal(canvas, menu.GetScene3DWorkshopCanvas());
        CaptureWorkshop(menu, width, height, "scene-" + width);
    }

    [Fact]
    public void Package_confirmation_uses_the_planned_paths_and_preserves_a_competing_write()
    {
        string root = Path.Combine(Path.GetTempPath(), "ff8-workshop-" + Guid.NewGuid().ToString("N"));
        Guid key = Guid.NewGuid();
        string lighting = FieldLightingPackageStore.PlannedPackageDirectory(root, " Stair lights ", key);
        string scene = FieldScene3DPackageStore.PlannedPackageDirectory(root, key);
        Assert.False(Directory.Exists(root));
        try
        {
            Assert.Equal(lighting, FieldLightingPackageStore.Create(root, " Stair lights ", key).Package.RootDirectory);
            Assert.Equal(scene, FieldScene3DPackageStore.Create(root, " Stair scene ", packageKey: key).Package.RootDirectory);

            string lightingMarker = Path.Combine(lighting, FieldLightingSceneIO.ComponentPath);
            string sceneMarker = Path.Combine(scene, FieldSceneDocuments.ComponentPath);
            byte[] lightingBefore = File.ReadAllBytes(lightingMarker);
            byte[] sceneBefore = File.ReadAllBytes(sceneMarker);
            Assert.Throws<IOException>(() => FieldLightingPackageStore.Create(root, "Stair lights", key));
            Assert.Throws<IOException>(() => FieldScene3DPackageStore.Create(root, "Different title", packageKey: key));
            Assert.Equal(lightingBefore, File.ReadAllBytes(lightingMarker));
            Assert.Equal(sceneBefore, File.ReadAllBytes(sceneMarker));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void Closing_a_dirty_translation_requires_an_explicit_discard_or_save()
    {
        using LocalizationWorkbenchController workbench = new() { Enabled = true };
        LocalizationRecord row = new() { Key = "ui.example", Category = "System", File = "menu", Source = "Source", SourcePresent = true, Target = "Original", TargetPresent = true };
        LocalizationEditingSession session = new(new LocalizationProjectStore(Path.GetTempPath()), new FieldMessageTargetSyntax(), new("test", new(row.Category, row.File, row.Key), row, new(true, "Original"), "original"));
        workbench.Open(session, [new("target", "Target", row.Target, true)], "Translation");
        session.SetDraft(new(true, "Changed"));
        using SKBitmap bitmap = new(640, 448);
        using BattlePreviewCanvas renderer = new(bitmap, Path.Combine(Path.GetTempPath(), "unconfigured-game-resources"));
        renderer.BeginFrame(TimeSpan.Zero);
        workbench.Draw(renderer, new(0, 0, 640, 448), new UiTheme());
        workbench.HandleControllerInput(0, confirm: true, cancel: false);
        Assert.Equal(LocalizationSessionMode.Preview, session.Mode);
        workbench.HandleControllerInput(0, confirm: false, cancel: true);
        Assert.Equal(LocalizationSessionMode.Edit, session.Mode);

        workbench.HandleControllerInput(0, confirm: false, cancel: true);
        Assert.True(workbench.DisableRequested);
        Assert.True(session.IsDirty);
        workbench.HandleControllerInput(0, confirm: false, cancel: true);
        Assert.False(workbench.DisableRequested);
        Assert.True(session.IsDirty);

        Assert.True(workbench.HandleCommand(UiEditCommand.Cancel));
        workbench.DiscardAndDisable();
        Assert.Equal(LocalizationSessionMode.Closed, session.Mode);
        Assert.False(workbench.Enabled);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void Ff7TranslationUsesTheConfiguredResourceLanguage(MenuPresentation presentation)
    {
        MenuController menu = Create("en");
        menu.Presentation = presentation;
        menu.Open("mods-create", true);
        UiView view = menu.BuildView();
        Assert.True(view.Focus(Control(view, "workshop-family-localization")));
        menu.Navigate(MenuInput.Confirm);
        view = menu.BuildView();
        Assert.True(view.Focus(Control(view, "mods-ff7-localization-new")));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("localization-new", menu.ScreenId);
        Assert.Contains(menu.Entries, entry => entry.Id == "base" && entry.Label == "FINAL FANTASY VII · en");
        Assert.DoesNotContain(menu.Entries, entry => entry.Id is "references" or "source-reference");
        menu.Execute(new("localization-format"));
        Assert.Contains(menu.Entries, entry => entry.Id == "format" && entry.Label.Contains(".xlsx", StringComparison.Ordinal));
    }

    private static MenuController Create(string? language = null)
    {
        var source = GuardianForceAbilityEditorTests.Source();
        MenuController menu = new(() => new MenuData());
        menu.ConnectGuardianForceEditor(() => new(source, null, [], [], []), id => "GF" + id, id => "Ability" + id, id => "Description" + id, action => action.ToString(), (_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), (_, _, _) => throw new InvalidOperationException());
        menu.ConnectLocalizationAuthoring(new("Mods", () => [], (_, _, _) => throw new InvalidOperationException()) { Ff7Directory = language is null ? null : "FFVII", Ff7Language = language });
        menu.ConnectLocalizationStack(() => new([], []), _ => { });
        return menu;
    }

    private static UiElement Control(UiView view, string id) => Descendants(view.Root).Single(element => element.Id == id);

    private static void CaptureWorkshop(MenuController menu, int width, int height, string id)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_WORKSHOP_RENDER_DIR");
        if (directory is null)
        {
            return;
        }
        Directory.CreateDirectory(directory);
        using SKBitmap bitmap = new(width, height);
        using BattlePreviewCanvas renderer = new(bitmap, Path.Combine(Path.GetTempPath(), "unconfigured-game-resources"));
        renderer.BeginFrame(TimeSpan.Zero);
        menu.BuildView().Draw(renderer, menu.CreateTheme());
        bitmap.SavePng(Path.Combine(directory, id + ".png"));
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
