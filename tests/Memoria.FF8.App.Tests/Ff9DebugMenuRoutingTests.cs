using Memoria.FF8.GameUi;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9DebugMenuRoutingTests
{
    [Theory]
    [InlineData(MenuPresentation.Vector)]
    [InlineData(MenuPresentation.Classic)]
    public void TitleShortcutOwnsInputUntilCrossWorldIsConfirmed(MenuPresentation presentation)
    {
        Host host = new(presentation);
        Assert.False(host.Sample());
        Assert.True(host.Sample(Keys.F2, Keys.Enter));
        MenuController menu = Assert.IsType<MenuController>(host.Room.Menu);
        Assert.Equal("debug-room", menu.ScreenId);
        Assert.Equal(new[] { "world-switch", "debug-diagnostics" }, menu.Entries.Select(entry => entry.Id));
        Assert.Equal("Cross-world", menu.SelectedEntry?.Label);
        Assert.True(host.Sample(Keys.Enter));
        Assert.Equal(0, host.EditorRequests);

        host.Press(Keys.Down);
        host.Press(Keys.Enter);
        Assert.Equal("debug-diagnostics", menu.ScreenId);
        host.Press(Keys.Enter);
        Assert.Equal("debug-shortcuts", menu.ScreenId);
        MenuEntry shortcut = Assert.Single(menu.Entries, entry => entry.Id == nameof(ControlAction.DebugRoom));
        Assert.Equal("Open Debug Room", shortcut.Label);
        Assert.Contains("F2", shortcut.Help);
        host.Press(Keys.F2);
        Assert.Equal("debug-diagnostics", menu.ScreenId);
        host.Press(Keys.F2);
        Assert.Equal("debug-room", menu.ScreenId);
        host.Press(Keys.Escape);
        Assert.Null(host.Room.Menu);
        Assert.Equal(0, host.EditorRequests);

        host.Press(Keys.F2);
        host.Press(Keys.Enter);
        Assert.Null(host.Room.Menu);
        Assert.Equal(1, host.EditorRequests);
        Assert.False(host.Sample(Keys.Enter));
        Assert.Equal(1, host.EditorRequests);
    }

    [Fact]
    public void ReassignedShortcutRespectsExclusiveButtonInputAndUsesTheConfiguredLanguage()
    {
        Host host = new(MenuPresentation.Vector) { Language = "FR" };
        host.Keyboard.Profile = host.Keyboard.Profile.WithoutBinding(ControlAction.DebugRoom, ControlDevice.Keyboard).WithBinding(ControlAction.DebugRoom, ControlDevice.Keyboard, new InputChord([Keys.F8], []), true);
        Assert.False(host.Sample());
        Assert.False(host.Sample(Keys.F2));
        host.Keyboard.NativeButtonsOwnInput = true;
        host.Sample();
        Assert.False(host.Sample(Keys.F8));
        host.Keyboard.NativeButtonsOwnInput = false;
        host.Press(Keys.F8);
        Assert.Equal("Mondes croisés", host.Room.Menu?.SelectedEntry?.Label);
        host.Press(Keys.F8);
        Assert.Null(host.Room.Menu);
        Assert.Equal(0, host.EditorRequests);
    }

    [Fact]
    public void LiveSessionConnectsSaveAndOnlyExplicitCrossWorldSelectionQueuesOrCancelsAfterRewards()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        Host host = new(MenuPresentation.Vector) { Session = Ff9Session.NewGame(resources, retainEffectGraphics: false) };
        host.Press(Keys.F2);
        host.Press(Keys.Down);
        host.Press(Keys.Enter);
        Assert.Equal("debug-session", host.Room.Menu?.ScreenId);
        host.Press(Keys.Enter);
        Assert.Equal(1, host.Saves);
        Assert.Null(host.Room.Menu);

        host.ShowingResult = true;
        host.Press(Keys.F2);
        Assert.Empty(host.Notices);
        host.Press(Keys.Enter);
        Assert.Null(host.Room.Menu);
        Assert.Equal("Open after battle", Assert.Single(host.Notices));
        host.Press(Keys.F2);
        Assert.Equal("Cancel pending switch", host.Room.Menu?.SelectedEntry?.Help);
        host.Press(Keys.Enter);
        Assert.Equal("Pending switch cancelled.", host.Notices.Last());
        host.Press(Keys.F2);
        host.Press(Keys.Enter);
        Assert.Equal(0, host.EditorRequests);
        host.ShowingResult = false;
        Assert.True(host.Sample());
        Assert.False(host.Sample());
        Assert.Equal(1, host.EditorRequests);
    }

    private sealed class Host
    {
        private readonly UiPreferences preferences;
        private long updates;
        internal KeyboardInput Keyboard { get; } = new() { RecoveryNavigationEnabled = true };
        internal Ff9DebugRoom Room { get; }
        internal Ff9Session? Session { get; init; }
        internal string Language { get; init; } = "US";
        internal bool ShowingResult { get; set; }
        internal int EditorRequests { get; private set; }
        internal int Saves { get; private set; }
        internal List<string> Notices { get; } = [];

        internal Host(MenuPresentation presentation)
        {
            preferences = new UiPreferences { MenuPresentation = presentation };
            Room = new Ff9DebugRoom(_ => Assert.Fail("Unexpected remap"), () => EditorRequests++, () => Saves++, Notices.Add);
        }

        internal void Press(Keys key)
        {
            Sample();
            Assert.True(Sample(key));
        }

        internal bool Sample(params Keys[] keys)
        {
            KeyboardState state = new(keys);
            HostMenuInput frame = new(Keyboard, Keyboard.Read(state, true), state, default, default, true, ++updates, 0);
            return Room.Update(frame, new Viewport(0, 0, 1280, 720), Session, ShowingResult, Language, preferences);
        }
    }
}
