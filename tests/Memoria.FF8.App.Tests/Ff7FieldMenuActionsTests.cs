using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7FieldMenuActionsTests
{
    [Theory]
    [InlineData(MenuPresentation.Classic, 960, 720)]
    [InlineData(MenuPresentation.Vector, 1280, 720)]
    public void StatusUsesResidentAndGuestVitalsFromTheMenuProjection(MenuPresentation presentation, int width, int height)
    {
        MenuData data = new();
        MenuCharacter resident = new() { Id = "ff7-character/0", Name = "Cloud", InParty = true, Level = 7, CurrentHp = 98, MaximumHp = 384, Experience = 800 };
        resident.Stats["MP"] = 10;
        resident.Stats["Max MP"] = 32;
        data.Characters.Add(resident);
        data.Characters.Add(new() { Id = "ff7-character/1", Name = "Squall", InParty = true, Level = 9, CurrentHp = 325, MaximumHp = 325, Experience = 1650 });
        data.Characters.Add(new() { Id = "ff7-character/2", Name = "Tifa" });
        MenuController menu = new(() => data) { Presentation = presentation };
        bool sheetAvailable = true;
        Ff7Scene.RegisterStatusMenu(menu, member => !sheetAvailable ? null : new Ff7CharacterSheet(member,
        [
            new("attributes", "Attributes", [new("str", "Strength", member == resident ? "18" : "34")]),
            new("combat", "Combat", member == resident ? [new("attack", "Attack", "35")] : [new("hit", "Hit %", "255")]),
            new("equipment", "Equipment", [new("weapon", "Weapon", member == resident ? "Buster Sword" : "Revolver")])
        ]));
        menu.Open("ff7-status");

        Assert.Equal(new[] { "Cloud   Lv 7", "Squall   Lv 9" }, menu.Entries.Select(entry => entry.Label));
        Assert.Equal(new[] { "HP 98/384", "MP 10/32", "EXP 800" }, menu.CurrentScreen.Details(menu));
        UiView view = menu.BuildView();
        view.Resize(width, height);
        view.ToDesignPoint(0, 0);
        UiElement[] elements = MenuElements(view.Root).ToArray();
        UiLabel[] residentLabels = elements.OfType<UiLabel>().ToArray();
        UiLabel attack = Assert.Single(residentLabels, label => label.Text == "Attack");
        UiLabel attributes = Assert.Single(residentLabels, label => label.Text == "Attributes");
        UiLabel combat = Assert.Single(residentLabels, label => label.Text == "Combat");
        UiScrollPanel scroll = Assert.Single(elements.OfType<UiScrollPanel>(), pane => pane.Id == "ff7-sheet-scroll");
        UiElement page = Assert.Single(elements, element => element.Id == "ff7-character-sheet");
        Assert.True(scroll.Bounds.Right >= page.Bounds.X + 0.9f * page.Bounds.Width);
        Assert.True(attributes.Bounds.Right <= combat.Bounds.X);
        Assert.True(scroll.Bounds.Contains(attack.Bounds.X, attack.Bounds.Y));
        Assert.Contains(residentLabels, label => label.Text == "35");
        Assert.Contains(residentLabels, label => label.Text == "Buster Sword");
        menu.SelectEntry("ff7-status", "ff7-character/1");
        Assert.Equal(new[] { "HP 325/325", "EXP 1650" }, menu.CurrentScreen.Details(menu));
        string[] guestText = MenuLabels(menu);
        Assert.Contains("Hit %", guestText);
        Assert.Contains("Revolver", guestText);
        Assert.DoesNotContain("Buster Sword", guestText);
        Assert.DoesNotContain(guestText, text => text.Contains("MP ", StringComparison.Ordinal));

        resident.MaximumHp = null;
        resident.Stats.Remove("Max MP");
        menu.SelectEntry("ff7-status", "ff7-character/0");
        Assert.Equal(new[] { "HP 98", "MP 10", "EXP 800" }, menu.CurrentScreen.Details(menu));

        menu.ConnectLocalizationText((key, original) => key switch
        {
            "ff7.sheet.level" => "Niv. {0}",
            "ff7.sheet.hp" => "PV {0}",
            "ff7.sheet.mp" => "PM {0}",
            _ => original
        }, () => "fr");
        Assert.StartsWith("Cloud   Niv. 7", menu.Entries[0].Label);
        Assert.Equal(new[] { "PV 98", "PM 10", "EXP 800" }, menu.CurrentScreen.Details(menu));
        Assert.Contains(MenuLabels(menu), text => text.Contains("PV 98   ·   PM 10", StringComparison.Ordinal));

        sheetAvailable = false;
        menu.InvalidateLiveData();
        Assert.Contains(menu.SystemText("status.stats.unavailable", "Character stats unavailable."), MenuLabels(menu));
        Assert.DoesNotContain("Buster Sword", MenuLabels(menu));
    }

    [Fact]
    public void EquipmentComparisonMatchesSectionsByIdAndRetainsNotesFromBothItems()
    {
        MenuCharacter character = new() { Id = "ff7-character/0", Name = "Cloud" };
        Ff7CharacterSheet before = new(character, [new("a", "Stats", [new("attack", "Attack", "10")]), new("b", "Stats", [new("defense", "Defense", "40")])])
        {
            Notes = ["Old item effect", "Shared item effect"]
        };
        Ff7CharacterSheet after = new(character, [new("a", "Stats", [new("attack", "Attack", "11")]), new("b", "Stats", [new("defense", "Defense", "50")])])
        {
            Notes = ["New item effect", "Shared item effect"]
        };
        MenuController menu = new();
        menu.Register(new() { Id = "ff7-equip-choice", Title = "Equip", Help = "", BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7CharacterSheet(before, comparison: true, preview: after)) });
        menu.Open("ff7-equip-choice");

        string[] labels = MenuLabels(menu);
        Assert.Contains("Attack", labels);
        Assert.Contains("Defense", labels);
        Assert.Contains("40", labels);
        Assert.Contains("50", labels);
        Assert.Contains("Old item effect", labels);
        Assert.Contains("New item effect", labels);
        Assert.Single(labels, label => label == "Shared item effect");
    }

    [Fact]
    public void StandaloneFieldMenuShowsOnlyFf7ModsUntilGuestsJoinTheSession()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets assets = new(ff8Root!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        CombinedSessionSave standalone = new() { ActiveGame = SessionGame.Ff7, Ff7 = initial with { Progress = initial.Progress with { Party = [0, 255, 255] } } };
        CombinedSessionSave both = CrossoverSaveAdapter.WithFf8(standalone, GameplaySaveSessionLoaderTests.Document(assets, false));
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        ModCatalogUiTests.Library library = new();
        RemoteModEntry ff8 = library.View.Catalog.Entries[0] with { Name = "Eight" };
        RemoteModEntry ff7 = ff8 with { Name = "Seven", SourceId = SeventhHeavenCatalog.SourceId };
        ModLibraryJob seven = new(Guid.NewGuid(), ff7, "Paused", 0, null, 0, null, null, false, false, false, false, false);
        ModLibraryJob eight = seven with { Id = Guid.NewGuid(), Entry = ff8 };
        library.Publish(entries: [ff7, ff8], jobs: [seven, eight]);
        DirectoryInfo directory = Directory.CreateTempSubdirectory("ff7-mod-library-");
        try
        {
            using ModRuntime mods = new(directory.FullName, watch: false);
            CheckMenu(standalone, false);
            CheckMenu(both, false);
            CheckMenu(both with { Mappings = [new(SessionGame.Ff7, 1, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)] }, true);
            CheckMenu(both with { Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)], MixedCombat = new(0) }, true);
            Assert.Empty(library.Commands);

            void CheckMenu(CombinedSessionSave source, bool withGuests)
            {
                using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
                scene.ResolveMenuModServices = () => new(mods, library, "en");
                MenuController menu = Ff7ProfileTestResources.OpenFieldMenu(scene, batch, ff8Root!, source);
                menu.SelectEntry("main", "mods");
                menu.Navigate(MenuInput.Confirm);
                Assert.Equal("ff7-enemy-integration", menu.ScreenId);
                menu.SelectEntry("ff7-enemy-integration", "packages");
                menu.Navigate(MenuInput.Confirm);
                Assert.Equal("mods", menu.ScreenId);
                Assert.DoesNotContain(menu.Entries, entry => entry.Id == "create-tab");
                menu.Navigate(MenuInput.PageRight);
                Assert.Equal("mods-catalog", menu.ScreenId);
                Assert.Contains(menu.Entries, row => row.Id == ff7.SourceId + ":" + ff7.Id);
                Assert.Equal(withGuests, menu.Entries.Any(row => row.Id == ff8.SourceId + ":" + ff8.Id));
                menu.Navigate(MenuInput.PageRight);
                Assert.Equal("mods-downloads", menu.ScreenId);
                Assert.Contains(menu.Entries, row => row.Id == seven.Id.ToString());
                Assert.Equal(withGuests, menu.Entries.Any(row => row.Id == eight.Id.ToString()));
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void ScriptedReformMenuSwapsAnUnlockedSlotAndCompletesItsRequest()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave source = original.Capture();
        Ff7Progress progress = source.Progress with { Party = [0, 1, 2], AvailableCharacters = 15, LockedCharacters = 1 };
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException("The Reform fixture has no movie."), audioEnabled: false);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        scene.Continue(new() { ActiveGame = SessionGame.Ff7, Ff7 = source with { Progress = progress } });
        Ff7Session session = scene.Session!;
        FieldHostRequest request = new(1L << 40, session.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(7, 0));
        Assert.False(session.Host.Execute(request).Completed);
        scene.Update(new GameTime(), default);
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Assert.False(session.CompleteStoryPartyMenu(request.Id, [1, 0, 2]));
        CheckPointerInput(scene, menu, device.Device.Viewport);
        CheckModSearchInput(scene, menu);
        Choose("ff7-story-party", "slot-1");
        Choose("ff7-story-party-reserve", "ff7-character/3");
        Choose("ff7-story-party", "confirm");
        Assert.Null(scene.ActivePlayerMenu);
        Assert.Equal(new[] { 0, 3, 2 }, session.Progress.Party);
        Assert.Equal(new[] { 0, 2, 3 }, Enumerable.Range(9, 3).Select(address => (int)session.Machine.Variables.ReadByte(FieldBank.Persistent1Byte, (byte)address)).Order());
        Assert.True(session.Host.Process.Menu!.Completed);
        Assert.False(session.CompleteStoryPartyMenu(request.Id, [0, 1, 2]));

        void Choose(string screen, string entry)
        {
            menu.SelectEntry(screen, entry);
            scene.Update(new GameTime(), default);
            scene.Update(new GameTime(), new KeyboardState(Keys.X));
            Assert.Null(scene.Error);
        }
    }

    private static void CheckPointerInput(Ff7Scene scene, MenuController menu, Viewport viewport)
    {
        PointerProbe probe = new() { Focusable = true, Width = 100, Height = 100 };
        menu.Register(new() { Id = "pointer-test", Title = "Pointer", Help = "", BuildContent = (_, panel) => panel.Children.Add(probe) });
        menu.Push("pointer-test");
        UiView view = menu.BuildView();
        view.Resize(viewport.Width, viewport.Height);
        (float originX, float originY) = view.ToDesignPoint(0, 0);
        float designUnitsPerPixel = (view.ToDesignPoint(100, 0).X - originX) / 100;
        int x = (int)Math.Round((probe.Bounds.X + 50 - originX) / designUnitsPerPixel);
        int y = (int)Math.Round((probe.Bounds.Y + 50 - originY) / designUnitsPerPixel);

        PointAtProbe(ButtonState.Released);
        Assert.Equal(1, probe.Hovers);
        Assert.Equal(0, probe.Presses);
        PointAtProbe(ButtonState.Pressed, inputActive: false);
        PointAtProbe(ButtonState.Pressed);
        Assert.Equal(0, probe.Presses);
        PointAtProbe(ButtonState.Released);
        PointAtProbe(ButtonState.Pressed);
        PointAtProbe(ButtonState.Pressed);
        Assert.Equal(1, probe.Presses);
        PointAtProbe(ButtonState.Released);
        PointAtProbe(ButtonState.Pressed);
        Assert.Equal(2, probe.Presses);
        PointAtProbe(ButtonState.Released);
        menu.Back();

        void PointAtProbe(ButtonState left, bool inputActive = true)
        {
            MouseState mouse = new(x, y, 0, left, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
            scene.Update(new GameTime(), default, mouse: mouse, inputActive: inputActive);
            Assert.Null(scene.Error);
        }
    }

    private static void CheckModSearchInput(Ff7Scene scene, MenuController menu)
    {
        string directory = Path.Combine(Path.GetTempPath(), "ff7-mod-search-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using ModRuntime mods = new(directory, watch: false);
            menu.ConnectMods(mods);
            menu.Push("mods");
            menu.Push("mods-search");

            Press(Keys.X);
            Assert.Equal("mods-search", menu.ScreenId);
            Assert.True(scene.EnterText('X', Keys.X));
            Assert.True(scene.EnterText('V', Keys.V));
            Assert.Contains("XV│", menu.CurrentScreen.Details(menu)[0]);
            Assert.False(scene.EnterText('\b', Keys.Back));
            Press(Keys.Back);
            Assert.Contains("X│", menu.CurrentScreen.Details(menu)[0]);

            Press(Keys.Enter);
            Assert.Equal("mods", menu.ScreenId);
            scene.Update(new GameTime(), new KeyboardState(Keys.Enter));
            Assert.Equal("mods", menu.ScreenId);
            menu.Push("mods-search");
            Press(Keys.Escape);
            Assert.Equal("mods", menu.ScreenId);
            menu.Back();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        void Press(Keys key)
        {
            scene.Update(new GameTime(), default);
            scene.Update(new GameTime(), new KeyboardState(key));
            Assert.Null(scene.Error);
        }
    }

    private static string[] MenuLabels(MenuController menu) => MenuElements(menu.BuildView().Root).OfType<UiLabel>().Select(label => label.Text).ToArray();

    private static IEnumerable<UiElement> MenuElements(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in MenuElements(child))
            {
                yield return descendant;
            }
        }
    }

    private sealed class PointerProbe : UiElement
    {
        public int Hovers { get; private set; }
        public int Presses { get; private set; }

        public override void PointerHover(float x, float y)
        {
            Hovers++;
        }

        public override void Pointer(float x, float y)
        {
            Presses++;
        }
    }

    [Fact]
    public void ArrangeUsesTheNativeRanksRestrictionsAndTieOrderAcrossEmptySlots()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select the original FFVII installation.");
        Ff7ShopResources resources = Ff7ShopResources.Load(Ff7Installation.Discover(root!));
        Ff7InventorySlot[] source = [new(0, 2, 200), new(129, 1, 317), new(5, 1, 15), new(8, 1, 21)];
        Check(Ff7ItemOrder.Field, [5, 0, 129, 8]);
        Check(Ff7ItemOrder.Battle, [5, 0, 8, 129]);
        Check(Ff7ItemOrder.Throw, [129, 0, 8, 5]);
        Check(Ff7ItemOrder.Type, [0, 5, 8, 129]);
        Check(Ff7ItemOrder.Name, [8, 5, 129, 0]);
        Check(Ff7ItemOrder.Most, [0, 129, 8, 5]);
        Check(Ff7ItemOrder.Least, [129, 5, 8, 0]);

        void Check(Ff7ItemOrder order, int[] expected)
        {
            Ff7InventorySlot[] result = Ff7NativeItemOrder.Sort(source, order, resources);
            Assert.Equal(expected.Select((id, index) => new Ff7InventorySlot(id, id == 0 ? 2 : 1, index)), result);
        }
    }

    [Theory]
    [InlineData(MenuPresentation.Classic, 960, 720)]
    [InlineData(MenuPresentation.Vector, 1680, 720)]
    public void Resident_field_actions_apply_through_the_menu_and_survive_a_cold_save(MenuPresentation presentation, int width, int height)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");

        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using Ff7Session opening = Ff7Session.NewGame(installation);
        for (int tick = 0; tick < 5000 && (opening.Progress.CompletedBattles.Length == 0 || !opening.CanUsePlayerMenu); tick++)
        {
            if (opening.Host.Process.Movie is { Playing: true } movie)
            {
                opening.Host.PublishMovieFrame(Math.Min(movie.Frame + tick % 2, 1799), movie.Frame >= 1799);
            }
            if (tick % 30 == 0)
            {
                foreach (Ff7Dialogue dialogue in opening.Host.Process.Dialogues.Where(dialogue => !dialogue.Completed))
                {
                    opening.Host.CompleteDialogue(dialogue.RequestId, dialogue.FirstChoice ?? 0);
                }
            }
            if (tick >= 4110 && !opening.Host.Process.PlayerLocked)
            {
                opening.MovePlayer(0, -1, true);
            }
            opening.AdvanceTick();
        }
        Assert.True(opening.CanUsePlayerMenu);
        Assert.Equal(300, Assert.Single(opening.Progress.CompletedBattles).Formation);

        Ff7SessionSave source = opening.Capture();
        source.Vm.PersistentVariables[0x45] |= 0x10;
        source.Vm.PersistentVariables[0x46] |= 0x04;
        Ff7CharacterState cloud = source.Progress.Characters.Single(character => character.Id == 0);
        byte[] native = cloud.NativeRecord.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(44), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(48), 20);
        BinaryPrimitives.WriteUInt32LittleEndian(native.AsSpan(64), 0x35);
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(34), (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(native.AsSpan(34)) | 1 << 3));
        native[15] = 128;
        var materiaRecords = Ff7MateriaResources.LoadRecords(installation);
        int underwater = Enumerable.Range(0, materiaRecords.Count).Single(id => materiaRecords[id].Span[13] == 0 && materiaRecords[id].Span[14] == 12);
        Ff7Progress progress = source.Progress with
        {
            Characters = source.Progress.Characters.Select(character => character.Id == 0 ? cloud with { NativeRecord = native, HitPoints = 1, MagicPoints = 20 } : character).ToArray(),
            Inventory = [.. source.Progress.Inventory.Where(item => item.ItemId is not (0 or 129)), new(0, 2, 200), new(129, 1, 317)],
            Materia = Ff7NativeMateriaInventory.Acquire(source.Progress.Materia, underwater, 4800)
        };
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException("The post-battle menu fixture cannot request a movie."), audioEnabled: false);
        using Texture2D pixel = new(device.Device, 1, 1);
        pixel.SetData([Color.White]);
        using SystemTextRenderer text = new(device.Device);
        using MonoGameUiCanvas canvas = new(device.Device, batch, pixel, text, ff8Root!) { ReadFf7MenuResources = () => scene.MenuResources };
        using RenderTarget2D target = device.CreateTarget(width, height);
        UiPreferences preferences = new() { MenuPresentation = presentation };
        scene.ConfigureDialoguePresentation(() => preferences, text, canvas);
        scene.Continue(new() { ActiveGame = SessionGame.Ff7, Ff7 = source with { Progress = progress } });

        Press(Keys.V);
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "switch-party-menu");
        Choose("main", "mods");
        Choose("ff7-enemy-integration", "Disabled");
        Assert.Equal(Ff7EnemyIntegrationPreference.Disabled, scene.Capture().EnemyIntegration!.Preference);
        Root();
        int startingMp = Resident().MagicPoints;
        List<Ff7NativeSoundRequest> sounds = [];
        scene.Session!.Host.NativeSoundRequested += sounds.Add;
        Assert.Equal(new[] { "items", "magic", "materia", "equip", "status", "order", "limit", "config", "phs", "save" }, menu.Entries.Take(10).Select(entry => entry.Id));
        Choose("main", "items");
        Assert.Equal("ff7-item-commands", menu.ScreenId);
        Ff7InventorySlot[] original = scene.Session.Progress.Inventory.ToArray();
        Assert.False(scene.Session.TrySwapMenuItems(0, 319));
        Assert.Equal(original, scene.Session.Progress.Inventory);
        Assert.True(scene.Session.TrySwapMenuItems(0, 129));
        Assert.Equal(317, scene.Session.Progress.Inventory.Single(item => item.ItemId == 0).NativeSlot);
        Assert.True(scene.Session.TrySwapMenuItems(129, 0));
        Assert.Equal(200, scene.Session.Progress.Inventory.Single(item => item.ItemId == 0).NativeSlot);
        menu.Navigate(MenuInput.Right);
        Assert.Equal("arrange", menu.SelectedEntry?.Id);
        Assert.Equal(new Ff7NativeSoundRequest(5, 1), sounds[^1]);
        Choose("ff7-item-commands", "arrange");
        Assert.Equal(["move", "field", "battle", "throw", "type", "name", "most", "least"], menu.Entries.Select(entry => entry.Id));
        Choose("ff7-arrange", "throw");
        Assert.Equal(129, scene.Session.Progress.Inventory[0].ItemId);
        Choose("ff7-item-commands", "arrange");
        Choose("ff7-arrange", "battle");
        Assert.Equal(129, scene.Session.Progress.Inventory[^1].ItemId);
        Choose("ff7-item-commands", "arrange");
        Choose("ff7-arrange", "field");
        Assert.NotEqual(129, scene.Session.Progress.Inventory[0].ItemId);
        Choose("ff7-item-commands", "arrange");
        Choose("ff7-arrange", "least");
        Assert.Equal(0, scene.Session.Progress.Inventory[^1].ItemId);
        Choose("ff7-item-commands", "arrange");
        Choose("ff7-arrange", "name");
        ushort[] ranks = scene.Session.Progress.Inventory.Select(item => scene.Session.ShopResources.GetItemNameRank(item.ItemId)).ToArray();
        Assert.Equal(ranks.Order(), ranks);
        Choose("ff7-item-commands", "arrange");
        Choose("ff7-arrange", "type");
        Assert.Equal(original.Select(item => item.ItemId).Order(), scene.Session.Progress.Inventory.Select(item => item.ItemId));
        Choose("ff7-item-commands", "arrange");
        Choose("ff7-arrange", "most");
        Assert.Equal(0, scene.Session.Progress.Inventory[0].ItemId);
        Choose("ff7-item-commands", "arrange");
        Choose("ff7-arrange", "move");
        Choose("ff7-item-move", "ff7-item/0");
        int[] beforeSwap = scene.Session.Progress.Inventory.Select(item => item.ItemId).ToArray();
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal(new Ff7NativeSoundRequest(5, 4), sounds[^1]);
        Assert.Equal(beforeSwap, scene.Session.Progress.Inventory.Select(item => item.ItemId));
        Choose("ff7-item-move", "ff7-item/0");
        Choose("ff7-item-swap", "ff7-item/129");
        Assert.Equal(129, scene.Session.Progress.Inventory[0].ItemId);
        Assert.Equal(Enumerable.Range(0, original.Length), scene.Session.Progress.Inventory.Select(item => item.NativeSlot!.Value));
        Assert.Equal(2, scene.Session.Progress.Inventory.Single(item => item.ItemId == 0).Quantity);
        menu.Navigate(MenuInput.Cancel);
        menu.Navigate(MenuInput.Cancel);
        Choose("ff7-item-commands", "key");
        Assert.Equal("ff7-key-items", menu.ScreenId);
        Assert.Contains(menu.Entries, entry => entry.Id == "key-44" && entry.Label == installation.KernelText.ReadSection(15)[44] && entry.Help == installation.KernelText.ReadSection(7)[44]);
        Assert.Contains(menu.Entries, entry => entry.Id == "key-50" && entry.Label == installation.KernelText.ReadSection(15)[50]);
        menu.Navigate(MenuInput.Cancel);
        Choose("ff7-item-commands", "use");
        Choose("ff7-items", "ff7-item/0");
        sounds.Clear();
        Choose("ff7-item-target", "ff7-character/0");
        Assert.Equal(new Ff7NativeSoundRequest(5, 263), Assert.Single(sounds));
        Assert.Equal(101, Resident().HitPoints);
        Assert.Equal(1, scene.Session!.Progress.Inventory.Single(item => item.ItemId == 0).Quantity);

        Root();
        Choose("main", "magic");
        Choose("ff7-magic", "ff7-character/0");
        Choose("ff7-magic-character", "spell-0");
        Choose("ff7-magic-target", "ff7-character/0");
        Assert.True(Resident().HitPoints > 101);
        Assert.Equal(startingMp - 5, Resident().MagicPoints);

        Root();
        Choose("main", "materia");
        Choose("ff7-materia", "ff7-character/0");
        Ff7Session session = scene.Session!;
        Ff7EquippedMateriaSlot cureMateriaSlot = session.EquippedMateria(0).Single(slot => slot.MateriaId == 0x35);
        string equippedSlotId = cureMateriaSlot.Slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string stockSlotId = session.Progress.Materia.Single(materia => materia.MateriaId == underwater).NativeSlot!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Choose("ff7-materia-slots", equippedSlotId);
        Choose("ff7-materia-stock", stockSlotId);
        Assert.Equal(128, session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 122) & 128);
        Assert.Contains(session.EquippedMateria(0), slot => slot.Slot == cureMateriaSlot.Slot && slot.MateriaId == underwater && slot.AbilityPoints == 4800);
        Choose("ff7-materia-slots", equippedSlotId);
        Choose("ff7-materia-stock", stockSlotId);
        Assert.Equal(0, session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 122) & 128);
        Assert.Contains(cureMateriaSlot, session.EquippedMateria(0));
        Assert.Contains(session.Progress.Materia, materia => materia.MateriaId == underwater && materia.AbilityPoints == 4800);

        Root();
        Choose("main", "equip");
        Choose("ff7-equip", "ff7-character/0");
        Choose("ff7-equip-character", "Weapon");
        Choose("ff7-equip-choice", "129");
        Assert.Equal("ff7-equip-review", menu.ScreenId);
        string[] comparison = MenuLabels(menu);
        Assert.Contains("Before", comparison);
        Assert.Contains("After", comparison);
        Assert.Contains("Attack", comparison);
        int beforeAttack = session.ReadMenuCharacterStats(0)!.Attack;
        int afterAttack = session.PreviewMenuEquipment(0, Ff7EquipmentSlot.Weapon, 129)!.Stats.Attack;
        Assert.NotEqual(beforeAttack, afterAttack);
        Assert.Contains(MenuController.Number(beforeAttack), comparison);
        Assert.Contains(MenuController.Number(afterAttack), comparison);
        Assert.Equal(0, Resident().NativeRecord[28]);
        Assert.Contains(scene.Session!.Progress.Inventory, item => item.ItemId == 129);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("ff7-equip-choice", menu.ScreenId);
        Assert.Equal(0, Resident().NativeRecord[28]);
        Choose("ff7-equip-choice", "129");
        Choose("ff7-equip-review", "equip");
        Assert.Equal(1, Resident().NativeRecord[28]);
        Assert.Contains(scene.Session!.Progress.Inventory, item => item.ItemId == 128);
        Assert.DoesNotContain(scene.Session.Progress.Inventory, item => item.ItemId == 129);

        Root();
        Choose("main", "limit");
        Choose("ff7-limit", "ff7-character/0");
        Choose("ff7-limit-character", "set");
        Choose("ff7-limit-set", "level-2");
        Choose("ff7-limit-confirm", "no");
        Assert.Equal(128, Resident().NativeRecord[15]);
        Choose("ff7-limit-set", "level-2");
        Choose("ff7-limit-confirm", "yes");
        Assert.Equal(2, Resident().NativeRecord[14]);
        Assert.Equal(0, Resident().NativeRecord[15]);

        CombinedSessionSave saved = scene.Capture();
        Assert.Equal(JsonSerializer.Serialize(source.Vm), JsonSerializer.Serialize(saved.Ff7!.Vm));
        using MemoryStream stream = new();
        CombinedSessionCodec.Write(stream, saved);
        stream.Position = 0;
        scene.Continue(CombinedSessionCodec.Read(stream));
        Assert.Equal(JsonSerializer.Serialize(saved.Ff7.Progress), JsonSerializer.Serialize(scene.Session!.Progress));

        Ff7Session restored = scene.Session;
        FieldHostRequest request = new(1L << 40, restored.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(14, 0));
        Assert.False(restored.Host.Execute(request).Completed);
        CombinedSessionSave? continuation = null;
        scene.SaveRequested += result => continuation = result;
        scene.Update(new GameTime(), default);
        menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Choose("ff7-native-save", "save");
        Assert.Equal(request.Id, continuation?.Ff7?.Process.Menu?.RequestId);
        Choose("ff7-native-save", "cancel");
        Assert.Equal(Ff7SaveMenuOutcome.Cancelled, restored.Host.Process.Menu?.SaveOutcome);
        Assert.Null(scene.ActivePlayerMenu);

        byte[] knockedOutRecord = native.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(knockedOutRecord.AsSpan(44), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(knockedOutRecord.AsSpan(48), 34);
        BinaryPrimitives.WriteUInt32LittleEndian(knockedOutRecord.AsSpan(64), 55);
        Ff7CharacterState knockedOut = cloud with { NativeRecord = knockedOutRecord, HitPoints = 0, MagicPoints = 34 };
        Ff7Progress recovery = progress with { Characters = progress.Characters.Select(character => character.Id == 0 ? knockedOut : character).ToArray() };
        scene.Continue(new() { ActiveGame = SessionGame.Ff7, Ff7 = source with { Progress = recovery } });
        Press(Keys.V);
        menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Choose("main", "magic");
        Assert.True(Assert.Single(menu.Entries, entry => entry.Id == "ff7-character/0").Enabled);
        Choose("ff7-magic", "ff7-character/0");
        var life = Assert.Single(menu.Entries, entry => entry.Id == "spell-7");
        Assert.False(life.Enabled);
        Assert.Contains("knocked out", life.Help);
        menu.SelectEntry("ff7-magic-character", "spell-7", allowDisabled: true);
        Press(Keys.X);
        Assert.Equal("ff7-magic-character", menu.ScreenId);
        Assert.Equal(0, Resident().HitPoints);
        Assert.Equal(34, Resident().MagicPoints);

        byte[] lowMpRecord = knockedOutRecord.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(lowMpRecord.AsSpan(44), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(lowMpRecord.AsSpan(48), 33);
        Ff7CharacterState lowMp = cloud with { NativeRecord = lowMpRecord, HitPoints = 1, MagicPoints = 33 };
        Ff7CharacterState barret = progress.Characters.Single(character => character.Id == 1);
        byte[] barretRecord = barret.NativeRecord.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(barretRecord.AsSpan(44), 0);
        Ff7CharacterState fallenAlly = barret with { NativeRecord = barretRecord, HitPoints = 0 };
        byte[] partyVariables = source.Vm.PersistentVariables.ToArray();
        partyVariables[0x109] = 0;
        partyVariables[0x10A] = 1;
        partyVariables[0x10B] = 255;
        Ff7Progress insufficientMp = progress with
        {
            Party = [0, 1, 255],
            Characters = progress.Characters.Select(character => character.Id switch { 0 => lowMp, 1 => fallenAlly, _ => character }).ToArray()
        };
        scene.Continue(new() { ActiveGame = SessionGame.Ff7, Ff7 = source with { Progress = insufficientMp, Vm = source.Vm with { PersistentVariables = partyVariables } } });
        Press(Keys.V);
        menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Choose("main", "magic");
        Choose("ff7-magic", "ff7-character/0");
        Choose("ff7-magic-character", "spell-7");
        Assert.Equal("ff7-magic-target", menu.ScreenId);
        var ally = Assert.Single(menu.Entries, entry => entry.Id == "ff7-character/1");
        Assert.False(ally.Enabled);
        Assert.Equal("Not enough MP.", ally.Help);
        menu.SelectEntry("ff7-magic-target", "ff7-character/1", allowDisabled: true);
        Press(Keys.X);
        Assert.Equal("ff7-magic-target", menu.ScreenId);
        Assert.Equal(33, Resident().MagicPoints);
        Assert.Equal(0, scene.Session!.Progress.Characters.Single(character => character.Id == 1).HitPoints);

        Ff7CharacterState Resident() => scene.Session!.Progress.Characters.Single(character => character.Id == 0);

        void Choose(string screen, string entry)
        {
            menu.SelectEntry(screen, entry);
            device.Device.SetRenderTarget(target);
            device.Device.Clear(Color.Black);
            text.BeginFrame();
            canvas.BeginFrame(TimeSpan.Zero);
            batch.Begin(samplerState: SamplerState.PointClamp);
            menu.Presentation = preferences.MenuPresentation;
            UiView view = menu.BuildView();
            view.Resize(target.Width, target.Height);
            view.Draw(canvas, menu.CreateTheme());
            batch.End();
            device.Device.SetRenderTarget(null);
            if (presentation == MenuPresentation.Vector && screen == "ff7-item-commands")
            {
                UiList commands = Assert.IsType<UiList>(view.FocusedElement);
                float x = (target.Width - view.DesignWidth) / 2 + commands.Bounds.X + commands.Bounds.Width * (commands.SelectedIndex + 0.5f) / commands.Items.Count;
                view.Pointer(x, commands.Bounds.Y + commands.Bounds.Height / 2, true);
            }
            else
            {
                Press(Keys.X);
            }
        }

        void Root()
        {
            while (menu.ScreenId != "main")
            {
                Assert.True(menu.IsOpen);
                menu.Back();
            }
        }

        void Press(Keys key)
        {
            GameTime time = new(TimeSpan.Zero, TimeSpan.Zero);
            scene.Update(time, default);
            scene.Update(time, new KeyboardState(key));
            Assert.Null(scene.Error);
        }
    }
}
