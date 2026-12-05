using System.Reflection;
using System.Runtime.CompilerServices;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7DebugMenuRoutingTests
{
    [Fact]
    public void TitleDebugNavigationNeverActivatesContinueUnderTheOverlay()
    {
        Ff7Scene scene = CreateTitle();
        int continued = 0;
        scene.ContinueRequested += () => continued++;
        scene.WorldSwitchRequested += _ => throw new InvalidOperationException("The title cannot switch worlds.");
        Sample(scene);
        Sample(scene, Keys.F2);
        Assert.True(scene.IsDebugMenuOpen);
        Sample(scene);
        Sample(scene, Keys.Down);
        Sample(scene);
        Sample(scene, Keys.J);
        Assert.Equal(0, continued);
        Assert.True(scene.IsTitle);
        Assert.True(scene.IsDebugMenuOpen);
        Sample(scene);
        Sample(scene, Keys.F2);
        Assert.False(scene.IsDebugMenuOpen);
    }

    [Fact]
    public void DiagnosticsCanStartTraceFromTitleOnlyAfterSelectingTheCommand()
    {
        Ff7Scene scene = CreateTitle();
        int traces = 0;
        scene.PerformanceTraceRequested += () => traces++;
        Sample(scene);
        Sample(scene, Keys.F2, Keys.J);
        Assert.Equal(0, traces);
        MenuController menu = Assert.IsType<MenuController>(scene.ActiveDebugRoom);
        Assert.Equal("debug-room", menu.ScreenId);
        menu.SelectEntry("debug-room", "debug-diagnostics");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("debug-diagnostics", menu.ScreenId);
        menu.SelectEntry("debug-diagnostics", "start-fps-trace");
        Sample(scene);
        Sample(scene, Keys.J);
        Assert.Equal(1, traces);
        Assert.False(scene.IsDebugMenuOpen);
        Assert.True(scene.IsTitle);
    }

    [Fact]
    public void CompactInspectorClosesBeforeTheRoom()
    {
        Ff7Scene scene = CreateTitle();
        UiPreferences appearance = new() { TextScale = 150, UiFontSize = 32 };
        Set(scene, "dialoguePreferences", (Func<UiPreferences>)(() => appearance));
        scene.PerformanceTraceRequested += () => { };
        Sample(scene);
        Sample(scene, Keys.F2);
        MenuController menu = Assert.IsType<MenuController>(scene.ActiveDebugRoom);
        menu.PrepareViewport(1280, 720);
        UiView view = menu.BuildView();
        Click(view, "settings-details");
        UiSettingsWorkspace workspace = Assert.IsType<UiSettingsWorkspace>(Find(view.Root, "settings-workspace"));
        Assert.True(workspace.InspectorOpen);
        Sample(scene);
        Sample(scene, Keys.F2);
        Assert.True(scene.IsDebugMenuOpen);
        Assert.False(workspace.InspectorOpen);
        Sample(scene);
        Sample(scene, Keys.F2);
        Assert.False(scene.IsDebugMenuOpen);
    }

    [Theory]
    [InlineData(1280, 720, 100)]
    [InlineData(1280, 720, 150)]
    [InlineData(3440, 1440, 150)]
    public void DebugWorkspaceIsOpaqueOverTitleArtworkAtEveryPane(int width, int height, int textScale)
    {
        Ff7Scene scene = CreateTitle();
        UiPreferences appearance = new() { TextScale = textScale };
        Set(scene, "dialoguePreferences", (Func<UiPreferences>)(() => appearance));
        scene.PerformanceTraceRequested += () => { };
        Sample(scene);
        Sample(scene, Keys.F2);
        MenuController menu = Assert.IsType<MenuController>(scene.ActiveDebugRoom);
        menu.PrepareViewport(width, height);
        UiView view = menu.BuildView();
        UiElement diagnostics = Assert.IsAssignableFrom<UiElement>(Find(view.Root, "debug-diagnostics"));
        float scale = Math.Min(width / view.DesignWidth, height / view.DesignHeight);
        VectorUiTheme theme = new() { PanelBackgroundAlpha = 160 };
        using SKBitmap first = new(width, height);
        using SKBitmap second = new(width, height);
        Draw(first, SKColors.Magenta);
        Draw(second, SKColors.Lime);
        int commandX = (int)(diagnostics.Bounds.Right * scale) - 5;
        int commandY = (int)((diagnostics.Bounds.Y + diagnostics.Bounds.Height / 2) * scale);
        (int X, int Y)[] points = [(2, 2), (width / 2, 36 * height / 720), (commandX, commandY), (width / 2, height - 10)];
        Assert.All(points, point => Assert.Equal(first.GetPixel(point.X, point.Y), second.GetPixel(point.X, point.Y)));
        Assert.Equal(SKColors.Black, first.GetPixel(2, 2));
        Assert.NotEqual(SKColors.Black, first.GetPixel(commandX, commandY));

        void Draw(SKBitmap bitmap, SKColor titleArtwork)
        {
            using BattlePreviewCanvas canvas = new(bitmap);
            canvas.Fill(new UiRect(0, 0, width, height), new UiColor(titleArtwork.Red, titleArtwork.Green, titleArtwork.Blue));
            scene.DrawDebugRoom(canvas, theme, width, height);
        }
    }

    private static void Click(UiView view, string id)
    {
        _ = view.FocusedElement;
        UiRect bounds = Assert.IsAssignableFrom<UiElement>(Find(view.Root, id)).Bounds;
        Assert.False(bounds.IsEmpty);
        view.Pointer(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, true);
    }

    private static UiElement? Find(UiElement root, string id)
    {
        return root.Id == id ? root : root.Children.Select(child => Find(child, id)).FirstOrDefault(element => element is not null);
    }

    private static void Sample(Ff7Scene scene, params Keys[] keys)
    {
        scene.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(1d / 60)), new KeyboardState(keys));
    }

    private static Ff7Scene CreateTitle()
    {
        Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        KeyboardInput input = new() { Profile = ControlsProfile.CreateDefault().WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new([Keys.J], []), replaceConflicts: true) };
        Set(scene, "sharedInput", input);
        Set(scene, "sharedClock", new GameplayClock());
        Set(scene, "soundChannels", new Ff7SoundChannels());
        Set(scene, "movieSkipGesture", new MovieSkipGesture());
        Set(scene, "noticeWindow", new NoticeWindow());
        Set(scene, "envelope", new CombinedSessionSave { ActiveGame = SessionGame.Ff7 });
        return scene;
    }

    private static void Set(Ff7Scene scene, string name, object value)
    {
        typeof(Ff7Scene).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, value);
    }
}
