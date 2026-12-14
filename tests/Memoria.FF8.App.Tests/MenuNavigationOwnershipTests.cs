using System.Reflection;
using System.Runtime.CompilerServices;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class MenuNavigationOwnershipTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(false, false, "screen")]
    [InlineData(false, true, "screen")]
    [InlineData(true, false, "screen")]
    [InlineData(true, true, "screen")]
    [InlineData(false, false, "chooser")]
    [InlineData(false, true, "chooser")]
    [InlineData(true, false, "chooser")]
    [InlineData(true, true, "chooser")]
    [InlineData(false, false, "pointer")]
    [InlineData(false, true, "pointer")]
    [InlineData(true, false, "pointer")]
    [InlineData(true, true, "pointer")]
    [InlineData(false, false, "modal")]
    [InlineData(false, true, "modal")]
    [InlineData(true, false, "modal")]
    [InlineData(true, true, "modal")]
    public void BothHostsDrainHeldNavigationWhenTheActualMenuRecipientChanges(bool ff7, bool controller, string boundary)
    {
        using HostRoute route = new(ff7, controller);
        MenuController menu = route.Menu;
        if (boundary is "chooser" or "screen")
        {
            menu.Open("main");
            int destination = menu.Entries.ToList().FindIndex(entry => entry.Id == (boundary == "chooser" ? "status" : "item"));
            Assert.True(destination >= 0);
            menu.SelectEntry("main", menu.Entries[(destination + menu.Entries.Count - 1) % menu.Entries.Count].Id, allowDisabled: true);
        }
        else if (boundary == "modal")
        {
            menu.Open("owner-modal");
            menu.SelectEntry("owner-modal", "second");
        }
        else
        {
            menu.Open(boundary == "pointer" ? "item-use" : "item");
        }
        route.Sample(0);
        route.Sample(10, direction: 1, confirm: boundary != "pointer");
        if (boundary == "pointer")
        {
            UiView view = menu.BuildView();
            UiList header = Assert.Single(Descendants(view.Root).OfType<UiList>(), list => list.Id == "inventory-navigation");
            int x = (int)(header.Bounds.X + header.Bounds.Width / header.Items.Count * 1.5f);
            int y = (int)(header.Bounds.Y + header.Bounds.Height / 2);
            route.Sample(100, direction: 1, pointer: new(x, y, 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
            Assert.Equal("item-rearrange", menu.ScreenId);
        }
        else if (boundary == "screen")
        {
            Assert.Equal("item", menu.ScreenId);
        }
        else if (boundary == "modal")
        {
            Assert.True(menu.IsSettingsModalOpen);
            Assert.Equal("owner-modal", menu.ScreenId);
        }
        else
        {
            Assert.True(menu.IsSelectingCharacter);
            Assert.Equal("main", menu.ScreenId);
        }
        string? selected = Selection();
        route.Sample(360, direction: 1);
        route.Sample(1000, direction: 1);
        Assert.Equal(selected, Selection());
        route.Sample(1001);
        route.Sample(1002, direction: 1);
        Assert.NotEqual(selected, Selection());

        string? Selection()
        {
            return menu.BuildView().FocusedElement?.Id + "/" + (menu.IsSelectingCharacter ? menu.CharacterSelectionIndex : menu.SelectedIndex);
        }
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BothHostsKeepNormalRepeatsWithinTheSameRecipient(bool ff7, bool controller)
    {
        using HostRoute route = new(ff7, controller);
        route.Menu.Open("item-use");
        route.Sample(0);
        route.Sample(10, direction: 1);
        Assert.Equal(1, route.Menu.SelectedIndex);
        route.Sample(359, direction: 1);
        Assert.Equal(1, route.Menu.SelectedIndex);
        route.Sample(360, direction: 1);
        Assert.Equal(0, route.Menu.SelectedIndex);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BothHostsDetectSameScreenReopeningBetweenInputUpdates(bool ff7, bool controller)
    {
        using HostRoute route = new(ff7, controller);
        route.Menu.Open("item-use");
        route.Sample(0);
        route.Sample(10, direction: 1);
        route.Menu.Open("item-use");
        int selected = route.Menu.SelectedIndex;
        route.Sample(360, direction: 1);
        route.Sample(1000, direction: 1);
        Assert.Equal(selected, route.Menu.SelectedIndex);
        route.Sample(1001);
        route.Sample(1002, direction: 1);
        Assert.NotEqual(selected, route.Menu.SelectedIndex);
        route.Sample(1003);
        route.Menu.Open("item-use");
        int reopenedSelection = route.Menu.SelectedIndex;
        route.Sample(1004, direction: 1);
        Assert.NotEqual(reopenedSelection, route.Menu.SelectedIndex);
        int afterFreshPress = route.Menu.SelectedIndex;
        route.Sample(1353, direction: 1);
        Assert.Equal(afterFreshPress, route.Menu.SelectedIndex);
        route.Sample(1354, direction: 1);
        Assert.NotEqual(afterFreshPress, route.Menu.SelectedIndex);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(false, false, MenuPresentation.Classic)]
    [InlineData(false, true, MenuPresentation.Classic)]
    [InlineData(true, false, MenuPresentation.Classic)]
    [InlineData(true, true, MenuPresentation.Classic)]
    [InlineData(false, false, MenuPresentation.Vector)]
    [InlineData(false, true, MenuPresentation.Vector)]
    [InlineData(true, false, MenuPresentation.Vector)]
    [InlineData(true, true, MenuPresentation.Vector)]
    public void StatusNavigationKeepsSelectionUntilActualPointerInput(bool ff7, bool controller, MenuPresentation presentation)
    {
        using HostRoute route = new(ff7, controller);
        MenuController menu = route.Menu;
        menu.Presentation = presentation;
        menu.Open("status");
        route.Sample(0);
        UiView view = menu.BuildView();
        UiRect bounds = Assert.Single(Descendants(view.Root).OfType<UiButton>(), button => button.Id == "status-info").Bounds;
        MouseState AtInfo(int offset = 0, ButtonState left = ButtonState.Released)
        {
            return new((int)(bounds.X + bounds.Width / 2) + offset, (int)(bounds.Y + bounds.Height / 2), 0, left, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        }
        MouseState pointer = AtInfo();
        route.Sample(1, pointer: pointer);
        Assert.Equal("status-info", menu.SelectedEntry?.Id);
        route.Sample(10, direction: 1, pointer: pointer);
        Assert.Equal("status-limit", menu.SelectedEntry?.Id);
        route.Sample(11, direction: 1, pointer: pointer);
        Assert.Equal("status-limit", menu.SelectedEntry?.Id);
        route.Sample(20, direction: -1, pointer: pointer);
        Assert.Equal("status-info", menu.SelectedEntry?.Id);
        route.Sample(370, direction: -1, pointer: pointer);
        Assert.Equal("status-stats", menu.SelectedEntry?.Id);
        pointer = AtInfo(1);
        route.Sample(371, direction: -1, pointer: pointer);
        Assert.Equal("status-info", menu.SelectedEntry?.Id);
        route.Sample(1000, direction: -1, pointer: pointer);
        Assert.Equal("status-info", menu.SelectedEntry?.Id);
        route.Sample(1001, pointer: pointer);
        route.Sample(1002, direction: -1, pointer: pointer);
        Assert.Equal("status-stats", menu.SelectedEntry?.Id);
        route.Sample(1003, confirm: true, pointer: pointer);
        Assert.Equal("status-stats", menu.ScreenId);
        menu.Navigate(MenuInput.Cancel);
        route.Sample(1004, pointer: pointer);
        Assert.Equal("status-stats", menu.SelectedEntry?.Id);
        route.Sample(1005, pointer: AtInfo(1, ButtonState.Pressed));
        Assert.Equal("status-info", menu.ScreenId);
    }

    internal sealed class HostRoute : IDisposable
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly string directory = Path.Combine(Path.GetTempPath(), "memoria-menu-owner-" + Guid.NewGuid().ToString("N"));
        private readonly bool controller;
        private readonly KeyboardInput keyboard = new();
        private readonly object host;
        private readonly HostPhysicalInput physical;
        private KeyboardState keys;
        private GamePadState pad;
        private MouseState mouse;
        private long frame;
        private bool pointerPressed;

        internal MenuController Menu { get; }

        internal HostRoute(bool ff7, bool controller, MenuData? suppliedData = null, Action<MenuAction>? apply = null)
        {
            this.controller = controller;
            MenuData data = suppliedData ?? new();
            if (suppliedData is null)
            {
                data.Characters.Add(new() { Id = "character-0", NativeId = 0, Name = "First", InParty = true, CurrentHp = 100, MaximumHp = 100 });
                data.Characters.Add(new() { Id = "character-1", NativeId = 1, Name = "Second", InParty = true, CurrentHp = 100, MaximumHp = 100 });
                data.Items.Add(new() { Id = "potion", Name = "Potion", Quantity = 6, NativeFieldUseSupported = true });
                data.Items.Add(new() { Id = "antidote", Name = "Antidote", Quantity = 6, NativeFieldUseSupported = true });
            }
            data.SupportedActions.Add("open-modal");
            MenuController? menu = null;
            Menu = menu = new(() => data, action =>
            {
                apply?.Invoke(action);
                if (action.Kind == "open-modal")
                {
                    menu!.InvokeSettingsActions([new("First", () => { }), new("Second", () => { })]);
                }
            });
            Menu.Register(new()
            {
                Id = "owner-modal",
                Title = "Options",
                Help = "Choose an option.",
                Entries = _ => [new("open", "Open", "Open options.", Action: new("open-modal")), new("second", "Second", "Another option.")]
            });
            physical = new(true, () => true, () => keys, () => pad, () => mouse);
            if (ff7)
            {
                host = RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
                Set("sharedInput", keyboard);
                Set("acceptsInput", true);
            }
            else
            {
                host = RuntimeHelpers.GetUninitializedObject(typeof(RecreateGame));
                Set("keyboard", keyboard);
                Set("physicalInput", physical);
                Set("gameMenus", Menu);
                Set("session", GameSession.CreateColdProcess());
                Set("updateSave", new UpdateSaveHandoff(() => { }, _ => { }));
                Set("saveMenu", new PlayerSaveMenu(new PlayerSaveStore(Path.Combine(directory, "state.json"), Path.Combine(directory, "saves"))));
            }
        }

        internal void Sample(int milliseconds, int direction = 0, bool confirm = false, MouseState pointer = default, int horizontal = 0, int page = 0)
        {
            keys = controller ? default : new KeyboardState([.. direction == 0 ? Array.Empty<Keys>() : new[] { direction > 0 ? Keys.Down : Keys.Up }, .. horizontal == 0 ? Array.Empty<Keys>() : new[] { horizontal > 0 ? Keys.Right : Keys.Left }, .. page == 0 ? Array.Empty<Keys>() : new[] { page > 0 ? Keys.PageDown : Keys.PageUp }, .. confirm ? new[] { Keys.X } : Array.Empty<Keys>()]);
            pad = controller ? new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, [.. direction == 0 ? Array.Empty<Buttons>() : new[] { direction > 0 ? Buttons.DPadDown : Buttons.DPadUp }, .. horizontal == 0 ? Array.Empty<Buttons>() : new[] { horizontal > 0 ? Buttons.DPadRight : Buttons.DPadLeft }, .. page == 0 ? Array.Empty<Buttons>() : new[] { page > 0 ? Buttons.RightShoulder : Buttons.LeftShoulder }, .. confirm ? new[] { Buttons.A } : Array.Empty<Buttons>()]) : default;
            mouse = pointer;
            physical.BeginFrame();
            InputFrame input = keyboard.Read(keys, pad, true, TimeSpan.FromMilliseconds(milliseconds), mouse: mouse);
            UiView view = Menu.BuildView();
            Viewport viewport = new(0, 0, (int)view.DesignWidth, (int)view.DesignHeight);
            if (host is Ff7Scene ff7)
            {
                Set("semanticInput", input);
                Set("pointerState", mouse);
                Set("sliderInputFrame", ++frame);
                ff7.UpdateSharedMenuInput(Menu, keys, pad, ref pointerPressed, viewport);
            }
            else
            {
                Set("sliderInputFrame", ++frame);
                ((RecreateGame)host).UpdateGameUi(TimeSpan.Zero, input, viewport, true);
            }
        }

        private void Set(string name, object value)
        {
            host.GetType().GetField(name, Members)!.SetValue(host, value);
        }

        public void Dispose()
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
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
