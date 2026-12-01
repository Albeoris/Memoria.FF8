using Bitmap = SkiaSharp.SKBitmap;
using Color = SkiaSharp.SKColor;

using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class ModelBrowserAssetSelectionTests
{
    [Fact]
    public void Filtering_preserves_selections_and_bulk_operations_have_distinct_scope()
    {
        ModelBrowserController browser = Browser();
        browser.SelectAssets(false, clear: true);
        browser.SetAssetSearch("Body");
        browser.SelectAssets(visibleOnly: true);
        Assert.True(browser.SelectedAssets.SetEquals(["body"]));
        browser.SetAssetSearch("Weapon");
        Assert.Equal(1, browser.HiddenSelectedCount);
        browser.SelectAssets(visibleOnly: false);
        Assert.Equal(4, browser.SelectedAssets.Count);
        Assert.DoesNotContain("unsupported", browser.SelectedAssets);
        browser.SelectAssets(false, clear: true);
        Assert.Empty(browser.SelectedAssets);
    }

    [Fact]
    public void Clip_groups_are_tristate_and_do_not_select_geometry_or_preview_weapon()
    {
        ModelBrowserController browser = Browser();
        browser.SelectAssets(false, clear: true);
        browser.SetAssetTab(true);
        browser.ToggleAsset("body-clip");
        Assert.Equal(1, browser.GroupSelection("Base / Clip 000"));
        browser.ToggleGroup("Base / Clip 000");
        Assert.Equal(2, browser.GroupSelection("Base / Clip 000"));
        Assert.False(browser.SelectedAssets.Contains("body"));
        Assert.False(browser.SelectedAssets.Contains("weapon"));
        Assert.Equal("body", browser.ActiveObject);
        browser.ToggleGroup("Base / Clip 000");
        Assert.Equal(0, browser.GroupSelection("Base / Clip 000"));
    }

    [Fact]
    public void Late_discoveries_do_not_change_manually_edited_selection()
    {
        ModelBrowserController browser = Browser();
        browser.ToggleAsset("body");
        browser.AddAsset(new("late", "New compatible clip", "External", true));
        Assert.DoesNotContain("late", browser.SelectedAssets);
        Assert.Contains(browser.Assets, row => row.Id == "late");
    }

    [Fact]
    public void Focus_routes_arrows_and_cancel_discards_pending_action()
    {
        ModelBrowserController browser = Browser();
        int calls = 0;
        browser.OpenAssetPanel(() => calls++);
        browser.Navigate(MenuInput.Down);
        Assert.Equal(0, browser.RotationX);
        Assert.Equal(1, browser.AssetIndex);
        browser.Navigate(MenuInput.Tab);
        browser.Navigate(MenuInput.Up);
        Assert.True(browser.RotationX < 0);
        browser.Cancel();
        browser.ContinueAssetSelection();
        Assert.False(browser.AssetsOpen);
        Assert.Equal(0, calls);
        Assert.Equal(ModelBrowserMode.Viewer, browser.Mode);
    }

    [Fact]
    public void Playback_preserves_native_time_when_speed_or_loop_changes()
    {
        ModelBrowserController browser = Browser();
        browser.SetClipTiming(1, 0.1f);
        browser.ToggleLoop();
        browser.AdvancePlayback(2);
        Assert.Equal(1, browser.PlaybackSeconds);
        browser.StepFrame(-1);
        Assert.Equal(0.9f, browser.PlaybackSeconds, 5);
        browser.CyclePlaybackSpeed();
        Assert.Equal(2, browser.PlaybackSpeed);
        Assert.Equal(0.1f, browser.ClipFrameSeconds);
        browser.Seek(0);
        browser.TogglePlayback();
        browser.AdvancePlayback(0.2f);
        Assert.Equal(0.4f, browser.PlaybackSeconds, 5);
    }

    [Fact]
    public void Native_loop_retains_the_last_sample_for_one_frame_interval()
    {
        ModelBrowserController browser = Browser();
        browser.SetClipTiming(0.1f, 0.1f);
        browser.AdvancePlayback(0.15f);
        Assert.Equal(0.15f, browser.PlaybackSeconds, 5);
        browser.AdvancePlayback(0.1f);
        Assert.Equal(0.05f, browser.PlaybackSeconds, 5);
        Assert.Equal(0.1f, browser.ClipDuration);
    }

    [Theory]
    [InlineData(640, 448)]
    [InlineData(960, 672)]
    [InlineData(1920, 1344)]
    [InlineData(1280, 720)]
    [InlineData(3440, 1440)]
    public void Asset_panel_renders_beside_preview_and_pointer_toggles_only_checkbox(int width, int height)
    {
        ModelBrowserController browser = Browser();
        for (int index = 0; index < 9; index++)
        {
            browser.AddAsset(new("alternative-" + index, "Weapon alternative " + index, "Weapons", false));
        }
        browser.SetDiscoveryStatus("Complete for supported sources");
        browser.UpdateViewport(width, height);
        UiView view = browser.BuildView();
        using Bitmap bitmap = new(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap))
        {
            browser.PreviewImageAvailable = true;
            canvas.RegisterHostImage(ModelBrowserWorkspace.PreviewImageId, new(1, 1, [new(12, 34, 56, 255)]));
            view.Draw(canvas, new UiTheme());
        }
        float scale = Math.Min(width / view.DesignWidth, height / view.DesignHeight);
        UiRect area = browser.PreviewBounds;
        Assert.Equal(Color.FromArgb(12, 34, 56).ToArgb(), bitmap.GetPixel((int)((area.X + area.Width / 2) * scale), (int)((area.Y + area.Height / 2) * scale)).ToArgb());
        Click(view, "model-asset-0", scale);
        Assert.Contains("body", browser.SelectedAssets);
        Click(browser.BuildView(), "model-asset-mark-0", scale);
        Assert.DoesNotContain("body", browser.SelectedAssets);
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_MODEL_BROWSER_UI_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            bitmap.SavePng(Path.Combine(output, $"asset-selection-{width}.png"));
        }
    }

    private static void Click(UiView view, string id, float scale)
    {
        UiElement row = Assert.IsAssignableFrom<UiElement>(Find(view.Root, id));
        float x = (row.Bounds.X + row.Bounds.Width / 2) * scale;
        float y = (row.Bounds.Y + row.Bounds.Height / 2) * scale;
        view.Pointer(x, y, true);
        view.Pointer(x, y, false);
    }

    private static UiElement? Find(UiElement element, string id)
    {
        return element.Id == id ? element : element.Children.Select(child => Find(child, id)).FirstOrDefault(child => child is not null);
    }

    private static ModelBrowserController Browser()
    {
        ModelBrowserController browser = new([new("battle/body", "Squall", "Battle", "Squall", [new("original", "Original")])], () => { }, (_, _) => { }, (_, _) => { });
        browser.OpenViewer();
        browser.AddAsset(new("body", "Body", "Objects", false));
        browser.AddAsset(new("weapon", "Weapon alternative", "Weapons", false));
        browser.AddAsset(new("body-clip", "Body component", "Base / Clip 000", true));
        browser.AddAsset(new("weapon-clip", "Weapon component", "Base / Clip 000", true));
        browser.AddAsset(new("unsupported", "Unsupported source", "Diagnostics", false, false, "Decoder unavailable"));
        browser.OpenAssetPanel();
        return browser;
    }
}
