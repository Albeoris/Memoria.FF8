using System.Reflection;
using System.Runtime.CompilerServices;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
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
        using GpuTestDevice graphics = new();
        using HostRoute route = new(graphics, ff7, controller);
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
        using GpuTestDevice graphics = new();
        using HostRoute route = new(graphics, ff7, controller);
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
        using GpuTestDevice graphics = new();
        using HostRoute route = new(graphics, ff7, controller);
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

    private sealed class HostRoute : IDisposable
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly string directory = Path.Combine(Path.GetTempPath(), "memoria-menu-owner-" + Guid.NewGuid().ToString("N"));
        private readonly GpuTestDevice graphics;
        private readonly bool controller;
        private readonly KeyboardInput keyboard = new();
        private readonly object host;
        private readonly MethodInfo dispatch;
        private readonly HostPhysicalInput physical;
        private KeyboardState keys;
        private GamePadState pad;
        private MouseState mouse;
        private long frame;
        private bool pointerPressed;

        internal MenuController Menu { get; }

        internal HostRoute(GpuTestDevice graphics, bool ff7, bool controller)
        {
            this.graphics = graphics;
            this.controller = controller;
            MenuData data = new();
            data.Characters.Add(new() { Id = "character-0", NativeId = 0, Name = "First", InParty = true, CurrentHp = 100, MaximumHp = 100 });
            data.Characters.Add(new() { Id = "character-1", NativeId = 1, Name = "Second", InParty = true, CurrentHp = 100, MaximumHp = 100 });
            data.Items.Add(new() { Id = "potion", Name = "Potion", Quantity = 6, NativeFieldUseSupported = true });
            data.Items.Add(new() { Id = "antidote", Name = "Antidote", Quantity = 6, NativeFieldUseSupported = true });
            data.SupportedActions.Add("open-modal");
            MenuController? menu = null;
            Menu = menu = new(() => data, action =>
            {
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
                Set("device", graphics.Device);
                dispatch = typeof(Ff7Scene).GetMethod("UpdateSharedMenuInput", Members)!;
            }
            else
            {
                host = RuntimeHelpers.GetUninitializedObject(typeof(RecreateGame));
                FieldInfo serviceField = Assert.Single(typeof(Game).GetFields(Members), field => field.FieldType == typeof(IGraphicsDeviceService));
                serviceField.SetValue(host, graphics.GraphicsService);
                Set("keyboard", keyboard);
                Set("physicalInput", physical);
                Set("gameMenus", Menu);
                Set("session", GameSession.CreateColdProcess());
                Set("updateSave", new UpdateSaveHandoff(() => { }, _ => { }));
                Set("saveMenu", new PlayerSaveMenu(new PlayerSaveStore(Path.Combine(directory, "state.json"), Path.Combine(directory, "saves"))));
                dispatch = typeof(RecreateGame).GetMethod("UpdateGameUi", Members)!;
                Assert.Same(graphics.Device, ((Game)host).GraphicsDevice);
            }
        }

        internal void Sample(int milliseconds, int direction = 0, bool confirm = false, MouseState pointer = default)
        {
            keys = controller ? default : new KeyboardState([.. direction == 0 ? Array.Empty<Keys>() : new[] { direction > 0 ? Keys.Down : Keys.Up }, .. confirm ? new[] { Keys.X } : Array.Empty<Keys>()]);
            pad = controller ? new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, [.. direction == 0 ? Array.Empty<Buttons>() : new[] { direction > 0 ? Buttons.DPadDown : Buttons.DPadUp }, .. confirm ? new[] { Buttons.A } : Array.Empty<Buttons>()]) : default;
            mouse = pointer;
            physical.BeginFrame();
            InputFrame input = keyboard.Read(keys, pad, true, TimeSpan.FromMilliseconds(milliseconds));
            UiView view = Menu.BuildView();
            graphics.Device.Viewport = new(0, 0, (int)view.DesignWidth, (int)view.DesignHeight);
            if (host is Ff7Scene)
            {
                Set("semanticInput", input);
                Set("pointerState", mouse);
                Set("sliderInputFrame", ++frame);
                object?[] arguments = [Menu, keys, pad, pointerPressed];
                dispatch.Invoke(host, arguments);
                pointerPressed = (bool)arguments[3]!;
            }
            else
            {
                Set("sliderInputFrame", ++frame);
                dispatch.Invoke(host, [TimeSpan.Zero, input, true]);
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
