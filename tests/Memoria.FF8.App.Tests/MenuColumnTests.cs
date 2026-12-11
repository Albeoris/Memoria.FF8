using System.Collections.Immutable;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class MenuColumnTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData("item", false, false, MenuPresentation.Classic)]
    [InlineData("item", false, true, MenuPresentation.Vector)]
    [InlineData("item", true, false, MenuPresentation.Vector)]
    [InlineData("item", true, true, MenuPresentation.Classic)]
    [InlineData("magic", false, false, MenuPresentation.Vector)]
    [InlineData("magic", false, true, MenuPresentation.Classic)]
    [InlineData("magic", true, false, MenuPresentation.Classic)]
    [InlineData("magic", true, true, MenuPresentation.Vector)]
    public void InventoryHeaderDirectionsAndConfirmUseTheFocusedList(string root, bool child, bool pad, MenuPresentation presentation)
    {
        MenuData data = MagicData(shared: false, finite: false, stock: 6, uses: 1, bound: false);
        data.Items.Add(new() { Id = "potion", Name = "Potion", Quantity = 6, NativeFieldUseSupported = true });
        data.Items.Add(new() { Id = "antidote", Name = "Antidote", Quantity = 6, NativeFieldUseSupported = true });
        MenuController menu = new(() => data, _ => { }) { Presentation = presentation };
        menu.Open(root);
        if (child)
        {
            menu.Navigate(MenuInput.Confirm);
            menu.Navigate(MenuInput.Down);
            Assert.Equal(1, menu.SelectedIndex);
            menu.Navigate(MenuInput.Tab);
        }
        UiView view = menu.BuildView();
        UiList header = Assert.IsType<UiList>(view.FocusedElement);
        Assert.Equal(child ? "inventory-navigation" : "commands", header.Id);
        Assert.True(header.ShowSelection);
        int stockSelection = menu.SelectedIndex;
        if (child)
        {
            menu.Navigate(MenuInput.Down);
            Assert.Equal(stockSelection, menu.SelectedIndex);
            Assert.False(header.ShowSelection);
            menu.Navigate(MenuInput.Tab);
            Assert.Same(header, menu.BuildView().FocusedElement);
        }
        else
        {
            menu.Navigate(MenuInput.Up);
            Assert.Equal(header.Items.Count - 1, menu.SelectedIndex);
            menu.Navigate(MenuInput.Down);
            Assert.Equal(0, menu.SelectedIndex);
            header = Assert.IsType<UiList>(menu.BuildView().FocusedElement);
        }
        KeyboardInput keyboard = new();
        Microsoft.Xna.Framework.Input.GamePadState neutralPad = pad ? new Microsoft.Xna.Framework.Input.GamePadState(Microsoft.Xna.Framework.Vector2.Zero, Microsoft.Xna.Framework.Vector2.Zero, 0, 0, Microsoft.Xna.Framework.Input.Buttons.None) : default;
        keyboard.Read(default, neutralPad, true, TimeSpan.Zero);
        Memoria.FF8.Runtime.InputFrame direction = keyboard.Read(pad ? default : new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Right),
            pad ? new Microsoft.Xna.Framework.Input.GamePadState(Microsoft.Xna.Framework.Vector2.Zero, Microsoft.Xna.Framework.Vector2.Zero, 0, 0, Microsoft.Xna.Framework.Input.Buttons.DPadRight) : default, true, TimeSpan.FromMilliseconds(10));
        menu.NavigateHorizontal(direction, keyboard, 1);
        Assert.Equal(1, header.SelectedIndex);
        if (child)
        {
            Assert.Equal(stockSelection, menu.SelectedIndex);
            Assert.Same(header, menu.BuildView().FocusedElement);
        }
        else
        {
            Assert.Equal(1, menu.SelectedIndex);
        }
        keyboard.Read(default, neutralPad, true, TimeSpan.FromMilliseconds(20));
        Memoria.FF8.Runtime.InputFrame confirm = keyboard.Read(pad ? default : new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.X),
            pad ? new Microsoft.Xna.Framework.Input.GamePadState(Microsoft.Xna.Framework.Vector2.Zero, Microsoft.Xna.Framework.Vector2.Zero, 0, 0, Microsoft.Xna.Framework.Input.Buttons.A) : default, true, TimeSpan.FromMilliseconds(30));
        Assert.True(confirm.Confirm);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(root == "item" ? "item-rearrange" : "magic-stock", menu.ScreenId);
        Assert.Equal(new[] { 6, 6 }, data.Items.Select(item => item.Quantity));
        Assert.Equal(new[] { 6, 100 }, data.Magic.Select(magic => magic.Quantity));
    }

    public static IEnumerable<object[]> MagicCases()
    {
        foreach (bool shared in new[] { false, true })
        {
            foreach (bool finite in new[] { false, true })
            {
                foreach (int stock in new[] { 6, 100 })
                {
                    foreach (int uses in new[] { 1, 4 })
                    {
                        foreach (bool bound in new[] { false, true })
                        {
                            yield return [shared, finite, stock, uses, bound];
                        }
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData("item-use", "100%", MenuPresentation.Classic)]
    [InlineData("item-rearrange", "100%", MenuPresentation.Classic)]
    [InlineData("item-use", "150%", MenuPresentation.Vector)]
    [InlineData("item-rearrange", "150%", MenuPresentation.Vector)]
    [Trait("Category", "GameplayRegression")]
    public void ItemCommandsAndInventoryStayAlignedWhenEnteringASelection(string destination, string scale, MenuPresentation presentation)
    {
        MenuData data = new();
        data.Settings["Text scale"] = scale;
        data.Items.Add(new MenuItem { Id = "item-1", Name = "Potion", Quantity = 6, NativeFieldUseSupported = true, Icon = new UiImageSource(UiImageKind.Icon, 223) });
        MenuController menus = new(() => data) { Presentation = presentation };
        menus.Open("item");
        string[] labels = ["Use", "Rearrange", "Sort", "Potion", "6"];

        RecordingCanvas preview = new();
        UiView root = menus.BuildView();
        root.Draw(preview, menus.CreateTheme());
        if (destination == "item-rearrange")
        {
            menus.Navigate(MenuInput.Right);
        }
        menus.Navigate(MenuInput.Confirm);

        Assert.Equal(destination, menus.ScreenId);
        RecordingCanvas active = new();
        UiView selection = menus.BuildView();
        selection.Draw(active, menus.CreateTheme());
        Assert.Equal("commands", selection.FocusedElement?.Id);
        foreach (string label in labels)
        {
            TextDraw before = Assert.Single(preview.Texts, draw => draw.Text == label);
            TextDraw after = Assert.Single(active.Texts, draw => draw.Text == label);
            Assert.Equal(before.Bounds.X, after.Bounds.X, 3);
            Assert.Equal(before.Bounds.Y, after.Bounds.Y, 3);
        }
        Assert.Equal(Assert.Single(preview.ImageBounds), Assert.Single(active.ImageBounds));

        menus.Navigate(MenuInput.Cancel);
        Assert.Equal("item", menus.ScreenId);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(destination, menus.ScreenId);
        selection = menus.BuildView();
        string otherDestination = destination == "item-use" ? "item-rearrange" : "item-use";
        string otherCommand = otherDestination == "item-rearrange" ? "Rearrange" : "Use";
        ClickInventoryHeader(selection, otherCommand);
        Assert.Equal(otherDestination, menus.ScreenId);
    }

    [Theory]
    [InlineData(false, MenuPresentation.Classic, "100%")]
    [InlineData(true, MenuPresentation.Classic, "150%")]
    [InlineData(false, MenuPresentation.Vector, "150%")]
    [InlineData(true, MenuPresentation.Vector, "100%")]
    [Trait("Category", "GameplayRegression")]
    public void MagicStockAndHeaderKeepTheirGeometryThroughKeyboardAndPointerNavigation(bool shared, MenuPresentation presentation, string scale)
    {
        MenuData data = MagicData(shared, false, 6, 1, true);
        data.Settings["Text scale"] = scale;
        MenuController menus = new(() => data) { Presentation = presentation };
        menus.Open("magic");
        RecordingCanvas preview = Draw();
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-use", menus.ScreenId);
        AssertGeometry(preview, Draw());
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal("magic", menus.ScreenId);
        AssertGeometry(preview, Draw());
        menus.Navigate(MenuInput.Right);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-stock", menus.ScreenId);
        AssertGeometry(preview, Draw());
        UiView view = menus.BuildView();
        ClickInventoryHeader(view, "Use");
        Assert.Equal("magic-use", menus.ScreenId);
        AssertGeometry(preview, Draw());
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal("magic", menus.ScreenId);
        data.SupportedActions.Add("magic-native-sort");
        data.MagicSortChoices = [new MenuEntry("alphabetical", "Alphabetical", "Sort by name.")];
        menus.Open("magic");
        RecordingCanvas header = Draw();
        menus.SelectEntry("magic", "sort");
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-native-sort", menus.ScreenId);
        RecordingCanvas rearrangement = Draw();
        foreach (string label in new[] { "Use", "Stock", "Exchange", "Rearrange" })
        {
            Assert.Equal(Assert.Single(header.Texts, draw => draw.Text == label).Bounds, Assert.Single(rearrangement.Texts, draw => draw.Text == label).Bounds);
        }
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal("magic", menus.ScreenId);
        AssertGeometry(preview, Draw());

        RecordingCanvas Draw()
        {
            RecordingCanvas canvas = new();
            menus.BuildView().Draw(canvas, menus.CreateTheme());
            return canvas;
        }

        void AssertGeometry(RecordingCanvas before, RecordingCanvas after)
        {
            foreach (string label in new[] { "Use", "Stock", "Exchange", "Rearrange", "Fire", "Very long spell name", "6", "100" })
            {
                TextDraw first = Assert.Single(before.Texts, draw => draw.Text == label);
                TextDraw second = Assert.Single(after.Texts, draw => draw.Text == label);
                Assert.Equal(first.Bounds, second.Bounds);
            }
            Assert.Equal(before.ImageBounds, after.ImageBounds);
        }
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void MagicExchangeKeepsItsSourceStockGeometryWhileSelectingRecipientAndReturning(MenuPresentation presentation)
    {
        MenuData data = MagicData(false, false, 6, 1, false);
        MenuController menus = new(() => data) { Presentation = presentation };
        menus.Open("magic-exchange");
        RecordingCanvas before = Draw();
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-exchange-target", menus.ScreenId);
        AssertSourceGeometry(before, Draw());
        menus.Navigate(MenuInput.Down);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-exchange-quantity", menus.ScreenId);
        AssertSourceGeometry(before, Draw());
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal("magic-exchange-target", menus.ScreenId);
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal("magic-exchange", menus.ScreenId);
        AssertSourceGeometry(before, Draw());

        RecordingCanvas Draw()
        {
            RecordingCanvas canvas = new();
            menus.BuildView().Draw(canvas, menus.CreateTheme());
            return canvas;
        }

        static void AssertSourceGeometry(RecordingCanvas first, RecordingCanvas second)
        {
            foreach (string label in new[] { "Use", "Stock", "Exchange", "Rearrange", "Fire", "Very long spell name", "6", "100" })
            {
                TextDraw source = Assert.Single(first.Texts, draw => draw.Text == label);
                Assert.Contains(second.Texts, draw => draw.Text == label && draw.Bounds == source.Bounds);
            }
        }
    }

    [Theory]
    [InlineData("item-target", 960, 672, "100%")]
    [InlineData("magic-target", 1280, 720, "150%")]
    [InlineData("magic-exchange-target", 960, 672, "100%")]
    public void TargetStatusesUseBattleArtworkBelowNamesWithoutReplacingHp(string screen, int width, int height, string scale)
    {
        MenuData data = MagicData(false, false, 6, 1, false);
        data.Settings["Text scale"] = scale;
        data.Characters[0].SavedStatuses = 0x7f;
        data.Characters[0].Conditions.Add("Localized status text");
        MenuController menus = new(() => data);
        menus.Open(screen);
        UiView view = menus.BuildView();
        view.Resize(width, height);
        UiList list = Assert.Single(Descendants(view.Root).OfType<UiList>(), element => element.Id == "commands");
        RecordingCanvas canvas = new();
        list.Draw(canvas, new UiTheme());

        Assert.Equal("A", list.Items[0]);
        Assert.Equal(Enumerable.Range(272, 7), list.ItemIcons[0].Select(image => image.Id));
        Assert.Empty(list.ItemIcons[1]);
        Assert.DoesNotContain(canvas.Texts, draw => draw.Text.Contains("Localized status text"));
        Assert.Contains(canvas.Texts, draw => draw.Text == "HP 7 / 90");
        TextDraw name = Assert.Single(canvas.Texts, draw => draw.Text == "A");
        var icons = canvas.ImageBounds.Where(draw => draw.Source.Kind == UiImageKind.Icon).ToArray();
        Assert.Equal(7, icons.Length);
        Assert.All(icons, icon =>
        {
            Assert.True(icon.Bounds.Y >= name.Bounds.Bottom);
            Assert.True(icon.Bounds.Right <= name.Bounds.Right);
        });
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    [Trait("Category", "GameplayRegression")]
    public void InventoryHeaderPointerUsesNativeSortAndPreservesChildBackAndDisabledCommands(MenuPresentation presentation)
    {
        MenuData data = MagicData(shared: true, finite: false, stock: 6, uses: 1, bound: false);
        data.SupportedActions.Add("magic-native-sort");
        data.MagicSortChoices = [new("native-order", "Native order", "Choose the native order.", Action: new("magic-native-sort", Value: "native-order"))];
        List<MenuAction> actions = [];
        MenuController menu = new(() => data, actions.Add) { Presentation = presentation };
        menu.Open("magic");
        UiList root = Assert.Single(Descendants(menu.BuildView().Root).OfType<UiList>(), list => list.Id == "commands");
        Assert.True(root.ShowSelection);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-use", menu.ScreenId);
        UiView view = menu.BuildView();
        UiList header = Assert.Single(Descendants(view.Root).OfType<UiList>(), list => list.Id == "inventory-navigation");
        Assert.False(header.ShowSelection);
        Assert.Equal(root.Items, header.Items);
        Assert.Equal("commands", view.FocusedElement?.Id);
        ClickInventoryHeader(view, "Exchange");
        Assert.Equal("magic-use", menu.ScreenId);
        Assert.Empty(actions);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-target", menu.ScreenId);
        ClickInventoryHeader(menu.BuildView(), "Exchange");
        Assert.Equal("magic-target", menu.ScreenId);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("magic-use", menu.ScreenId);
        view = menu.BuildView();
        ClickInventoryHeader(view, "Rearrange");
        Assert.Equal("magic-native-sort", menu.ScreenId);
        Assert.Empty(actions);
        Assert.Equal("native-order", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-native-sort", Assert.Single(actions).Kind);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("magic", menu.ScreenId);
        Assert.Equal("sort", menu.SelectedEntry?.Id);

        data.Items.Add(new MenuItem { Id = "potion", Name = "Potion", Quantity = 6, NativeFieldUseSupported = true });
        data.SupportedActions.Add("item-sort");
        menu.Open("item");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("item-use", menu.ScreenId);
        ClickInventoryHeader(menu.BuildView(), "Sort");
        Assert.Equal("item-use", menu.ScreenId);
        Assert.Equal("item-sort", actions[1].Kind);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("item", menu.ScreenId);
        Assert.Equal("sort", menu.SelectedEntry?.Id);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void MagicAndMainCharacterFocusFramesCanBeRendered(MenuPresentation presentation)
    {
        MenuData data = new() { MainPartySlots = [0, 3, 255], Currency = 1200, SeeDRank = 1, Location = "Balamb Garden", PlayTime = TimeSpan.FromMinutes(42) };
        data.Characters.Add(new MenuCharacter { Id = "character-0", NativeId = 0, Name = "Squall", Level = 8, InParty = true, CurrentHp = 486, MaximumHp = 537, Experience = 7100, NextLevelExperience = 900, Portrait = new UiImageSource(UiImageKind.CharacterPortrait, 0), NativeFieldItemTargetAllowed = true });
        data.Characters.Add(new MenuCharacter { Id = "character-3", NativeId = 3, Name = "Quistis", Level = 9, InParty = true, CurrentHp = 552, MaximumHp = 610, Experience = 8400, NextLevelExperience = 600, Portrait = new UiImageSource(UiImageKind.CharacterPortrait, 3), NativeFieldItemTargetAllowed = true });
        data.Magic.Add(new MenuMagic { Id = "squall-cure", CharacterId = "character-0", Name = "Cure", Quantity = 40, Description = "Restores HP." });
        data.Magic.Add(new MenuMagic { Id = "squall-fire", CharacterId = "character-0", Name = "Fire", Quantity = 20, Description = "Fire damage." });
        data.SupportedActions.Add("magic-use:squall-cure");
        MenuController menu = new(() => data, action =>
        {
            Assert.Equal(MenuController.PartyReorderAction, action.Kind);
            int source = int.Parse(action.SubjectId, System.Globalization.CultureInfo.InvariantCulture);
            int target = int.Parse(action.TargetId, System.Globalization.CultureInfo.InvariantCulture);
            (data.MainPartySlots[source], data.MainPartySlots[target]) = (data.MainPartySlots[target], data.MainPartySlots[source]);
        }) { Presentation = presentation };
        menu.Open("magic");
        Capture("magic-root");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-use", menu.ScreenId);
        Capture("magic-stock-focus");
        Assert.Equal("commands", menu.BuildView().FocusedElement?.Id);
        menu.Open("main");
        menu.SelectEntry("main", "magic");
        RecordingCanvas beforeCharacterFocus = Capture("main-command-focus");
        Assert.Contains(Descendants(menu.BuildView().Root), element => element.Id == "party-reorder-slot-0");
        menu.Navigate(MenuInput.Confirm);
        Assert.True(menu.IsSelectingCharacter);
        Assert.Equal("main", menu.ScreenId);
        RecordingCanvas afterCharacterFocus = Capture("main-character-focus");
        Assert.NotEqual("commands", menu.BuildView().FocusedElement?.Id);
        UiRect beforeSquall = Assert.Single(beforeCharacterFocus.Texts, draw => draw.Text == "Squall").Bounds;
        UiRect afterSquall = Assert.Single(afterCharacterFocus.Texts, draw => draw.Text == "Squall").Bounds;
        Console.WriteLine($"{presentation} Squall name before character focus: {beforeSquall}; after: {afterSquall}");
        Assert.Equal(beforeSquall, afterSquall);
        Assert.Equal(beforeCharacterFocus.ImageBounds, afterCharacterFocus.ImageBounds);

        RecordingCanvas Capture(string name)
        {
            UiView view = menu.BuildView();
            RecordingCanvas recording = new();
            view.Draw(recording, menu.CreateTheme());
            Assert.Contains(recording.Images, image => image.Kind == UiImageKind.CharacterPortrait);
            if (Environment.GetEnvironmentVariable("MEMORIA_FF8_MENU_COLUMN_OUTPUT") is not { Length: > 0 } output)
            {
                return recording;
            }
            Assert.True(Directory.Exists(TestResources.GameDirectory), "Select installed resources to render native menu artwork.");
            Directory.CreateDirectory(output);
            using SkiaSharp.SKBitmap bitmap = new(960, 672);
            using (BattlePreviewCanvas canvas = new(bitmap, TestResources.GameDirectory))
            {
                view.Draw(canvas, menu.CreateTheme());
            }
            bitmap.SavePng(Path.Combine(output, $"menu-{presentation.ToString().ToLowerInvariant()}-{name}.png"));
            return recording;
        }
    }

    [Theory]
    [MemberData(nameof(MagicCases))]
    public void FieldMagicRowsKeepStockAndUsesAlongsideNamesAndOwners(bool shared, bool finite, int stock, int uses, bool bound)
    {
        foreach (string screen in new[] { "magic", "magic-use", "magic-stock", "magic-exchange" })
        {
            MenuData data = MagicData(shared, finite, stock, uses, bound);
            MenuController menus = new(() => data);
            menus.Open(screen);
            UiView view = menus.BuildView();
            UiList list = Assert.Single(Descendants(view.Root).OfType<UiList>(), element => screen is "magic" ? element.Id == "magic-preview-character-0" : element.Id == "commands");
            Assert.Equal(new[] { "Fire", "Very long spell name" }, list.Items);
            string[] counts = finite ? [$"{uses}/4  {stock}", $"{5 - uses}/4  {106 - stock}"] : [stock.ToString(), (106 - stock).ToString()];
            Assert.Equal(counts, list.SecondaryItems);
            Assert.Empty(list.Images);
            Assert.Equal(shared && bound ? data.Magic[0].OwnerIcon : null, list.TrailingImages[0]);
            Assert.Null(list.TrailingImages[1]);
            Assert.True(list.TrailingImagesBeforeSecondary);
            Assert.True(list.AutoSecondaryWidth);
            Assert.Equal(UiAlignment.End, list.SecondaryAlignment);
        }
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void MagicSortDrawsAndActivatesOrderChoices(MenuPresentation presentation)
    {
        MenuData data = MagicData(shared: false, finite: false, stock: 6, uses: 1, bound: false);
        data.MagicSortChoices =
        [
            new("0", "Attack first", "Sort by attack first.", Action: new("magic-native-sort", Value: "0")),
            new("1", "Restore first", "Sort by restoration first.", Action: new("magic-native-sort", Value: "1"))
        ];
        data.SupportedActions.Add("magic-native-sort");
        List<MenuAction> applied = [];
        MenuController menu = new(() => data, applied.Add) { Presentation = presentation };
        menu.Open("magic-native-sort");

        UiView view = menu.BuildView();
        UiList choices = Assert.Single(Descendants(view.Root).OfType<UiList>(), list => list.Id == "commands");
        Assert.Same(choices, view.FocusedElement);
        Assert.Equal(new[] { "Attack first", "Restore first" }, choices.Items);
        RecordingCanvas canvas = new();
        view.Draw(canvas, new UiTheme());
        Assert.Contains(canvas.Texts, draw => draw.Text == "Attack first" && draw.Bounds.X >= choices.Bounds.X);
        Assert.Contains(canvas.Texts, draw => draw.Text == "Restore first" && draw.Bounds.X >= choices.Bounds.X);

        menu.Navigate(MenuInput.Down);
        Assert.Equal("1", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("magic-native-sort", TargetId: "character-0", Value: "1"), Assert.Single(applied));

        view = menu.BuildView();
        choices = Assert.Single(Descendants(view.Root).OfType<UiList>(), list => list.Id == "commands");
        view.Pointer(choices.Bounds.X + choices.Bounds.Width / 2, choices.Bounds.Y + choices.RowHeight / 2, true);
        Assert.Equal(new MenuAction("magic-native-sort", TargetId: "character-0", Value: "0"), applied[1]);
        Assert.Equal("0", menu.SelectedEntry?.Id);
    }

    [Theory]
    [MemberData(nameof(MagicCases))]
    public void JunctionDockPairsEveryNameWithItsPlainStockInTheSameStyle(bool shared, bool finite, int stock, int uses, bool bound)
    {
        MenuData data = MagicData(shared, finite, stock, uses, bound);
        MenuController menu = new(() => data);
        menu.Open("junction-stock");
        menu.Execute(new("junction-ui", "slot-HP"));
        foreach (MenuMagic spell in data.Magic)
        {
            UiElement candidate = Descendants(menu.BuildView().Root).Single(element => element.Id == "candidate-" + spell.Id);
            UiLabel[] labels = Descendants(candidate).OfType<UiLabel>().ToArray();
            Assert.Equal(2, labels.Length);
            UiLabel name = Assert.Single(labels, label => label.Text == spell.Name);
            UiLabel quantity = Assert.Single(labels, label => label.Text == spell.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(name.FontSize, quantity.FontSize);
            Assert.Equal(name.Muted, quantity.Muted);
            Assert.Equal(name.Color, quantity.Color);
            Assert.Equal(name.Enabled, quantity.Enabled);
        }
        UiColumnPicker picker = Assert.Single(Descendants(menu.BuildView().Root).OfType<UiColumnPicker>());
        Assert.DoesNotContain(Descendants(picker).OfType<UiLabel>(), label => label.Text.Contains("Stock", StringComparison.Ordinal) || label.Text.Contains("Casts", StringComparison.Ordinal) || label.Text.Contains("Clear this slot", StringComparison.Ordinal));
        Assert.DoesNotContain(menu.Entries, entry => entry.Id is "candidate-previous" or "candidate-next");
        Assert.Contains(menu.Entries, entry => entry.Id == "candidate-none");
        Assert.Contains(menu.Entries, entry => entry.Id == "slot-HP");
        Assert.Equal("junction-dashboard", menu.ScreenId);
    }
    [Theory]
    [InlineData(960, 672, "100%", false)]
    [InlineData(960, 672, "100%", true)]
    [InlineData(1280, 720, "150%", false)]
    [InlineData(1280, 720, "150%", true)]
    public void FieldMagicGeometryKeepsNameStartsAndCountEdgesAlignedWithMissingOwner(int width, int height, string scale, bool infinite)
    {
        MenuData data = MagicData(true, infinite, 6, 1, true);
        data.Settings["Text scale"] = scale;
        MenuController menus = new(() => data);
        menus.Open("magic-stock");
        UiView view = menus.BuildView();
        view.Resize(width, height);
        UiList list = Assert.Single(Descendants(view.Root).OfType<UiList>(), element => element.Id == "commands");
        RecordingCanvas canvas = new();
        list.Draw(canvas, new UiTheme());
        AssertAligned(canvas, "Fire", "Very long spell name", infinite ? "1/4  6" : "6", infinite ? "4/4  100" : "100");
        Assert.Single(canvas.Images);
    }

    [Theory]
    [InlineData("magic-target")]
    [InlineData("magic-exchange-target")]
    [InlineData("item-target")]
    public void TargetNamesAndHpHaveSeparateColumns(string screen)
    {
        MenuData data = MagicData(false, false, 6, 1, false);
        MenuController menus = new(() => data);
        menus.Open(screen);
        UiList list = Assert.Single(Descendants(menus.BuildView().Root).OfType<UiList>(), element => element.Id == "commands");
        Assert.Equal(new[] { "A", "Long recipient name" }, list.Items);
        Assert.Equal(new[] { "HP 7 / 90", "HP 100 / 1000" }, list.SecondaryItems);
        Assert.True(list.AutoSecondaryWidth);
        Assert.Equal(UiAlignment.End, list.SecondaryAlignment);
    }

    [Theory]
    [InlineData(960, 672, 1f)]
    [InlineData(1280, 720, 1.5f)]
    public void BattleMagicNamesAndFiniteStockUseAlignedColumns(int width, int height, float scale)
    {
        BattleSession battle = new(new BattleDefinition
        {
            Combatants =
            [
                new() { Id = "caster", Name = "Caster", IsPlayer = true, MaximumHp = 100, CurrentHp = 100, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Magic], MagicStocks = [new(1, 6), new(2, 100)] },
                new() { Id = "target", Name = "Target", MaximumHp = 100, CurrentHp = 100 }
            ],
            ActionDefinitions =
            [
                BattleHudTestPresentation.Magic(1, "Fire"),
                BattleHudTestPresentation.Magic(2, "Very long spell name")
            ]
        }, BattleAtbMode.TurnBased);
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible) { TextScale = scale };
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.SelectingAction);
        Assert.Equal(new[] { "Fire", "Very long spell name" }, hud.ChoiceLabels);
        UiView view = hud.BuildView();
        view.Resize(width, height);
        RecordingCanvas canvas = new();
        view.Draw(canvas, new UiTheme());
        AssertAligned(canvas, "Fire", "Very long spell name", "6", "100");
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void InfiniteBattleRowsShowOnlyRatiosAndSharedJunctionOwner(bool shared, bool bound, bool exhausted)
    {
        NativeCharacterVitals vitals = BattleVitals();
        vitals = vitals.ChangeMagicStock(3, 1, 100, MagicOperationReason.ScriptReward, out _);
        vitals = vitals.ChangeMagicStock(3, 2, 6, MagicOperationReason.ScriptReward, out _);
        if (bound)
        {
            vitals = MagicJunctionPolicy.Assign(vitals, 3, 0, 1);
        }
        vitals = MagicModeCoordinator.Preview(vitals, new GameplayPreferences { SharedMagicStock = shared, InfiniteMagic = true }).Vitals;
        BattleSession battle = new(new BattleDefinition
        {
            MagicVitals = vitals,
            Combatants =
            [
                new() { Id = "caster", Name = "Caster", IsPlayer = true, ModelId = 3, MagicRecordId = 3, MaximumHp = 100, CurrentHp = 100, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Magic] },
                new() { Id = "target", Name = "Target", MaximumHp = 100, CurrentHp = 100 }
            ],
            ActionDefinitions =
            [
                BattleHudTestPresentation.Magic(1, "Fire"),
                BattleHudTestPresentation.Magic(2, "Very long spell name")
            ]
        }, BattleAtbMode.TurnBased);
        if (exhausted)
        {
            BattleSnapshot snapshot = battle.Capture();
            NativeCharacterVitals spent = snapshot.MagicVitals!.DeepCopy();
            spent.MagicSystem.SharedBattleMasks[1] = 15;
            spent.MagicSystem.PersonalBattleMasks[3][1] = 15;
            battle = BattleSession.Restore(snapshot with { MagicVitals = spent });
        }
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.SelectingAction);
        Assert.Equal(new[] { "Fire", "Very long spell name" }, hud.ChoiceLabels);
        RecordingCanvas canvas = new();
        UiTheme theme = new();
        hud.BuildView().Draw(canvas, theme);
        string ratio = (exhausted ? 0 : bound ? 4 : 1) + "/" + (bound ? 4 : 1);
        TextDraw name = Assert.Single(canvas.Texts, draw => draw.Text == "Fire");
        TextDraw value = Assert.Single(canvas.Texts, draw => draw.Text == ratio && draw.Bounds.Y == name.Bounds.Y);
        Assert.Equal(exhausted ? theme.Muted : theme.Foreground, name.Color);
        Assert.Equal(exhausted ? theme.Muted : theme.Foreground, value.Color);
        float otherSpellRow = Assert.Single(canvas.Texts, draw => draw.Text == "Very long spell name").Bounds.Y;
        Assert.DoesNotContain(canvas.Texts, draw => (draw.Bounds.Y == name.Bounds.Y || draw.Bounds.Y == otherSpellRow) && draw.Text is "100" or "6");
        Assert.DoesNotContain(canvas.Texts, draw => draw.Text.Contains("Battle ", StringComparison.Ordinal));
        Assert.Equal(shared && bound ? 1 : 0, canvas.Images.Count(image => image.Kind == UiImageKind.CharacterPortrait && image.Id == 3));
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_MENU_COLUMN_OUTPUT") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            using SkiaSharp.SKBitmap bitmap = new(960, 672);
            using (BattlePreviewCanvas preview = new(bitmap, TestResources.GameDirectory))
            {
                hud.BuildView().Draw(preview, theme);
            }
            bitmap.SavePng(Path.Combine(output, $"magic-shared-{shared}-bound-{bound}-exhausted-{exhausted}.png"));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BattleMagicHidesOtherSharedJunctionOwnersButKeepsAccessibleStock(bool shared, bool infinite)
    {
        NativeCharacterVitals vitals = BattleVitals();
        vitals = vitals.ChangeMagicStock(3, 1, 100, MagicOperationReason.ScriptReward, out _);
        vitals = vitals.ChangeMagicStock(3, 2, 6, MagicOperationReason.ScriptReward, out _);
        vitals = vitals.ChangeMagicStock(3, 3, 6, MagicOperationReason.ScriptReward, out _);
        vitals = vitals.ChangeMagicStock(0, 2, 6, MagicOperationReason.ScriptReward, out _);
        vitals = MagicJunctionPolicy.Assign(vitals, 3, 0, 1);
        vitals = MagicJunctionPolicy.Assign(vitals, 0, 0, 2);
        vitals = MagicModeCoordinator.Preview(vitals, new GameplayPreferences { SharedMagicStock = shared, InfiniteMagic = infinite }).Vitals;
        BattleSession battle = new(new BattleDefinition
        {
            MagicVitals = vitals,
            Combatants =
            [
                new() { Id = "quistis", Name = "Quistis", IsPlayer = true, ModelId = 3, MagicRecordId = 3, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Magic] },
                new() { Id = "target", Name = "Target" }
            ],
            ActionDefinitions =
            [
                BattleHudTestPresentation.Magic(1, "Own magic"),
                BattleHudTestPresentation.Magic(2, "Squall magic"),
                BattleHudTestPresentation.Magic(3, "Unbound magic")
            ]
        }, BattleAtbMode.TurnBased);
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.Navigate(MenuInput.Confirm);

        Assert.True(hud.SelectingAction);
        Assert.Equal(shared ? new[] { 1, 3 } : new[] { 1, 2, 3 }, hud.ActionChoices.Select(action => action.Id));
        Assert.Equal(shared ? (int?)0 : null, battle.GetMagicJunctionOwner("quistis", 2));
        RecordingCanvas canvas = new();
        hud.BuildView().Draw(canvas, new UiTheme());
        Assert.Equal(!shared, canvas.Texts.Any(draw => draw.Text == "Squall magic"));
        Assert.DoesNotContain(canvas.Texts, draw => draw.Text == "0/0");
    }

    private static NativeCharacterVitals BattleVitals()
    {
        NativeStatCurve curve = new(1, 0, 1, 10, 10);
        NativeStatModifier modifier = new(0, 0, 0);
        return new()
        {
            Version = 1,
            Rule = NativeCharacterVitals.InitializationRule,
            InitOutSha256 = new string('0', 64),
            KernelSha256 = new string('0', 64),
            Records = Enumerable.Range(0, 8).Select(id => new NativeCharacterVital((byte)id, new NativeHpWord(10, 10), 0, new NativeCharacterJunction((ushort)(1 << id), 0, 0, new byte[20]), 0, 0, 0, new byte[6], Enumerable.Repeat(new NativeMagicStock(0, 0), 32).ToArray(), 1, 0)).ToArray(),
            CombatParty = [3, 255, 255],
            DreamEnabled = false,
            GuardianForces = Enumerable.Range(0, 16).Select(_ => new NativeGuardianForceVital(0, 1, 10, new NativeGuardianForceLearnedBank(0x3FFFF, 0), 10, new byte[21].ToImmutableArray(), 0, 0)).ToArray(),
            Definitions = new NativeStatDefinitions(Enumerable.Repeat(curve, 11).ToImmutableArray(), Enumerable.Repeat((byte)1, 57).ToImmutableArray(), Enumerable.Repeat(modifier, 19).ToImmutableArray(), Enumerable.Repeat(curve, 16).ToImmutableArray(), Enumerable.Repeat(modifier, 9).ToImmutableArray()),
            MenuDefinitions = new NativeGuardianForceMenuDefinitions(Enumerable.Range(0, 16).Select(_ => Enumerable.Repeat(new NativeGuardianForceLearningRule(0, 255, 0), 21).ToImmutableArray()).ToImmutableArray(), new byte[116].ToImmutableArray(), new byte[19].ToImmutableArray(), new byte[5].ToImmutableArray()),
            DreamWeapons = new byte[3],
            JunctionPartyBackup = new byte[6]
        };
    }

    private static MenuData MagicData(bool shared, bool finite, int stock, int uses, bool bound)
    {
        MenuData data = new() { SharedMagicStock = shared };
        MenuCharacter first = new() { Id = "character-0", NativeId = 0, Name = "A", InParty = true, CurrentHp = 7, MaximumHp = 90, NativeFieldItemTargetAllowed = true };
        first.AvailableJunctionSlots.Add("HP");
        data.Characters.Add(first);
        data.Characters.Add(new MenuCharacter { Id = "character-1", NativeId = 1, Name = "Long recipient name", InParty = true, CurrentHp = 100, MaximumHp = 1000, NativeFieldItemTargetAllowed = true });
        data.Magic.Add(new MenuMagic { Id = "magic-0-1", CharacterId = first.Id, Name = "Fire", Quantity = stock, RemainingUses = finite ? uses : null, Capacity = finite ? 4 : null, JunctionAvailable = !bound, Owner = bound ? "Owner" : "", Availability = bound ? "Bound" : "Available", Caster = "Caster", OwnerIcon = bound ? new UiImageSource(UiImageKind.CharacterPortrait, 0) : null, Icon = new UiImageSource(UiImageKind.Icon, 1) });
        data.Magic.Add(new MenuMagic { Id = "magic-0-2", CharacterId = first.Id, Name = "Very long spell name", Quantity = 106 - stock, RemainingUses = finite ? 5 - uses : null, Capacity = finite ? 4 : null });
        data.SupportedActions.Add("magic-use");
        return data;
    }

    private static void AssertAligned(RecordingCanvas canvas, string firstName, string secondName, string firstCount, string secondCount)
    {
        TextDraw first = Assert.Single(canvas.Texts, draw => draw.Text == firstName);
        TextDraw second = Assert.Single(canvas.Texts, draw => draw.Text == secondName);
        TextDraw firstValue = Assert.Single(canvas.Texts, draw => draw.Text == firstCount && draw.Bounds.Y == first.Bounds.Y);
        TextDraw secondValue = Assert.Single(canvas.Texts, draw => draw.Text == secondCount && draw.Bounds.Y == second.Bounds.Y);
        Assert.Equal(first.Bounds.X, second.Bounds.X, 3);
        Assert.Equal(firstValue.GlyphRight, secondValue.GlyphRight, 3);
        Assert.True(first.Bounds.Right <= firstValue.Bounds.X);
        Assert.True(second.Bounds.Right <= secondValue.Bounds.X);
    }

    private static void ClickInventoryHeader(UiView view, string text)
    {
        UiList strip = Assert.Single(Descendants(view.Root).OfType<UiList>(), list => list.Id == "inventory-navigation");
        int index = strip.Items.IndexOf(text);
        Assert.True(index >= 0);
        float width = strip.Bounds.Width / strip.Items.Count;
        view.Pointer(strip.Bounds.X + width * (index + 0.5f), strip.Bounds.Y + strip.Bounds.Height / 2, true);
    }

    private static IEnumerable<UiElement> Descendants(UiElement root)
    {
        yield return root;
        foreach (UiElement child in root.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private sealed record TextDraw(string Text, UiRect Bounds, float GlyphRight, UiColor Color);

    private sealed class RecordingCanvas : IUiCanvas
    {
        public List<TextDraw> Texts { get; } = [];
        public List<UiImageSource> Images { get; } = [];
        public List<(UiImageSource Source, UiRect Bounds)> ImageBounds { get; } = [];
        private readonly Stack<UiRect> clips = new();

        public UiSize MeasureText(string text, float fontSize, float maximumWidth)
        {
            return new UiSize(Math.Min(maximumWidth, text.Length * fontSize * 0.4f), fontSize);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color)
        {
            UiRect visible = clips.Count > 0 ? bounds.Intersect(clips.Peek()) : bounds;
            Texts.Add(new(text, visible, bounds.X + MeasureText(text, fontSize, bounds.Width).Width, color));
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment)
        {
            Text(text, fontSize, bounds, color);
        }

        public void Image(UiImageSource source, UiRect bounds)
        {
            Images.Add(source);
            ImageBounds.Add((source, bounds));
        }

        public void Fill(UiRect bounds, UiColor color)
        {
        }

        public void MenuPointer(UiRect bounds)
        {
        }

        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
        {
        }

        public void PushClip(UiRect bounds)
        {
            clips.Push(clips.Count > 0 ? bounds.Intersect(clips.Peek()) : bounds);
        }

        public void PopClip()
        {
            clips.Pop();
        }
    }
}
