using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class NativeMagicRefinementMenuTests(SharedInstalledBattleResourceFixture shared) : IClassFixture<SharedInstalledBattleResourceFixture>
{
    [Theory]
    [InlineData((byte)33, false)]
    [InlineData((byte)35, false)]
    [InlineData((byte)33, true)]
    [InlineData((byte)35, true)]
    public void Mounted_recovery_refinement_uses_selected_stock_mode_and_plays_success(byte ingredient, bool sharedStock)
    {
        string directory = TestResources.GameDirectory;
        InstalledBattleResourceFixture fixture = shared.Value;
        using GameAssets assets = new(directory, resources: fixture.Host.Resources);
        ExerciseRecoveryRefinement(assets, ingredient, requireCuraga: ingredient == 35, sharedStock);
    }

    [Fact]
    public void Stock_source_tents_refine_to_100_curagas_then_another_recipient()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        ExerciseRecoveryRefinement(assets, 33, requireCuraga: true);
    }

    private static void ExerciseRecoveryRefinement(GameAssets assets, byte ingredient, bool requireCuraga, bool shared = false)
    {
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        LiveMenuCatalog names = LiveMenuCatalog.ReadInstalled(assets);
        var recipes = Enumerable.Range(97, 19).Select(id => (Id: id, Ability: definitions.Ability(id))).Where(entry => entry.Ability.Kind == 0).SelectMany(entry => Enumerable.Range(entry.Ability.First, entry.Ability.Last - entry.Ability.First + 1).Select(index => (AbilityId: entry.Id, Index: index, Recipe: definitions.RecipeOrNull(entry.Id, index)))).ToArray();
        var kernel = NativeMenuTables.Read(assets.Resources).Kernel;
        string? RawItemName(byte item) => item < NativeShopDefinitionReader.FirstFieldItemId ? kernel.BattleItems[item].Name : kernel.FieldItems[item - NativeShopDefinitionReader.FirstFieldItemId].Name;
        TestContext.Current.TestOutputHelper!.WriteLine("Refinement source: " + assets.Resources.Get(new("menu/mngrp.bin")).Provenance);
        foreach (var entry in recipes.Where(entry => entry.Recipe is { } value && (value.Ingredient is 33 or 35 || value.Output == 23)))
        {
            NativeRefinementRecipe value = entry.Recipe!;
            TestContext.Current.TestOutputHelper!.WriteLine($"{entry.AbilityId}:{entry.Index}: {value.IngredientCount} {RawItemName(value.Ingredient)} ({value.Ingredient}) -> {value.OutputCount} {kernel.MagicSpells[value.Output].Name} ({value.Output})");
        }
        var selected = Assert.Single(recipes, entry => entry.Recipe is { } value && value.Ingredient == ingredient && (!requireCuraga || value.Output == 23));
        NativeRefinementRecipe recipe = selected.Recipe!;
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().WithMemberFlags(1, true);
        vitals = vitals with { MagicSystem = vitals.MagicSystem with { SharedMagicStock = shared } };
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Flags = 1, LearnedBank = vitals.GuardianForces[0].LearnedBank.Add(selected.AbilityId) };
        vitals.Records[0].MagicInventory[0] = new(recipe.Output, 0);
        vitals.Records[1].MagicInventory[0] = new(recipe.Output, 0);
        NativeEconomy economy = assets.ReadNewGameEconomy();
        int batches = (100 + recipe.OutputCount - 1) / recipe.OutputCount;
        for (int slot = 0; slot < economy.Items.Length; slot++)
        {
            if (economy.Items[slot].ItemId == recipe.Ingredient)
            {
                economy.Items[slot] = new(0, 0);
            }
        }
        economy.Items[0] = new(recipe.Ingredient, checked((byte)((shared ? 1 : 2) * batches * recipe.IngredientCount)));
        MenuController menu = new(() =>
        {
            GameState state = new() { Scene = SceneKind.Field, CharacterVitals = vitals, Economy = economy };
            MenuData data = LiveMenuData.Build(state, catalog: names);
            NativeRefinementMenuProjection.Augment(data, state, definitions, names);
            return data;
        }, action =>
        {
            PlayerAction input = NativeRefinementMenuProjection.PlayerAction(action);
            (int index, int row) = NativeRefinementInput.Validate(input);
            NativeRefinementResult next = definitions.Refine(vitals, economy, null, input.Value, index, row, input.Quantity!.Value);
            vitals = next.Vitals;
            economy = next.Economy;
        });
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(assets.GameDirectory, "") { OutputFactory = () => new(mixer) };
        List<MenuSound> sounds = [];
        menu.SoundRequested += sounds.Add;
        menu.SoundRequested += audio.PlayUiSound;
        menu.Open("ability");
        menu.SelectEntry(menu.ScreenId, $"native-refinement-{selected.AbilityId}");
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry(menu.ScreenId, $"native-refine-{selected.AbilityId}-{selected.Index}");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(shared ? "ability-refine" : "ability-refine-target", menu.ScreenId);
        foreach (int row in shared ? new[] { 0 } : new[] { 0, 1 })
        {
            if (!shared)
            {
                menu.SelectEntry(menu.ScreenId, $"character-{row}");
                menu.Navigate(MenuInput.Confirm);
            }
            menu.SelectEntry(menu.ScreenId, batches.ToString());
            sounds.Clear();
            menu.Navigate(MenuInput.Confirm);
            Assert.Equal(MenuSound.RefinementComplete, Assert.Single(sounds));
            Assert.Null(audio.Error);
            short[] pcm = new short[44100];
            mixer.Render(pcm);
            Assert.Contains(pcm, sample => sample != 0);
            Assert.Equal(100, vitals.GetMagicCount(row, recipe.Output));
            if (row == 0 && !shared)
            {
                Assert.Equal("ability-refine-target", menu.ScreenId);
                Assert.False(Assert.Single(menu.Entries, entry => entry.Id == "character-0").Enabled);
            }
        }
        Assert.Equal("ability-recipes", menu.ScreenId);
        Assert.DoesNotContain(economy.Items, item => item.ItemId == recipe.Ingredient && item.Count > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mounted_magic_to_magic_refinement_uses_one_recipients_ingredient_and_output_stock(bool sharedStock)
    {
        using GameAssets assets = new(TestResources.GameDirectory, resources: shared.Value.Host.Resources);
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        int ability = Enumerable.Range(97, 19).First(id => definitions.Ability(id).Kind == 2);
        NativeRefinementAbility group = definitions.Ability(ability);
        int index = Enumerable.Range(group.First, group.Last - group.First + 1).First(i => definitions.RecipeOrNull(ability, i) is { } recipe && recipe.Ingredient != recipe.Output);
        NativeRefinementRecipe recipe = definitions.Recipe(ability, index);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().WithMemberFlags(1, true);
        vitals = vitals with { MagicSystem = vitals.MagicSystem with { SharedMagicStock = sharedStock } };
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Flags = 1, LearnedBank = vitals.GuardianForces[0].LearnedBank.Add(ability) };
        for (int row = 0; row < 2; row++)
        {
            Array.Fill(vitals.Records[row].MagicInventory, new NativeMagicStock(0, 0));
            vitals.Records[row].MagicInventory[0] = new(recipe.Ingredient, (byte)(row == 0 ? 100 : 60));
            vitals.Records[row].MagicInventory[1] = new(recipe.Output, (byte)(row == 0 ? 99 : 97));
        }
        NativeEconomy economy = assets.ReadNewGameEconomy();
        LiveMenuCatalog names = LiveMenuCatalog.ReadInstalled(assets);
        MenuController menu = new(() =>
        {
            GameState state = new() { Scene = SceneKind.Field, CharacterVitals = vitals, Economy = economy };
            MenuData data = LiveMenuData.Build(state, catalog: names);
            NativeRefinementMenuProjection.Augment(data, state, definitions, names);
            return data;
        }, action =>
        {
            PlayerAction input = NativeRefinementMenuProjection.PlayerAction(action);
            (int selectedIndex, int row) = NativeRefinementInput.Validate(input);
            NativeRefinementResult next = definitions.Refine(vitals, economy, null, input.Value, selectedIndex, row, input.Quantity!.Value);
            vitals = next.Vitals;
            economy = next.Economy;
        });
        menu.Open("ability");
        menu.SelectEntry(menu.ScreenId, $"native-refinement-{ability}");
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry(menu.ScreenId, $"native-refine-{ability}-{index}");
        menu.Navigate(MenuInput.Confirm);
        foreach (int row in sharedStock ? new[] { 0 } : new[] { 0, 1 })
        {
            int maximum = definitions.MaximumBatches(vitals, economy, null, ability, index, row);
            int previousIngredients = vitals.GetMagicCount(row, recipe.Ingredient);
            int previousOutput = vitals.GetMagicCount(row, recipe.Output);
            if (!sharedStock)
            {
                Assert.Equal("ability-refine-target", menu.ScreenId);
                menu.SelectEntry(menu.ScreenId, $"character-{row}");
                menu.Navigate(MenuInput.Confirm);
            }
            Assert.Equal("ability-refine", menu.ScreenId);
            UiView view = menu.BuildView();
            Assert.Contains(Labels(view.Root), text => text == "Available " + previousIngredients);
            Assert.Contains(Labels(view.Root), text => text == "Owned   " + previousOutput);
            menu.SelectEntry(menu.ScreenId, maximum.ToString());
            menu.Navigate(MenuInput.Confirm);
            Assert.Equal(100, vitals.GetMagicCount(row, recipe.Output));
            Assert.Equal(previousIngredients - maximum * recipe.IngredientCount, vitals.GetMagicCount(row, recipe.Ingredient));
            if (!sharedStock && row == 0)
            {
                Assert.Equal(60, vitals.GetMagicCount(1, recipe.Ingredient));
                Assert.Equal(97, vitals.GetMagicCount(1, recipe.Output));
                Assert.False(Assert.Single(menu.Entries, entry => entry.Id == "character-0").Enabled);
            }
        }
        Assert.Equal("ability-recipes", menu.ScreenId);
    }

    private static IEnumerable<string> Labels(UiElement element)
    {
        if (element is UiLabel label)
        {
            yield return label.Text;
        }
        foreach (string text in element.Children.SelectMany(Labels))
        {
            yield return text;
        }
    }

    [Fact]
    public void InstalledRecipeFlowsThroughLiveMenuAndRefreshesBothOwners()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original refinement resources are required.");
        using GameAssets assets = new(directory);
        NativeRefinementDefinitions recipes = assets.ReadNativeRefinementDefinitions();
        LiveMenuCatalog names = LiveMenuCatalog.ReadInstalled(assets);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        NativeGuardianForceVital gf = vitals.GuardianForces[0];
        vitals.GuardianForces[0] = gf with { Flags = (byte)(gf.Flags | 1), LearnedBank = gf.LearnedBank with { High = gf.LearnedBank.High | (1UL << (97 - 64)) } };
        vitals.Records[0].MagicInventory[0] = new(8, 90);
        NativeEconomy economy = assets.ReadNewGameEconomy();
        economy.Items[0] = new(128, 2);
        NativeCharacterVitals hidden = vitals.WithMemberFlags(7, false);
        Assert.Throws<InvalidOperationException>(() => NativeMagicMenuInput.Apply(hidden, new PlayerAction(PlayerActionKind.TransferMagic, 1, "0:8:7")));
        NativeCharacterVital[] guestRecords = hidden.Records.ToArray();
        guestRecords[7] = guestRecords[7] with { CharacterId = 9 };
        NativeCharacterVitals guest = hidden with { Records = guestRecords, DreamEnabled = true };
        Assert.False(guest.IsMenuCharacterAvailable(7, NativeWorldControlState.CreateNewGame()));
        Assert.True(guest.IsMenuCharacterAvailable(7, NativeWorldControlState.CreateNewGame().WithGuestMember(9, true)));
        List<PlayerAction> inputs = [];
        MenuController controller = new(() =>
        {
            GameState state = new() { Scene = SceneKind.Field, CharacterVitals = vitals, Economy = economy };
            MenuData data = LiveMenuData.Build(state, catalog: names);
            NativeRefinementMenuProjection.Augment(data, state, recipes, names);
            return data;
        }, action =>
        {
            PlayerAction input = NativeRefinementMenuProjection.PlayerAction(action);
            inputs.Add(input);
            (int recipe, int row) = NativeRefinementInput.Validate(input);
            NativeRefinementResult next = recipes.Refine(vitals, economy, null, input.Value, recipe, row, input.Quantity!.Value);
            vitals = next.Vitals;
            economy = next.Economy;
        });
        controller.Open("ability-refine");
        controller.Execute(new MenuAction("select-recipe", "native-refine-97-0"));
        controller.Navigate(MenuInput.Confirm);
        PlayerAction request = Assert.Single(inputs);
        Assert.Equal("0:0", request.Text);
        Assert.Equal(97, request.Value);
        Assert.Equal(1, request.Quantity);
        Assert.Equal(100, vitals.Records[0].MagicInventory.Single(stock => stock.SpellId == 8).Count);
        Assert.Equal(new NativeItemStock(128, 1), economy.Items[0]);
        Assert.All(controller.Entries, entry => Assert.False(entry.Enabled));
        controller.Navigate(MenuInput.Confirm);
        Assert.Single(inputs);
        NativeCharacterVitals restored = JsonSerializer.Deserialize<NativeCharacterVitals>(JsonSerializer.Serialize(vitals))!;
        restored.Validate();
        Assert.Equal(vitals.Records[0], restored.Records[0]);
    }

    [Theory]
    [InlineData("97:0", "8", "1")]
    [InlineData("96:0", "0", "1")]
    [InlineData("97:256", "0", "1")]
    [InlineData("97:0", "0", "0")]
    [InlineData("97:0", "0", "101")]
    public void InvalidRefinementInputCannotReachAnOwner(string recipe, string character, string batches)
    {
        Assert.Throws<ArgumentException>(() => NativeRefinementInput.Validate(NativeRefinementMenuProjection.PlayerAction(new MenuAction("native-refine", recipe, character, batches))));
    }
}
