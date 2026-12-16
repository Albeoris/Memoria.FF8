using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class NativeWeaponShopUiTests
{
    [Fact]
    public void Known_recipe_explains_missing_previous_upgrade_and_cannot_be_selected()
    {
        using GameAssets assets = InstalledAssets();
        NativeWeaponRecipes recipes = assets.ReadNewGameWeaponRecipes();
        recipes = recipes with { Bits = recipes.Bits | 1u << 2 };
        var prepared = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), assets.ReadNewGameEconomy(), assets.ReadNewGameCharacterVitals(), recipes, new() { WeaponUpgradeOrder = true });
        MenuData data = NativeWeaponShopMenuProjection.Build(prepared.Shop, prepared.Vitals);
        Assert.Contains("Previous weapon upgrade not obtained", Assert.Single(data.Items, item => item.Id == "weapon-2").Description);
        Assert.DoesNotContain("weapon-remodel:weapon-2", data.SupportedActions);
    }

    [Fact]
    public void Material_discovered_recipe_explains_missing_magazine_and_cannot_be_selected()
    {
        using GameAssets assets = InstalledAssets();
        NativeWeaponRecipes recipes = assets.ReadNewGameWeaponRecipes();
        recipes = recipes with { Bits = recipes.Bits | 1u << 1 };
        var prepared = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), assets.ReadNewGameEconomy(), assets.ReadNewGameCharacterVitals(), recipes, new() { WeaponMagazineRequired = true });
        NativeWeaponShopTransaction restored = JsonSerializer.Deserialize<NativeWeaponShopTransaction>(JsonSerializer.Serialize(prepared.Shop))!;
        MenuData data = NativeWeaponShopMenuProjection.Build(restored with { AvailableRecipes = [(byte)0xC1] }, prepared.Vitals);
        Assert.Contains("Weapons Monthly recipe not read", Assert.Single(data.Items, item => item.Id == "weapon-1").Description);
        Assert.DoesNotContain("weapon-remodel:weapon-1", data.SupportedActions);
    }

    [Theory]
    [InlineData(Memoria.FF8.Events.PlayerActionKind.SelectWeaponShopCharacter, -1)]
    [InlineData(Memoria.FF8.Events.PlayerActionKind.SelectWeaponShopCharacter, 6)]
    [InlineData(Memoria.FF8.Events.PlayerActionKind.RemodelWeapon, -1)]
    [InlineData(Memoria.FF8.Events.PlayerActionKind.RemodelWeapon, 28)]
    public void InvalidWeaponInputRefusesBeforeSessionMutation(Memoria.FF8.Events.PlayerActionKind kind, int value)
    {
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        Memoria.FF8.Events.EventEngine events = new(session, NativeEventMemory.FromDWords(new Dictionary<int, int>()));
        GameState before = session.State;
        Assert.Throws<ArgumentException>(() => events.Apply(new Memoria.FF8.Events.PlayerAction(kind, value)));
        Assert.Same(before, session.State);
    }

    [Fact]
    public void InitialNativeCharacterOffersShowExactRecipesFeesAndMaterialsWithoutMutation()
    {
        using GameAssets assets = InstalledAssets();
        NativeWeaponShopTransaction shop = OriginalShop(assets);
        string before = JsonSerializer.Serialize(shop);
        MenuData data = NativeWeaponShopMenuProjection.Build(shop);
        Assert.NotEmpty(shop.AvailableRecipes);
        Assert.Equal(shop.AvailableRecipes.Length, data.Items.Count);
        Assert.Equal(checked((int)shop.Gil), data.Currency);
        for (int index = 0; index < shop.AvailableRecipes.Length; index++)
        {
            int id = shop.AvailableRecipes.OrderByDescending(offer => offer & 0x3F).ElementAt(index) & 0x3F;
            NativeWeaponRecipe recipe = shop.Definitions.Recipes[id];
            MenuItem item = data.Items[index];
            Assert.Equal($"weapon-{id}", item.Id);
            Assert.Equal(recipe.Name, item.Name);
            Assert.Equal(checked((int)shop.Price(id)), item.Price);
            Assert.Equal(shop.SelectedCharacter, recipe.Character);
            foreach (NativeItemStock material in recipe.Materials.Where(material => material.ItemId != 0))
            {
                Assert.Contains(item.Materials, value => value.Name == $"Item {material.ItemId}" && value.Owned == shop.Counts[material.ItemId] && value.Required == material.Count);
            }
        }
        Assert.Contains("weapon-character:character-0", data.SupportedActions);
        Assert.False(data.SaveAvailable);
        Assert.Equal(before, JsonSerializer.Serialize(shop));
    }

    [Fact]
    public void CharacterSelectionDispatchesAndUnaffordableRecipeCannotUpgrade()
    {
        using GameAssets assets = InstalledAssets();
        NativeWeaponShopTransaction shop = OriginalShop(assets);
        string before = JsonSerializer.Serialize(shop);
        List<MenuAction> actions = [];
        MenuController controller = new(() => NativeWeaponShopMenuProjection.Build(shop), actions.Add);
        controller.Open("shop-junk");
        Assert.NotEmpty(controller.Entries);
        Assert.True(controller.Entries[0].Enabled);
        Assert.All(controller.Entries.Skip(shop.EligibleMask == 1 ? 1 : 0), entry => Assert.False(entry.Enabled));
        Assert.NotNull(controller.BuildView());
        controller.Navigate(MenuInput.Confirm);
        Assert.True(controller.IsOpen);
        Assert.Equal(new MenuAction("weapon-character", "character-0"), Assert.Single(actions));
        controller.Navigate(MenuInput.Cancel);
        Assert.True(controller.IsOpen);
        Assert.Equal("character-0", controller.SelectedEntry!.Id);
        controller.Navigate(MenuInput.Cancel);
        Assert.False(controller.IsOpen);
        Assert.Single(actions);
        Assert.Equal(before, JsonSerializer.Serialize(shop));
    }

    private static NativeWeaponShopTransaction OriginalShop(GameAssets assets)
    {
        //Declared installed-data/UI component, without a field visit or fabricated replay.
        return NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), assets.ReadNewGameEconomy(), assets.ReadNewGameCharacterVitals(), assets.ReadNewGameWeaponRecipes()).Shop;
    }

    [Fact]
    public void AffordableRecipeDispatchesRemodelAndEquippedRecipeIsDisabled()
    {
        using GameAssets assets = InstalledAssets();
        NativeEconomy economy = assets.ReadNewGameEconomy().DeepCopy();
        economy.Items[0] = new(66, 2);
        economy.Items[1] = new(118, 8);
        var prepared = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), economy, assets.ReadNewGameCharacterVitals(), assets.ReadNewGameWeaponRecipes());
        MenuData data = NativeWeaponShopMenuProjection.Build(prepared.Shop, prepared.Vitals);
        Assert.Contains("weapon-remodel:weapon-1", data.SupportedActions);
        Assert.Equal(new Memoria.FF8.Events.PlayerAction(Memoria.FF8.Events.PlayerActionKind.RemodelWeapon, 1), NativeWeaponShopMenuProjection.PlayerAction(new MenuAction("weapon-remodel", "weapon-1")));
        var remodeled = prepared.Shop.Remodel(1, prepared.Vitals, prepared.Recipes, out bool accepted);
        Assert.True(accepted);
        Assert.DoesNotContain("weapon-remodel:weapon-1", NativeWeaponShopMenuProjection.Build(remodeled.Shop, remodeled.Vitals).SupportedActions);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void WorkshopPlaysRemodelSoundOnlyOnSuccess(bool pointer, bool rejected)
    {
        MenuData data = new();
        data.Characters.Add(new MenuCharacter { Id = "character-0", Name = "Squall", InParty = true });
        data.Items.Add(new MenuItem { Id = "weapon-1", Name = "Shear Trigger", Price = 200 });
        data.SupportedActions.UnionWith(["weapon-character:character-0", "weapon-remodel:weapon-1"]);
        List<MenuSound> sounds = [];
        MenuController controller = null!;
        controller = new(() => data, action =>
        {
            if (action.Kind == "weapon-remodel" && rejected)
            {
                controller.PresentActionRejection("Insufficient materials.");
            }
        });
        controller.SoundRequested += sounds.Add;
        controller.Open("shop-junk");
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal(MenuSound.Confirm, Assert.Single(sounds));
        sounds.Clear();
        if (pointer)
        {
            UiList weapons = Descendants(controller.BuildView().Root).OfType<UiList>().Single(list => list.Id == "commands");
            weapons.Confirmed!(0);
        }
        else
        {
            controller.Navigate(MenuInput.Confirm);
        }
        Assert.Equal(rejected ? MenuSound.Error : MenuSound.WeaponRemodelComplete, Assert.Single(sounds));
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR")]
    public void WorkshopRemodelCueResolvesToInstalledSound(string directoryVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(directoryVariable);
        Assert.SkipUnless(Directory.Exists(directory), $"Select installed resources with {directoryVariable}.");
        using InstalledBattleResourceFixture mounted = new(directory!);
        uint sound = new NativeMusicCatalog(mounted.Host.Resources).MenuSound((int)MenuSound.WeaponRemodelComplete);
        Assert.Equal(108u, sound);
        PcmAudio pcm = PcmAudioDecoder.ReadSample(mounted.Host.Resources, EventEngine.MapGlobalSoundSample(sound));
        Assert.Contains(pcm.Bytes, value => value != 0);
    }

    [Fact]
    public void WorkshopSeparatesCharactersWeaponsAndOriginalMaterialsAfterLiveSelection()
    {
        using GameAssets assets = InstalledAssets();
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        var prepared = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), assets.ReadNewGameEconomy(), assets.ReadNewGameCharacterVitals(), assets.ReadNewGameWeaponRecipes());
        string before = JsonSerializer.Serialize(prepared.Shop);
        List<MenuAction> actions = [];
        MenuController controller = new(() => NativeWeaponShopMenuProjection.Build(prepared.Shop, prepared.Vitals, catalog), actions.Add);
        controller.Open("shop-junk");
        controller.Navigate(MenuInput.Confirm);
        Assert.Single(actions);
        Assert.Empty(controller.Message);
        Assert.Equal(controller.Data.Characters.Count, controller.SelectedIndex);
        UiElement[] elements = Descendants(controller.BuildView().Root).ToArray();
        MenuItem selected = controller.Data.Items.Single(item => item.Id == controller.SelectedEntry!.Id);
        UiList characters = Assert.Single(elements.OfType<UiList>(), list => list.Id == "weapon-characters");
        UiList weapons = Assert.Single(elements.OfType<UiList>(), list => list.Id == "commands");
        UiList materials = Assert.Single(elements.OfType<UiList>(), list => list.Id == "weapon-materials");
        Assert.False(characters.ShowSelection);
        Assert.True(weapons.ShowSelection);
        Assert.Equal(controller.Data.Items.Select(item => item.Name), weapons.Items);
        Assert.Equal(controller.Data.Items.Select(item => item.Price + " G"), weapons.SecondaryItems);
        Assert.Equal(UiAlignment.End, weapons.SecondaryAlignment);
        Assert.Contains(elements.OfType<UiLabel>(), label => label.Text == "Junk Shop");
        Assert.Contains(elements.OfType<UiLabel>(), label => label.Text == selected.Description);
        Assert.DoesNotContain(elements.OfType<UiLabel>(), label => label.Text == "Owned" || label.Text.Contains("live owner"));
        NativeWeaponRecipe recipe = prepared.Shop.Definitions.Recipes[int.Parse(selected.Id.AsSpan(7))];
        Assert.Equal(recipe.Materials.Count(material => material.ItemId != 0), materials.Items.Count);
        int row = 0;
        foreach (NativeItemStock material in recipe.Materials.Where(material => material.ItemId != 0))
        {
            Assert.Equal(catalog.ItemName(material.ItemId), materials.Items[row]);
            Assert.Equal(catalog.ItemIcon(material.ItemId), materials.Images[row]);
            Assert.Equal($"{prepared.Shop.Counts[material.ItemId]} / {material.Count}", materials.SecondaryItems[row]);
            row++;
        }
        Assert.Equal(before, JsonSerializer.Serialize(prepared.Shop));
    }

    [Fact]
    public void WorkshopPointerRowsKeepCharacterAndWeaponActionIndicesSeparate()
    {
        MenuData data = new();
        data.Characters.Add(new MenuCharacter { Id = "character-0", Name = "Squall", InParty = true });
        data.Characters.Add(new MenuCharacter { Id = "character-1", Name = "Zell" });
        data.Items.Add(new MenuItem { Id = "weapon-0", Name = "Revolver", Price = 100 });
        data.Items.Add(new MenuItem { Id = "weapon-1", Name = "Shear Trigger", Price = 200 });
        data.SupportedActions.UnionWith(["weapon-character:character-0", "weapon-character:character-1", "weapon-remodel:weapon-1"]);
        List<MenuAction> actions = [];
        MenuController controller = new(() => data, actions.Add);
        controller.Open("shop-junk");
        UiList characters = Descendants(controller.BuildView().Root).OfType<UiList>().Single(list => list.Id == "weapon-characters");
        characters.SelectionChanged!(1);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("weapon-character", "character-1"), Assert.Single(actions));
        Assert.Equal("weapon-0", controller.SelectedEntry!.Id);
        UiList weapons = Descendants(controller.BuildView().Root).OfType<UiList>().Single(list => list.Id == "commands");
        weapons.SelectionChanged!(1);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("weapon-remodel", "weapon-1"), actions[1]);
        controller.Navigate(MenuInput.Up);
        controller.Navigate(MenuInput.Up);
        Assert.StartsWith("weapon-", controller.SelectedEntry!.Id);
        controller.Navigate(MenuInput.Cancel);
        Assert.True(controller.IsOpen);
        Assert.Equal("character-1", controller.SelectedEntry!.Id);
    }

    [Theory]
    [InlineData(MenuInput.Up)]
    [InlineData(MenuInput.Down)]
    [InlineData(MenuInput.Left)]
    [InlineData(MenuInput.Right)]
    [InlineData(MenuInput.PageUp)]
    [InlineData(MenuInput.PageDown)]
    [InlineData(MenuInput.PageLeft)]
    [InlineData(MenuInput.PageRight)]
    [InlineData(MenuInput.Tab)]
    public void WorkshopNavigationStaysWithinActiveList(MenuInput input)
    {
        MenuData data = new();
        for (int index = 0; index < 6; index++)
        {
            data.Characters.Add(new MenuCharacter { Id = $"character-{index}", Name = $"Character {index}", InParty = index == 0 });
            data.SupportedActions.Add($"weapon-character:character-{index}");
        }
        data.Items.Add(new MenuItem { Id = "weapon-0", Name = "Revolver" });
        data.Items.Add(new MenuItem { Id = "weapon-1", Name = "Shear Trigger" });
        List<MenuAction> actions = [];
        MenuController controller = new(() => data, actions.Add);
        controller.Open("shop-junk");
        for (int index = 0; index < 14; index++)
        {
            controller.Navigate(input);
            Assert.StartsWith("character-", controller.SelectedEntry!.Id);
            Assert.Equal("weapon-characters", controller.BuildView().FocusedElement!.Id);
        }
        string character = controller.SelectedEntry!.Id;
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("weapon-character", character), Assert.Single(actions));
        Assert.Equal("weapon-0", controller.SelectedEntry!.Id);
        for (int index = 0; index < 14; index++)
        {
            controller.Navigate(input);
            Assert.StartsWith("weapon-", controller.SelectedEntry!.Id);
            Assert.Equal("commands", controller.BuildView().FocusedElement!.Id);
        }
        controller.Back();
        Assert.True(controller.IsOpen);
        Assert.Equal(character, controller.SelectedEntry!.Id);
        controller.Navigate(MenuInput.Cancel);
        Assert.False(controller.IsOpen);
    }

    [Fact]
    public void WorkshopInactivePointerListCannotChangePhaseOrDispatch()
    {
        MenuData data = new();
        data.Characters.Add(new MenuCharacter { Id = "character-0", Name = "Squall", InParty = true });
        data.Items.Add(new MenuItem { Id = "weapon-0", Name = "Revolver" });
        data.SupportedActions.UnionWith(["weapon-character:character-0", "weapon-remodel:weapon-0"]);
        List<MenuAction> actions = [];
        MenuController controller = new(() => data, actions.Add);
        controller.Open("shop-junk");
        UiList weapons = Descendants(controller.BuildView().Root).OfType<UiList>().Single(list => list.Id == "commands");
        Assert.False(weapons.Focusable);
        weapons.SelectionChanged!(0);
        weapons.Confirmed!(0);
        Assert.Equal("character-0", controller.SelectedEntry!.Id);
        Assert.Empty(actions);
        controller.Navigate(MenuInput.Confirm);
        UiList characters = Descendants(controller.BuildView().Root).OfType<UiList>().Single(list => list.Id == "weapon-characters");
        Assert.False(characters.Focusable);
        characters.SelectionChanged!(0);
        characters.Confirmed!(0);
        Assert.Equal("weapon-0", controller.SelectedEntry!.Id);
        Assert.Single(actions);
    }

    [Fact]
    public void WorkshopFromSavedStateTransfersFocusWithoutChangingGameplay()
    {
        using GameAssets assets = InstalledAssets();
        string path = TestResources.FixturePath("App.Tests.NativeWeaponShopUiTests.1");
        GameState state = PlayerStateLoader.Load(path, assets.GameDirectory, sharedAssets: assets);
        string before = JsonSerializer.Serialize(state);
        var prepared = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), state.Economy!, state.CharacterVitals!, state.WeaponRecipes!, state.GameplayPreferences);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        List<MenuAction> actions = [];
        MenuController controller = new(() => NativeWeaponShopMenuProjection.Build(prepared.Shop, prepared.Vitals, catalog), actions.Add);
        controller.Open("shop-junk");
        Assert.NotEmpty(controller.Data.Characters);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("commands", controller.BuildView().FocusedElement!.Id);
        Assert.Equal(controller.Data.Items[0].Id, controller.SelectedEntry!.Id);
        controller.Navigate(MenuInput.Cancel);
        Assert.Equal("weapon-characters", controller.BuildView().FocusedElement!.Id);
        Assert.True(controller.IsOpen);
        Assert.Single(actions);
        Assert.Equal(before, JsonSerializer.Serialize(state));
    }

    [Fact]
    public void PreviousWeaponRemainsAvailableAfterRemodelWhenMaterialsAndGilSuffice()
    {
        using GameAssets assets = InstalledAssets();
        NativeWeaponShopDefinitions definitions = assets.ReadNativeWeaponShopDefinitions();
        NativeEconomy economy = assets.ReadNewGameEconomy().DeepCopy() with { Gil = 100000 };
        int row = 0;
        foreach (byte item in definitions.Recipes.Take(2).SelectMany(recipe => recipe.Materials).Where(material => material.ItemId != 0).Select(material => material.ItemId).Distinct())
        {
            economy.Items[row++] = new(item, 100);
        }
        var prepared = NativeWeaponShopTransaction.Begin(34, definitions, economy, assets.ReadNewGameCharacterVitals(), assets.ReadNewGameWeaponRecipes());
        var remodeled = prepared.Shop.Remodel(1, prepared.Vitals, prepared.Recipes, out bool accepted);
        Assert.True(accepted);
        MenuData data = NativeWeaponShopMenuProjection.Build(remodeled.Shop, remodeled.Vitals);
        Assert.Contains("weapon-remodel:weapon-0", data.SupportedActions);
        Assert.DoesNotContain("weapon-remodel:weapon-1", data.SupportedActions);
        var returned = remodeled.Shop.Remodel(0, remodeled.Vitals, remodeled.Recipes, out accepted);
        Assert.True(accepted);
        Assert.Equal(0, returned.Vitals.Records[0].Weapon);
        Assert.Equal(remodeled.Shop.Gil - remodeled.Shop.Price(0), returned.Shop.Gil);
        foreach (NativeItemStock material in remodeled.Shop.Definitions.Recipes[0].Materials.Where(material => material.ItemId != 0))
        {
            Assert.Equal(remodeled.Shop.Counts[material.ItemId] - material.Count, returned.Shop.Counts[material.ItemId]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorkshopHelpFollowsSelectionAfterRejectedRemodel(bool pointer)
    {
        MenuData data = new();
        data.Characters.Add(new MenuCharacter { Id = "character-0", Name = "Squall", InParty = true });
        data.SupportedActions.Add("weapon-character:character-0");
        data.Items.Add(new MenuItem { Id = "weapon-1", Name = "Shear Trigger", Description = "Materials or gil missing." });
        data.Items.Add(new MenuItem { Id = "weapon-0", Name = "Revolver", Description = "Currently equipped." });
        List<MenuAction> actions = [];
        MenuController controller = new(() => data, actions.Add);
        controller.Open("shop-junk");
        controller.Navigate(MenuInput.Confirm);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal(data.Items[0].Description, controller.Message);
        if (pointer)
        {
            UiList weapons = Descendants(controller.BuildView().Root).OfType<UiList>().Single(list => list.Id == "commands");
            weapons.SelectionChanged!(1);
        }
        else
        {
            controller.Navigate(MenuInput.Down);
        }
        Assert.Equal("weapon-0", controller.SelectedEntry!.Id);
        Assert.Empty(controller.Message);
        UiLabel[] labels = Descendants(controller.BuildView().Root).OfType<UiLabel>().ToArray();
        Assert.Contains(labels, label => label.Text == data.Items[1].Description);
        Assert.DoesNotContain(labels, label => label.Text == data.Items[0].Description);
        Assert.Single(actions);
    }

    [Fact]
    public void WorkshopColorsDistinguishEquippedAvailableUpgradesDowngradesAndUnavailableRecipes()
    {
        using GameAssets assets = InstalledAssets();
        NativeWeaponShopDefinitions definitions = assets.ReadNativeWeaponShopDefinitions();
        NativeEconomy economy = assets.ReadNewGameEconomy().DeepCopy() with { Gil = 100000 };
        int row = 0;
        foreach (byte item in definitions.Recipes.Take(7).SelectMany(recipe => recipe.Materials).Where(material => material.ItemId != 0).Select(material => material.ItemId).Distinct())
        {
            economy.Items[row++] = new(item, 100);
        }
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().DeepCopy();
        vitals.Records[0] = vitals.Records[0] with { Weapon = 1 };
        NativeWeaponRecipes recipes = assets.ReadNewGameWeaponRecipes() with { Bits = 0x7F };
        var prepared = NativeWeaponShopTransaction.Begin(34, definitions, economy, vitals, recipes);
        MenuData data = NativeWeaponShopMenuProjection.Build(prepared.Shop, prepared.Vitals);
        Assert.Equal(Enumerable.Range(0, 7).Reverse().Select(id => $"weapon-{id}"), data.Items.Select(item => item.Id));
        Assert.Equal(new UiColor(244, 244, 244), data.Items.Single(item => item.Id == "weapon-1").TextColor);
        Assert.Equal(new UiColor(232, 184, 96), data.Items.Single(item => item.Id == "weapon-0").TextColor);
        Assert.Equal(new UiColor(112, 232, 144), data.Items.Single(item => item.Id == "weapon-2").TextColor);
        MenuController controller = new(() => data);
        controller.Open("shop-junk");
        UiList weapons = Descendants(controller.BuildView().Root).OfType<UiList>().Single(list => list.Id == "commands");
        for (int index = 0; index < data.Items.Count; index++)
        {
            Assert.Equal(data.Items[index].TextColor, weapons.ItemTextColor!(index));
        }
        var poor = NativeWeaponShopTransaction.Begin(34, definitions, assets.ReadNewGameEconomy() with { Gil = 0 }, vitals, recipes);
        MenuData unavailable = NativeWeaponShopMenuProjection.Build(poor.Shop, poor.Vitals);
        Assert.Null(unavailable.Items.Single(item => item.Id == "weapon-0").TextColor);
        Assert.Null(unavailable.Items.Single(item => item.Id == "weapon-2").TextColor);
        Assert.Equal(new UiColor(244, 244, 244), unavailable.Items.Single(item => item.Id == "weapon-1").TextColor);
        Assert.DoesNotContain("weapon-remodel:weapon-1", unavailable.SupportedActions);
    }

    [Theory]
    [InlineData(300, 23)]
    [InlineData(600, 46)]
    public void MaterialShortagesMuteNamesAndColorOnlyOwnedCountsInAlignedColumns(float width, float fontSize)
    {
        MenuData data = new();
        data.Characters.Add(new MenuCharacter { Id = "character-0", Name = "Squall", InParty = true });
        data.SupportedActions.Add("weapon-character:character-0");
        MenuItem weapon = new() { Id = "weapon-4", Name = "Twin Lance" };
        weapon.Materials.AddRange([new("Dino Bone", null, 100, 1), new("Red Fang", null, 1, 2), new("Screw", null, 33, 12), new("Empty material", null, 0, 1), new("Exact material", null, 2, 2)]);
        data.Items.Add(weapon);
        MenuController controller = new(() => data, _ => { });
        controller.Open("shop-junk");
        controller.Navigate(MenuInput.Confirm);
        UiList materials = Descendants(controller.BuildView().Root).OfType<UiList>().Single(list => list.Id == "weapon-materials");
        materials.FontSize = fontSize;
        materials.RowHeight = fontSize * 2;
        materials.Arrange(new UiRect(0, 0, width, fontSize * 12));
        BattleUiTests.TestCanvas canvas = new();
        UiTheme theme = new();
        materials.Draw(canvas, theme);
        var separators = canvas.TextDraws.Where(draw => draw.Text == "/").ToArray();
        Assert.Equal(weapon.Materials.Count, separators.Length);
        Assert.Single(separators.Select(draw => draw.Bounds.X).Distinct());
        float? ownedRight = null;
        float? requiredLeft = null;
        for (int index = 0; index < weapon.Materials.Count; index++)
        {
            MenuMaterial material = weapon.Materials[index];
            bool enough = material.Owned >= material.Required;
            var name = Assert.Single(canvas.TextDraws, draw => draw.Text == material.Name);
            Assert.Equal(enough ? theme.Foreground : theme.Muted, name.Color);
            var row = canvas.TextDraws.Where(draw => draw.Bounds.Y == separators[index].Bounds.Y && draw.Text != material.Name).ToArray();
            Assert.Equal(3, row.Length);
            Assert.Equal(enough ? new UiColor(112, 232, 144) : new UiColor(240, 96, 96), row[0].Color);
            Assert.Equal(theme.Foreground, row[1].Color);
            Assert.Equal(theme.Foreground, row[2].Color);
            Assert.Equal(material.Owned.ToString(), row[0].Text);
            Assert.Equal(material.Required.ToString(), row[2].Text);
            ownedRight ??= row[0].Bounds.Right;
            requiredLeft ??= row[2].Bounds.X;
            Assert.Equal(ownedRight.Value, row[0].Bounds.Right, 3);
            Assert.Equal(requiredLeft.Value, row[2].Bounds.X, 3);
            Assert.True(row[0].Bounds.Right <= row[1].Bounds.X);
            Assert.True(row[1].Bounds.Right <= row[2].Bounds.X);
            Assert.True(row[2].Bounds.Right <= materials.Bounds.Right);
            Assert.True(name.Bounds.Right <= row[0].Bounds.X);
        }
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_MENU_UI_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            using SkiaSharp.SKBitmap bitmap = new((int)width, (int)materials.Bounds.Height);
            using (BattlePreviewCanvas preview = new(bitmap))
            {
                materials.Draw(preview, theme);
            }
            using SkiaSharp.SKImage image = SkiaSharp.SKImage.FromBitmap(bitmap);
            using SkiaSharp.SKData png = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            using FileStream file = File.Create(Path.Combine(output, $"workshop-materials-{width}.png"));
            png.SaveTo(file);
        }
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

    private static GameAssets InstalledAssets()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original weapon, kernel and initialization resources are required.");
        return new GameAssets(directory);
    }
}
