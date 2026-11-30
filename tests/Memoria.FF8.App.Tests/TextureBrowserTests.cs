using System.Runtime.InteropServices;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Bitmap = SkiaSharp.SKBitmap;

namespace Memoria.FF8.App.Tests;

public sealed class TextureBrowserTests
{
    [Fact]
    public void Aliases_share_one_selection_and_filtering_preserves_checked_targets()
    {
        TextureBrowserController browser = new(() => { }, _ => { });
        browser.SetRows([new("weapon/1", "Revolver", "Squall / Weapons", "Shared by battle and menu"), new("weapon/1", "Squall weapon alias", "Battle", "Same target"), new("field/1", "Library", "Fields", "Background")]);
        Assert.Equal(2, browser.Leaves.Count);
        ExpandAll(browser);
        SelectLeaf(browser, "weapon/1");
        Assert.Equal("weapon/1", browser.Selected!.Id);
        browser.Toggle();
        browser.Navigate(MenuInput.Tab);
        foreach (char character in "library")
        {
            browser.TextInput(character);
        }
        Assert.Equal("field/1", Assert.Single(browser.Rows, row => !row.GroupNode).Id);
        Assert.Contains("weapon/1", browser.Selection);
        browser.SetRows([new("weapon/1", "Revolver", "Squall / Weapons", "Shared"), new("field/1", "Library", "Fields", "Background")]);
        Assert.Contains("weapon/1", browser.Selection);
    }

    [Fact]
    public void Manual_matching_uses_same_catalog_without_changing_export_selection()
    {
        string? matched = null;
        TextureBrowserController browser = new(() => { }, _ => { }) { Matching = true, Match = id => matched = id };
        browser.SetRows([new("weapon/1", "Revolver", "Squall / Weapons", "Shared")]);
        ExpandAll(browser);
        SelectLeaf(browser, "weapon/1");
        browser.Toggle();
        Assert.Equal("weapon/1", matched);
        Assert.Empty(browser.Selection);
    }

    [Fact]
    public void Unknown_import_opens_matching_and_is_never_checked_silently()
    {
        string? requested = null;
        TextureBrowserController browser = new(() => { }, _ => { }) { Unmatched = id => requested = id };
        browser.SetRows([new("repaint.png", "Repaint", "Unknown", "Choose a target", false)]);
        ExpandAll(browser);
        SelectLeaf(browser, "repaint.png");
        browser.Toggle();
        Assert.Equal("repaint.png", requested);
        Assert.Empty(browser.Selection);
    }

    [Fact]
    public void Busy_cancel_requests_worker_cancellation_without_closing_browser()
    {
        bool closed = false;
        bool cancelled = false;
        TextureBrowserController browser = new(() => closed = true, _ => { }) { Busy = true, CancelWork = () => cancelled = true };
        browser.Cancel();
        Assert.True(cancelled);
        Assert.False(closed);
        browser.Busy = false;
        browser.Cancel();
        Assert.True(closed);
    }

