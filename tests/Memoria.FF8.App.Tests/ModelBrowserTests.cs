using Bitmap = SkiaSharp.SKBitmap;
using Color = SkiaSharp.SKColor;

using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class ModelBrowserTests
{
    [Theory]
    [InlineData("Squall field character", "QUALL", true)]
    [InlineData("Squall field character", "squ?ll*character", true)]
    [InlineData("Squall field character", "squ??ll", false)]
    [InlineData("*field model", "model", true)]
    [InlineData("anything", "", true)]
    [InlineData("anything", "***", true)]
    public void Search_supports_case_insensitive_substrings_and_wildcards(string text, string query, bool expected)
    {
        Assert.Equal(expected, ModelBrowserController.MatchesSearch(text, query));
    }

    [Fact]
    public void Filter_searches_metadata_and_retains_selection_when_still_visible()
    {
        ModelBrowserController browser = Create([Entry("one"), Entry("two") with { Details = ["Balamb Garden library"] }]);
        browser.Select(1);
        browser.SetSearch("garden*lib?ary");
        Assert.Equal("two", Assert.Single(browser.Entries).Id);
        Assert.Equal("two", browser.Selected!.Id);
        browser.SetSearch("no matches");
        Assert.Empty(browser.Entries);
        browser.OpenViewer();
        Assert.Equal(ModelBrowserMode.Catalog, browser.Mode);
    }

    [Fact]
    public void Text_input_only_changes_search_when_focused_and_backspace_removes_one_character()
    {
        ModelBrowserController browser = Create([Entry("Squall")]);
        browser.TextInput('q');
        Assert.Equal("", browser.Search);
        browser.Navigate(MenuInput.Tab);
        browser.TextInput('q');
        browser.TextInput('u');
        browser.TextInput('\r');
        Assert.Equal("qu", browser.Search);
        browser.Backspace();
        Assert.Equal("q", browser.Search);
        browser.OpenViewer();
        browser.TextInput('x');
        Assert.Equal("q", browser.Search);
    }

    [Fact]
    public void Viewer_rotates_zooms_steps_the_filtered_list_and_switches_variants()
    {
        ModelBrowserController browser = Create([Entry("one"), Entry("pick-two"), Entry("pick-three")]);
        browser.SetSearch("pick");
        browser.OpenViewer();
        browser.Navigate(MenuInput.Right);
        browser.Navigate(MenuInput.Up);
        browser.Navigate(MenuInput.PageUp);
        Assert.True(browser.RotationY > 0);
        Assert.True(browser.RotationX < 0);
        Assert.True(browser.Zoom > 1);
        browser.Navigate(MenuInput.Alternate);
        Assert.Equal("mod", browser.CurrentVariant!.Id);
        browser.Navigate(MenuInput.PageRight);
        Assert.Equal("pick-three", browser.Selected!.Id);
        Assert.Equal("original", browser.CurrentVariant!.Id);
        Assert.Equal(1f, browser.Zoom);
        browser.Navigate(MenuInput.PageRight);
        Assert.Equal("pick-two", browser.Selected!.Id);
        browser.ZoomBy(float.PositiveInfinity);
        browser.ZoomBy(1000);
        Assert.Equal(10f, browser.Zoom);
        browser.ZoomBy(0.00001f);
        Assert.Equal(0.1f, browser.Zoom);
    }

    [Fact]
    public void Commands_use_the_selected_variant_and_cancel_unwinds_each_level()
    {
        int closed = 0;
        List<string> commands = [];
        ModelBrowserController browser = new([Entry("one")], () => closed++, (entry, variant) => commands.Add("export:" + variant.Id), (entry, variant) => commands.Add("import:" + entry.Id));
        browser.OpenViewer();
        browser.CycleVariant();
        browser.Navigate(MenuInput.Confirm);
        browser.Navigate(MenuInput.Confirm);
        Assert.Equal("export:mod", Assert.Single(commands));
        browser.OpenCommands();
        browser.Navigate(MenuInput.Down);
        browser.Navigate(MenuInput.Confirm);
        Assert.Equal("import:one", commands[1]);
        browser.OpenCommands();
        browser.Cancel();
        Assert.Equal(ModelBrowserMode.Viewer, browser.Mode);
        browser.Cancel();
        Assert.Equal(ModelBrowserMode.Catalog, browser.Mode);
        browser.Cancel();
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Default_variant_command_persists_across_reopen_and_temporary_previews()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{}");
            ModelBrowserEntry model = Entry("one") with { Variants = [new("original", "Original"), new("resolved", "Resolved")] };
            UiPreferences preferences = UiPreferences.Load(path);
            void SaveDefault(string id)
            {
                preferences = preferences with { ModelBrowserDefaultVariant = id };
                preferences.Save(path);
            }

            ModelBrowserController browser = new([], () => { }, (_, _) => { }, (_, _) => { }, preferences.ModelBrowserDefaultVariant, SaveDefault);
            browser.Refresh([model]);
            Assert.Equal("original", browser.CurrentVariant?.Id);
            browser.OpenViewer();
            browser.CycleVariant();
            browser.OpenCommands();
            Assert.Equal("Set Resolved as default", browser.DefaultVariantCommandText);
            browser.Navigate(MenuInput.Up);
            browser.Navigate(MenuInput.Confirm);
            Assert.Equal("Resolved is the default", browser.DefaultVariantCommandText);
            browser.Cancel();
            browser.CycleVariant();
            browser.Refresh([model]);
            Assert.Equal("original", browser.CurrentVariant?.Id);

            UiPreferences restored = UiPreferences.Load(path);
            ModelBrowserController reopened = new([], () => { }, (_, _) => { }, (_, _) => { }, restored.ModelBrowserDefaultVariant, SaveDefault);
            reopened.Refresh([model]);
            Assert.Equal("resolved", reopened.CurrentVariant?.Id);
            reopened.OpenViewer();
            reopened.CycleVariant();
            reopened.OpenCommands();
            Click(reopened.BuildView(), "model-command-2");
            Assert.Equal("Original is the default", reopened.DefaultVariantCommandText);
            Assert.Equal("original", UiPreferences.Load(path).ModelBrowserDefaultVariant);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Default_package_falls_back_to_resolved_only_for_models_it_does_not_provide()
    {
        ModelBrowserVariant[] variants = [new("original", "Original"), new("mod", "Example mod"), new("resolved", "Resolved")];
        ModelBrowserEntry first = Entry("one") with { Variants = variants };
        ModelBrowserEntry second = Entry("two") with { Variants = variants };
        ModelBrowserController browser = new([first, second], () => { }, (_, _) => { }, (_, _) => { }, "mod", packageProvidesModel: (model, package) => model == "one" && package == "mod");
        Assert.Equal("mod", browser.CurrentVariant?.Id);
        browser.Select(1);
        Assert.Equal("resolved", browser.CurrentVariant?.Id);
        browser.Select(0);
        Assert.Equal("mod", browser.CurrentVariant?.Id);
        browser.Refresh([first with { Variants = [variants[0], variants[2]] }, second]);
        Assert.Equal("resolved", browser.CurrentVariant?.Id);
        browser.Refresh([first, second]);
        Assert.Equal("mod", browser.CurrentVariant?.Id);
    }

    [Fact]
    public void Refresh_preserves_entry_and_variant_identity_when_order_changes()
    {
        ModelBrowserEntry one = Entry("one");
        ModelBrowserEntry two = Entry("two");
        ModelBrowserController browser = Create([one, two]);
        browser.Select(1);
        browser.CycleVariant();
        browser.Refresh([two with { Variants = two.Variants.Reverse().ToArray() }, one]);
        Assert.Equal("two", browser.Selected!.Id);
        Assert.Equal("mod", browser.CurrentVariant!.Id);
    }

    [Fact]
    public void Scaled_pointer_selects_rows_opens_preview_and_activates_commands_once()
    {
        int exported = 0;
        ModelBrowserController browser = new([Entry("one"), Entry("two")], () => { }, (_, _) => exported++, (_, _) => { });
        browser.UpdateViewport(1920, 1344);
        UiView view = browser.BuildView();
        Click(view, "model-catalog-1");
        Assert.Equal("two", browser.Selected!.Id);
        Click(browser.BuildView(), "model-preview");
        Assert.Equal(ModelBrowserMode.Viewer, browser.Mode);
        Click(browser.BuildView(), "model-open-commands");
        Assert.Equal(ModelBrowserMode.Commands, browser.Mode);
        view = browser.BuildView();
        (float x, float y) = Center(view, "model-command-0");
        view.Pointer(x, y, true);
        view.Pointer(x, y, true);
        Assert.Equal(1, exported);
    }

    [Fact]
    public void Clicking_selected_row_opens_viewer_and_command_popup_blocks_controls_behind_it()
    {
        ModelBrowserController browser = Create([Entry("one"), Entry("two")]);
        UiView view = browser.BuildView();
        Click(view, "model-catalog-0");
        Assert.Equal(ModelBrowserMode.Viewer, browser.Mode);
        browser.OpenCommands();
        Click(browser.BuildView(), "model-preview");
        Assert.Equal("one", browser.Selected!.Id);
        Assert.Equal(ModelBrowserMode.Commands, browser.Mode);
        browser.BuildView().Key(UiKey.Cancel);
        Assert.Equal(ModelBrowserMode.Viewer, browser.Mode);
        browser.BuildView().Key(UiKey.Cancel);
        Assert.Equal(ModelBrowserMode.Catalog, browser.Mode);
    }

    [Fact]
    public void Enlarged_preview_preserves_the_model_variant_and_closes_before_the_viewer()
    {
        ModelBrowserController browser = Create([Entry("one")]);
        browser.OpenViewer();
        UiRect previous = browser.PreviewBounds;
        browser.Navigate(MenuInput.FocusRight);
        Assert.True(browser.PreviewExpanded);
        Assert.True(browser.PreviewBounds.Width > previous.Width);
        Assert.True(browser.PreviewBounds.Height >= previous.Height);
        Assert.Equal("one", browser.Selected!.Id);
        Assert.Equal("original", browser.CurrentVariant!.Id);
        browser.Navigate(MenuInput.Cancel);
        Assert.Equal(ModelBrowserMode.Viewer, browser.Mode);
        Assert.False(browser.PreviewExpanded);
        Assert.Equal(previous, browser.PreviewBounds);
    }

    [Theory]
    [InlineData(640, 448)]
    [InlineData(960, 672)]
    [InlineData(1920, 1344)]
    public void Catalog_viewer_and_commands_render_without_covering_the_gpu_preview(int width, int height)
    {
        ModelBrowserController browser = Create(Enumerable.Range(0, 16).Select(index => Entry("Field character " + index)).ToArray());
        browser.Select(13);
        browser.SetMessage("Model ready. Select a variant to compare your mod.");
        foreach (ModelBrowserMode mode in Enum.GetValues<ModelBrowserMode>())
        {
            if (mode == ModelBrowserMode.Viewer)
            {
                browser.OpenViewer();
            }
            else if (mode == ModelBrowserMode.Commands)
            {
                browser.OpenCommands();
            }
            using Bitmap bitmap = new(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
            using (BattlePreviewCanvas canvas = new(bitmap))
            {
                UiView view = browser.BuildView();
                view.Resize(width, height);
                browser.PreviewImageAvailable = true;
                canvas.RegisterHostImage(ModelBrowserWorkspace.PreviewImageId, new(1, 1, [new(12, 34, 56, 255)]));
                view.Draw(canvas, new UiTheme());
            }
            (float x, float y) = Center(browser.BuildView(), "model-preview");
            Assert.Equal(Color.FromArgb(12, 34, 56).ToArgb(), bitmap.GetPixel((int)x, (int)y).ToArgb());
            string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_MODEL_BROWSER_UI_OUTPUT");
            if (!string.IsNullOrWhiteSpace(output))
            {
                Directory.CreateDirectory(output);
                bitmap.SavePng(Path.Combine(output, $"{mode.ToString().ToLowerInvariant()}-{width}.png"));
            }
        }
    }

    [Theory]
    [InlineData(1280, 720, 1)]
    [InlineData(1280, 720, 1.5)]
    [InlineData(3440, 1440, 1)]
    [InlineData(3440, 1440, 1.5)]
    public void Scaled_model_browser_keeps_named_commands_reachable_beside_a_large_preview(int width, int height, float textScale)
    {
        ModelBrowserController browser = Create([Entry("Bahnhofswache und Werkstattmodell")]);
        browser.InterfaceLanguage = () => "de";
        browser.TextScale = textScale;
        browser.UpdateViewport(width, height);
        browser.OpenViewer();
        browser.OpenCommands();
        UiView view = browser.BuildView();
        UiElement command = Assert.IsAssignableFrom<UiElement>(Find(view.Root, "model-command-2"));
        UiRect preview = browser.WindowPreviewBounds();
        Assert.True(preview.Width > width / 2);
        Assert.True(preview.Height > height / 2);
        Assert.True(command.Bounds.Height >= 22 * textScale);
        Assert.True(view.Focus(command));
        Assert.Same(command, view.FocusedElement);
    }
    private static void Click(UiView view, string id)
    {
        (float x, float y) = Center(view, id);
        Click(view, x, y);
    }

    private static (float X, float Y) Center(UiView view, string id)
    {
        _ = view.FocusedElement;
        UiRect bounds = Assert.IsAssignableFrom<UiElement>(Find(view.Root, id)).Bounds;
        Assert.False(bounds.IsEmpty, $"Visible control {id} has no layout bounds.");
        float scale = Math.Min(view.ViewportWidth / view.DesignWidth, view.ViewportHeight / view.DesignHeight);
        return (scale * (bounds.X + bounds.Width / 2), scale * (bounds.Y + bounds.Height / 2));
    }

    private static UiElement? Find(UiElement element, string id)
    {
        return element.Id == id ? element : element.Children.Select(child => Find(child, id)).FirstOrDefault(child => child is not null);
    }

    private static void Click(UiView view, float x, float y)
    {
        view.Pointer(x, y, true);
        view.Pointer(x, y, false);
    }

    private static ModelBrowserController Create(ModelBrowserEntry[] entries)
    {
        return new ModelBrowserController(entries, () => { }, (_, _) => { }, (_, _) => { });
    }

    private static ModelBrowserEntry Entry(string name)
    {
        return new ModelBrowserEntry(name, name, "Field", "character", [new("original", "Original"), new("mod", "Example mod")]);
    }
}