    [Fact]
    public void Paging_bounds_rows_and_search_navigation_does_not_execute_commands()
    {
        int calls = 0;
        TextureBrowserController browser = new(() => { }, _ => calls++);
        browser.SetRows(Enumerable.Range(0, 100).Select(index => new TextureBrowserRow(index.ToString("D3"), "Texture " + index, "Group", "Detail")));
        ExpandAll(browser);
        browser.Select(0);
        browser.Navigate(MenuInput.PageDown);
        Assert.Equal(TextureBrowserController.RowsPerPage, browser.Index);
        browser.Navigate(MenuInput.Tab);
        browser.Navigate(MenuInput.Right);
        browser.Navigate(MenuInput.Confirm);
        Assert.False(browser.SearchFocused);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Pointer_selection_leaves_the_draft_unchanged_until_the_user_marks_the_target()
    {
        int writes = 0;
        TextureBrowserController browser = new(() => { }, _ => writes++);
        browser.SetRows([new("weapon/1", "Revolver", "Squall", "Shared")]);
        ExpandAll(browser);
        var view = browser.BuildView();
        _ = view.FocusedElement;
        int target = browser.Rows.ToList().FindIndex(row => row.Id == "weapon/1");
        Hit(view, $"texture-target-{target}");
        Assert.Equal("weapon/1", browser.Selected!.Id);
        Assert.Empty(browser.Selection);
        Hit(browser.BuildView(), "texture-act-on-target");
        Assert.Contains("weapon/1", browser.Selection);
        Assert.Equal(0, writes);
    }

    [Fact]
    public void Compact_commands_reach_mods_and_the_inspector_expands_and_restores_selection()
    {
        int modRequests = 0;
        TextureBrowserController browser = new(() => { }, _ => { })
        {
            TextScale = 1.5f,
            PreviewAvailable = true,
            ManageMods = () => modRequests++
        };
        browser.SetRows([new("texture", "Preview texture", "Sample", "Original source")]);
        ExpandAll(browser);
        SelectLeaf(browser, "texture");
        var view = browser.BuildView();
        view.Resize(1280, 720);
        Assert.True(Assert.IsType<UiSettingsWorkspace>(Assert.Single(view.Root.Children)).CompactNavigation);
        for (int index = 0; index < 10; index++)
        {
            browser.Navigate(MenuInput.PageRight);
        }
        browser.Navigate(MenuInput.Confirm);
        Assert.Equal(1, modRequests);
        browser.Navigate(MenuInput.Alternate);
        browser.Navigate(MenuInput.Confirm);
        Assert.NotNull(Find(browser.BuildView().Root, "texture-close-preview"));
        browser.Navigate(MenuInput.Cancel);
        Assert.Equal("texture", browser.Selected!.Id);
        Assert.IsType<UiSettingsWorkspace>(Assert.Single(browser.BuildView().Root.Children));
    }

    [Fact]
    public void Group_selection_deduplicates_shared_targets_and_reports_partial_after_leaf_change()
    {
        TextureBrowserController browser = new(() => { }, _ => { });
        browser.SetRows([new("a", "Revolver", "Characters/Squall/Weapons", ""), new("a", "Alias", "Battle", ""), new("b", "Lionheart", "Characters/Squall/Weapons", ""), new("c", "Gloves", "Characters/Zell/Weapons", "")]);
        TextureBrowserRow root = Assert.Single(browser.Rows);
        Assert.True(root.GroupNode);
        browser.Toggle();
        Assert.Equal(3, browser.Selection.Count);
        Assert.Equal(2, browser.CheckState(root));
        ExpandAll(browser);
        SelectLeaf(browser, "b");
        browser.Toggle();
        Assert.Equal(1, browser.CheckState(root));
        browser.Select(0);
        browser.SetExpanded(false);
        Assert.Single(browser.Rows);
        Assert.Equal(2, browser.Selection.Count);
    }

    [Fact]
    public void Select_filtered_only_checks_matching_leaves_and_search_does_not_mutate_selection()
    {
        TextureBrowserController browser = new(() => { }, _ => { });
        browser.SetRows([new("a", "Revolver", "Characters/Squall/Weapons", ""), new("b", "Lionheart", "Characters/Squall/Weapons", "")]);
        browser.FocusSearch();
        foreach (char character in "Revolver")
        {
            browser.TextInput(character);
        }
        Assert.Empty(browser.Selection);
        browser.SelectFiltered();
        Assert.Equal("a", Assert.Single(browser.Selection));
        while (browser.Search.Length != 0)
        {
            browser.Backspace();
        }
        Assert.Equal("a", Assert.Single(browser.Selection));
        Assert.Equal(1, browser.CheckState(browser.Rows[0]));
    }

    [Fact]
    public void Large_catalog_search_advances_in_bounded_batches_and_publishes_latest_query()
    {
        TextureBrowserController browser = new(() => { }, _ => { });
        browser.SetRows(Enumerable.Range(0, 5000).Select(index => new TextureBrowserRow(index.ToString(), "Texture " + index, "Group", "")));
        browser.FocusSearch();
        foreach (char character in "4999")
        {
            browser.TextInput(character);
        }
        Assert.True(browser.Filtering);
        browser.AdvanceFiltering(32);
        Assert.True(browser.Filtering);
        while (browser.Filtering)
        {
            browser.AdvanceFiltering(128);
        }
        Assert.Equal("4999", Assert.Single(browser.Rows, row => !row.GroupNode).Id);
        Assert.Empty(browser.Selection);
    }

    [Fact]
    public void Scope_defaults_and_saved_choices_are_independent()
    {
        TextureBrowserController browser = new(() => { }, _ => { });
        Assert.Equal(0, browser.Scope);
        Assert.True(browser.Resolved);
        browser.Scope = 1;
        Assert.False(browser.Resolved);
        browser.Resolved = true;
        browser.Scope = 2;
        Assert.False(browser.Resolved);
        browser.Scope = 0;
        Assert.True(browser.Resolved);
        browser.Resolved = false;
        browser.Scope = 1;
        Assert.True(browser.Resolved);
        TextureBrowserController restored = new(() => { }, _ => { });
        restored.RestoreSourceModes(browser.SourceModes);
        Assert.False(restored.Resolved);
        restored.Scope = 1;
        Assert.True(restored.Resolved);
        restored.Scope = 2;
        Assert.False(restored.Resolved);
    }

    [Fact]
    public void Select_all_and_clear_ignore_search_without_changing_it()
    {
        TextureBrowserController browser = new(() => { }, _ => { });
        browser.SetRows([new("a", "Revolver", "Characters/Squall", ""), new("b", "Gloves", "Characters/Zell", "")]);
        browser.FocusSearch();
        browser.TextInput('R');
        browser.SelectAll();
        Assert.Equal(2, browser.Selection.Count);
        Assert.Equal("R", browser.Search);
        browser.ClearSelection();
        Assert.Empty(browser.Selection);
        Assert.Equal("R", browser.Search);
    }

    [Theory]
    [InlineData(640, 448, 16)]
    [InlineData(1280, 896, 20)]
    public void Hierarchy_and_review_render_in_scaled_viewports(int width, int height, float fontSize)
    {
        TextureBrowserController browser = new(() => { }, _ => { }) { ScopeDescription = "FFVIII / Classic game / Remastered models / en" };
        browser.SetRows(Enumerable.Range(0, 24).Select(index => new TextureBrowserRow("weapon/" + index, "Synthetic weapon texture " + index, "Characters/Squall/Weapons", "Shared target / original PNG / affects every consumer")));
        ExpandAll(browser);
        SelectLeaf(browser, "weapon/0");
        browser.Toggle();
        browser.Message = "Reading / Validating complete. One edited texture is selected. Unselected resources and mod settings are retained.";
        using Bitmap bitmap = new(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap))
        {
            var view = browser.BuildView();
            view.Resize(width, height);
            view.Draw(canvas, new UiTheme { FontSize = fontSize });
        }
        Assert.NotEqual(SkiaSharp.SKColors.Transparent, bitmap.GetPixel(width / 2, height / 2));
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_TEXTURE_BROWSER_UI_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            bitmap.SavePng(Path.Combine(output, $"texture-hierarchy-{width}.png"));
        }
    }

    [Theory]
    [InlineData(640, 448)]
    [InlineData(1280, 896)]
    public void Matching_keeps_imported_image_beside_the_original_candidate(int width, int height)
    {
        TextureBrowserController browser = new(() => { }, _ => { }) { Matching = true, PreviewAvailable = true, ImportedPreviewAvailable = true, ScopeDescription = "FFVIII / synthetic source / en", Resolved = false };
        browser.SetRows([new("candidate", "Candidate texture", "Characters/Squall", "Candidate original source")]);
        ExpandAll(browser);
        SelectLeaf(browser, "candidate");
        browser.Message = "Compare the imported image with the selected original or resolved candidate.";
        UiView view = browser.BuildView();
        using Bitmap bitmap = new(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap))
        {
            canvas.RegisterHostImage(TextureBrowserController.PreviewImageId, new(1, 1, [new Albeoris.Games.FF8.Imaging.Rgba32(30, 60, 200, 255)]));
            canvas.RegisterHostImage(TextureBrowserController.ImportedPreviewImageId, new(1, 1, [new Albeoris.Games.FF8.Imaging.Rgba32(12, 200, 60, 255)]));
            view.Resize(width, height);
            view.Draw(canvas, new UiTheme());
        }
        float scale = Math.Min(width / view.DesignWidth, height / view.DesignHeight);
        AssertColor("texture-candidate-image", new SkiaSharp.SKColor(30, 60, 200));
        AssertColor("texture-imported-image", new SkiaSharp.SKColor(12, 200, 60));

        void AssertColor(string id, SkiaSharp.SKColor expected)
        {
            UiRect image = Assert.IsType<UiImage>(Find(view.Root, id)).Bounds;
            Assert.False(image.IsEmpty);
            int x = (int)((image.X + image.Width / 2) * scale);
            int y = (int)((image.Y + image.Height / 2) * scale);
            Assert.Equal(expected, bitmap.GetPixel(x, y));
        }
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_TEXTURE_BROWSER_UI_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            bitmap.SavePng(Path.Combine(output, $"texture-matching-{width}.png"));
        }
    }

    [Fact]
    public void Native_multiple_file_callback_preserves_every_selected_unicode_path()
    {
        nint first = Marshal.StringToCoTaskMemUTF8("C:/art/\u96EA.png");
        nint second = Marshal.StringToCoTaskMemUTF8("C:/art/field.ora");
        nint paths = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(paths, first);
            Marshal.WriteIntPtr(paths, IntPtr.Size, second);
            Marshal.WriteIntPtr(paths, IntPtr.Size * 2, 0);
            var result = SdlDesktopDialogs.ReadResult(paths, () => "", multiple: true);
            Assert.Equal("C:/art/\u96EA.png", result.Path);
            Assert.Equal(new[] { "C:/art/\u96EA.png", "C:/art/field.ora" }, result.Paths);
        }
        finally
        {
            Marshal.FreeCoTaskMem(first);
            Marshal.FreeCoTaskMem(second);
            Marshal.FreeHGlobal(paths);
        }
    }
    private static void Hit(UiView view, string id)
    {
        _ = view.FocusedElement;
        UiRect bounds = Assert.IsAssignableFrom<UiElement>(Find(view.Root, id)).Bounds;
        Assert.False(bounds.IsEmpty);
        view.Pointer(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, true);
        view.Pointer(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, false);
    }

    private static UiElement? Find(UiElement root, string id)
    {
        return root.Id == id ? root : root.Children.Select(child => Find(child, id)).FirstOrDefault(element => element is not null);
    }

    private static void SelectLeaf(TextureBrowserController browser, string id)
    {
        browser.Select(browser.Rows.ToList().FindIndex(row => row.Id == id));
    }

    private static void ExpandAll(TextureBrowserController browser)
    {
        for (int index = 0; index < browser.Rows.Count; index++)
        {
            if (browser.Rows[index].GroupNode)
            {
                browser.Select(index);
                browser.SetExpanded(true);
            }
        }
    }

}
