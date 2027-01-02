using System.Collections.Immutable;
using System.Text.Json;
using Albeoris.Games.FF8.KernelBin;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeWeaponShopTests
{
    private static string GameDirectory => TestResources.GameDirectory;

    [Fact]
    public void ExtendedMaterialSurvivesShopRestoreAndIsDebitedOnRemodel()
    {
        using IResourceSource source = GameDataSourceFactory.Open(GameDirectory);
        ResourceService resources = new(source);
        FF8Encoding encoding = FF8Encoding.CreateEuropean(FF8TextLanguage.EN);
        KernelData kernel = KernelData.ReadFromArray(resources.Read(new ResourceKey("main/kernel.bin")), encoding);
        kernel.FieldItems.AddRange(Enumerable.Repeat(kernel.FieldItems[0], 3));
        byte[] items = resources.Read(new ResourceKey("menu/mitem.bin"));
        Array.Resize(ref items, 256 * 4);
        byte[] recipes = resources.Read(new ResourceKey("menu/mwepon.bin"));
        recipes[12 + 6] = 201;
        recipes[12 + 7] = 1;
        ResourceService selectedResources = new(source);
        selectedResources.Prepare(null, encodedResources:
        [
            new EncodedResource(new ResourceKey("main/kernel.bin"), "bin", 1, "fixture", kernel.WriteToArray(encoding)),
            new EncodedResource(new ResourceKey("menu/mitem.bin"), "bin", 1, "fixture", items),
            new EncodedResource(new ResourceKey("menu/mwepon.bin"), "bin", 1, "fixture", recipes)
        ]).Commit();
        using GameAssets assets = new(GameDirectory, resources: selectedResources);
        NativeWeaponShopDefinitions definitions = assets.ReadNativeWeaponShopDefinitions();
        Assert.Equal(202, definitions.ItemRecordCount);
        Assert.Equal(new NativeItemStock(201, 1), definitions.Recipes[1].Materials[1]);
        NativeEconomy economy = EconomyWithMaterials(assets, definitions, 1);
        var opened = NativeWeaponShopTransaction.Begin(34, definitions, economy, assets.ReadNewGameCharacterVitals(), assets.ReadNewGameWeaponRecipes());
        NativeWeaponShopTransaction restored = JsonSerializer.Deserialize<NativeWeaponShopTransaction>(JsonSerializer.Serialize(opened.Shop))!;
        Assert.Contains((byte)0xC1, restored.AvailableRecipes);
        Assert.Equal(100, restored.Counts[201]);
        Assert.Throws<InvalidDataException>(() => (restored with { Counts = restored.Counts.Take(200).ToImmutableArray() }).Validate());
        Assert.Throws<InvalidDataException>(() => (restored.Definitions with { ItemRecordCount = 201 }).Validate());
        var remodeled = restored.Remodel(1, opened.Vitals, opened.Recipes, out bool accepted);
        Assert.True(accepted);
        Assert.Equal(99, remodeled.Shop.Counts[201]);
        Assert.Contains(new NativeItemStock(201, 99), remodeled.Shop.Commit(opened.Economy).Items);
    }

    [Fact]
    public void Workshop_charges_and_upgrades_the_selected_foreign_weapon_instance()
    {
        using GameAssets assets = new(GameDirectory);
        NativeWeaponShopDefinitions definitions = assets.ReadNativeWeaponShopDefinitions();
        NativeEconomy economy = EconomyWithMaterials(assets, definitions, 1);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().DeepCopy();
        vitals.Records[4] = vitals.Records[4] with { MemberFlags = (ushort)(vitals.Records[4].MemberFlags | 1) };
        BattleLoadoutDraft draft = new(null, [new(0, 6, []), new(4, vitals.GetBattleWeapon(4), [])], initialWeapons: [0]);
        draft.CreateWeapon(4, 0);
        int rinoaWeapon = draft.WeaponInstances!.GetEquipped(4)!.Id;
        var opened = NativeWeaponShopTransaction.Begin(34, definitions, economy, vitals, assets.ReadNewGameWeaponRecipes(), new() { WeaponUpgradeOrder = true }, draft.Overrides);
        var selected = opened.Shop.SelectCharacter(4, opened.Recipes);
        NativeWeaponShopTransaction restored = JsonSerializer.Deserialize<NativeWeaponShopTransaction>(JsonSerializer.Serialize(selected.Shop))!;
        Assert.Equal(0, restored.EquippedWeapon(opened.Vitals));
        Assert.All(restored.AvailableRecipes, offer => Assert.Equal(0, definitions.Recipes[offer & 0x3F].Character));
        Assert.True(restored.MissingPreviousUpgrade(2));
        var remodeled = restored.Remodel(1, opened.Vitals, selected.Recipes, out bool accepted);
        Assert.True(accepted);
        Assert.Equal(vitals.Records[4].Weapon, remodeled.Vitals.Records[4].Weapon);
        Assert.Equal(restored.Gil - restored.Price(1), remodeled.Shop.Gil);
        BattleLoadoutOverrides saved = draft.Overrides.RemodelEquippedWeapon(4, 0, 1);
        Assert.Equal(rinoaWeapon, saved.WeaponInstances!.GetEquipped(4)!.Id);
        Assert.Equal(1, saved.ResolveWeaponId(4));
        Assert.Equal(6, saved.ResolveWeaponId(0));
        Assert.Throws<InvalidDataException>(() => saved.RemodelEquippedWeapon(4, 0, 1));
    }

    [Fact]
    public void AuthenticWeaponsRetain33RowsAndGenuineNonzeroRecipeWord()
    {
        using GameAssets assets = new(GameDirectory);
        NativeWeaponShopDefinitions definitions = assets.ReadNativeWeaponShopDefinitions();
        Assert.Equal("BB9B499DDE640362F8A16A76534E3FFFD695B2F3C58A73CB65EDC16500BD3BA8", definitions.RecipeHash);
        Assert.Equal(33, definitions.Recipes.Length);
        Assert.Equal("Revolver", definitions.Recipes[0].Name);
        Assert.Equal("Lion Heart", definitions.Recipes[6].Name);
        Assert.Equal(0, definitions.Recipes[0].Character);
        Assert.Equal(6, definitions.Recipes[28].Character);
        Assert.Equal(7, definitions.Recipes[29].Character);
        Assert.Equal(8, definitions.Recipes[30].Character);
        Assert.Equal(new NativeItemStock(109, 6), definitions.Recipes[0].Materials[0]);
        Assert.Equal(new NativeItemStock(118, 2), definitions.Recipes[0].Materials[1]);
        Assert.Equal(0x01088881u, assets.ReadNewGameWeaponRecipes().Bits);
        Assert.Equal(21, definitions.ArgumentMap[34]);
        var saved = JsonSerializer.SerializeToNode(definitions)!.AsObject();
        saved.Remove(nameof(NativeWeaponShopDefinitions.ItemRecordCount));
        NativeWeaponShopDefinitions restored = saved.Deserialize<NativeWeaponShopDefinitions>()!;
        restored.Validate();
        Assert.Equal(199, restored.ItemRecordCount);
    }

    [Fact]
    public void ConstructorAndCancelPreserveWeaponsMembershipAndSeparateGilBanks()
    {
        using GameAssets assets = new(GameDirectory);
        NativeCharacterVitals original = assets.ReadNewGameCharacterVitals();
        NativeEconomy economy = assets.ReadNewGameEconomy();
        NativeWeaponRecipes recipes = assets.ReadNewGameWeaponRecipes();
        var prepared = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), economy, original, recipes);
        Assert.Equal(0, prepared.Shop.SelectedCharacter);
        Assert.Equal(1, prepared.Shop.EligibleMask);
        Assert.Contains((byte)0x40, prepared.Shop.AvailableRecipes);
        Assert.Equal(100u, prepared.Shop.Price(0));
        Assert.Equal(original.CombatParty, prepared.Vitals.CombatParty);
        Assert.Equal(original.Records.Select(row => row.Weapon), prepared.Vitals.Records.Select(row => row.Weapon));
        Assert.Equal(original.Records.Select(row => row.MemberFlags), prepared.Vitals.Records.Select(row => row.MemberFlags));
        Assert.All(prepared.Vitals.Records, row => Assert.Equal(row.HitPoints.Maximum, row.HitPoints.Minimum));
        Assert.Equal(9999, original.Records[7].HitPoints.Maximum);
        Assert.True(prepared.Vitals.Records[7].HitPoints.Maximum < 9999);
        NativeEconomy committed = prepared.Shop.Commit(prepared.Economy);
        Assert.Equal(economy.Gil, committed.Gil);
        Assert.Equal(economy.PastGil, committed.PastGil);
        Assert.Equal(economy.EventBankGil72, committed.EventBankGil72);
        Assert.Equal(economy.EventBankPastGil76, committed.EventBankPastGil76);
        Assert.Equal(prepared.Economy.Items, committed.Items);
        NativeWeaponShopTransaction restored = JsonSerializer.Deserialize<NativeWeaponShopTransaction>(JsonSerializer.Serialize(prepared.Shop))!;
        Assert.Equal(JsonSerializer.Serialize(committed), JsonSerializer.Serialize(restored.Commit(prepared.Economy)));
    }

    [Fact]
    public void EntryDiscoversAffordableMaterialRecipeWithoutUpgradeOrHistoryRng()
    {
        using GameAssets assets = new(GameDirectory);
        NativeWeaponShopDefinitions definitions = assets.ReadNativeWeaponShopDefinitions();
        NativeEconomy economy = assets.ReadNewGameEconomy().DeepCopy();
        economy.Items[0] = new(66, 1);
        economy.Items[1] = new(118, 4);
        NativeWeaponRecipes recipes = assets.ReadNewGameWeaponRecipes();
        Assert.Equal(0u, recipes.Bits & 2);
        var prepared = NativeWeaponShopTransaction.Begin(34, definitions, economy, assets.ReadNewGameCharacterVitals(), recipes);
        Assert.Equal(2u, prepared.Recipes.Bits & 2);
        Assert.Contains((byte)0xC1, prepared.Shop.AvailableRecipes);
        Assert.Equal(0u, recipes.Bits & 2);
        Assert.Equal(economy.Items, prepared.Economy.Items);
        Assert.Equal(economy.Gil, prepared.Shop.Gil);
        Assert.Equal(0, prepared.Vitals.Records[0].Weapon);
        Assert.Equal(1, prepared.Shop.Counts[66]);
        Assert.Equal(4, prepared.Shop.Counts[118]);
        var poor = NativeWeaponShopTransaction.Begin(34, definitions, economy with { Gil = 199 }, assets.ReadNewGameCharacterVitals(), recipes);
        Assert.Equal(0u, poor.Recipes.Bits & 2);
        Assert.DoesNotContain((byte)0xC1, poor.Shop.AvailableRecipes);
    }

    [Theory]
    [InlineData(100, 0x0300)]
    [InlineData(150, 0x0200)]
    [InlineData(300, 0x0000)]
    [InlineData(0, 0x0001)]
    public void PreviewUsesNativeSignedThresholdStatusWrite(int hp, int expected)
    {
        using GameAssets assets = new(GameDirectory);
        NativeCharacterVitals original = assets.ReadNewGameCharacterVitals().DeepCopy();
        original.Records[0] = original.Records[0] with { HitPoints = new((ushort)hp, (ushort)hp), Status = 0xFFFD };
        int maximum = original.Definitions.CharacterMaximum(original.Records[0]);
        Assert.Equal(486, maximum);
        NativeCharacterVitals next = original.PreviewWeaponShopRow(0, 6);
        ushort cleared = (ushort)(0xFFFD & 0xFCFE);
        Assert.Equal(hp == 0 ? (ushort)1 : (ushort)(cleared | expected), next.Records[0].Status);
        Assert.Equal(original.Records[0].MemberFlags, next.Records[0].MemberFlags);
        Assert.Equal(original.Records[0].Weapon, next.Records[0].Weapon);
    }

    [Fact]
    public void RemodelConsumesLocalMaterialsEquipsImmediatelyAndCommitsOnlyOnExit()
    {
        using GameAssets assets = new(GameDirectory);
        NativeEconomy economy = assets.ReadNewGameEconomy().DeepCopy();
        economy.Items[0] = new(66, 1);
        economy.Items[1] = new(118, 4);
        var prepared = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), economy, assets.ReadNewGameCharacterVitals(), assets.ReadNewGameWeaponRecipes());
        var remodeled = prepared.Shop.Remodel(1, prepared.Vitals, prepared.Recipes, out bool accepted);
        Assert.True(accepted);
        Assert.Equal(1, remodeled.Vitals.Records[0].Weapon);
        Assert.Equal(0, prepared.Vitals.Records[0].Weapon);
        Assert.Equal(prepared.Shop.Gil - prepared.Shop.Price(1), remodeled.Shop.Gil);
        Assert.Equal(0, remodeled.Shop.Counts[66]);
        Assert.Equal(0, remodeled.Shop.Counts[118]);
        Assert.Equal(economy.Gil, prepared.Economy.Gil);
        Assert.Equal(1, prepared.Shop.Counts[66]);
        Assert.Contains((byte)0x41, remodeled.Shop.AvailableRecipes);
        var rejected = remodeled.Shop.Remodel(1, remodeled.Vitals, remodeled.Recipes, out accepted);
        Assert.False(accepted);
        Assert.Same(remodeled.Shop, rejected.Shop);
        NativeWeaponShopTransaction restored = JsonSerializer.Deserialize<NativeWeaponShopTransaction>(JsonSerializer.Serialize(remodeled.Shop))!;
        NativeEconomy committed = restored.Commit(prepared.Economy);
        Assert.Equal(remodeled.Shop.Gil, committed.Gil);
        Assert.DoesNotContain(committed.Items, item => item.ItemId is 66 or 118);
        Assert.Equal(economy.PastGil, committed.PastGil);
    }

    [Fact]
    public void CharacterSelectionUsesPhysicalRowsAndRejectsAnotherCharactersRecipe()
    {
        using GameAssets assets = new(GameDirectory);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().DeepCopy();
        vitals.Records[1] = vitals.Records[1] with { MemberFlags = (ushort)(vitals.Records[1].MemberFlags | 1) };
        var prepared = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), assets.ReadNewGameEconomy(), vitals, assets.ReadNewGameWeaponRecipes());
        var selected = prepared.Shop.SelectCharacter(1, prepared.Recipes);
        Assert.Equal(1, selected.Shop.SelectedCharacter);
        Assert.NotEmpty(selected.Shop.AvailableRecipes);
        Assert.All(selected.Shop.AvailableRecipes, offer => Assert.Equal(1, selected.Shop.Definitions.Recipes[offer & 0x3F].Character));
        selected.Shop.Remodel(0, prepared.Vitals, selected.Recipes, out bool accepted);
        Assert.False(accepted);
        Assert.Throws<ArgumentOutOfRangeException>(() => prepared.Shop.SelectCharacter(6, prepared.Recipes));
    }

    [Fact]
    public void RemodelUsesDiscountButAdmissionStillRequiresBaseFeeAndRejectsEquippedRecipe()
    {
        using GameAssets assets = new(GameDirectory);
        NativeEconomy economy = assets.ReadNewGameEconomy().DeepCopy();
        economy.Items[0] = new(66, 2);
        economy.Items[1] = new(118, 8);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().DeepCopy();
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Flags = 1, LearnedBank = new(0, 1UL << (92 - 64)) };
        var prepared = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), economy with { Gil = 200 }, vitals, assets.ReadNewGameWeaponRecipes());
        Assert.Equal(150u, prepared.Shop.Price(1));
        var remodeled = prepared.Shop.Remodel(1, prepared.Vitals, prepared.Recipes, out bool accepted);
        Assert.True(accepted);
        Assert.Equal(50u, remodeled.Shop.Gil);
        NativeWeaponShopTransaction funded = remodeled.Shop with { Gil = 200, AvailableRecipes = prepared.Shop.AvailableRecipes };
        var repeated = funded.Remodel(1, remodeled.Vitals, remodeled.Recipes, out accepted);
        Assert.False(accepted);
        Assert.Same(funded, repeated.Shop);
        var poor = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), economy with { Gil = 199 }, vitals, assets.ReadNewGameWeaponRecipes());
        poor.Shop.Remodel(1, poor.Vitals, poor.Recipes, out accepted);
        Assert.False(accepted);
    }

    [Fact]
    public void AmbiguousNativeHpStatusRefusesBeforeAnyInputOwnerMutation()
    {
        using GameAssets assets = new(GameDirectory);
        NativeCharacterVitals original = assets.ReadNewGameCharacterVitals().DeepCopy();
        original.Records[0] = original.Records[0] with { HitPoints = new(0, 100) };
        string before = JsonSerializer.Serialize(original);
        Assert.Throws<NotSupportedException>(() => NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), assets.ReadNewGameEconomy(), original, assets.ReadNewGameWeaponRecipes()));
        Assert.Equal(before, JsonSerializer.Serialize(original));
        Assert.Throws<NotSupportedException>(() => NativeWeaponShopTransaction.Begin(0, assets.ReadNativeWeaponShopDefinitions(), assets.ReadNewGameEconomy(), assets.ReadNewGameCharacterVitals(), assets.ReadNewGameWeaponRecipes()));
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    public void OptionalRulesCombineExistingRecipeKnowledgeWithPreviousOwnership(bool magazine, bool order, bool known, bool expected)
    {
        using GameAssets assets = new(GameDirectory);
        NativeWeaponShopDefinitions definitions = assets.ReadNativeWeaponShopDefinitions();
        NativeEconomy economy = EconomyWithMaterials(assets, definitions, 2);
        NativeWeaponRecipes recipes = assets.ReadNewGameWeaponRecipes() with { Bits = known ? 1u << 2 : 0u, MagazineRecipeBits = known ? 1u << 2 : 0u };
        GameplayPreferences preferences = new() { WeaponMagazineRequired = magazine, WeaponUpgradeOrder = order };
        var prepared = NativeWeaponShopTransaction.Begin(34, definitions, economy, assets.ReadNewGameCharacterVitals(), recipes, preferences);
        Assert.Equal(expected, prepared.Shop.AvailableRecipes.Any(offer => (offer & 0x3F) == 2 && (offer & 0x80) != 0));
        Assert.Equal(order, prepared.Shop.MissingPreviousUpgrade(2));
        Assert.Equal(known || !magazine, (prepared.Recipes.Bits & 1u << 2) != 0);
        NativeWeaponShopTransaction forged = prepared.Shop with { SelectedCharacter = 0, EligibleMask = 1, AvailableRecipes = [(byte)0xC2] };
        forged.Remodel(2, prepared.Vitals, prepared.Recipes, out bool accepted);
        Assert.Equal(expected, accepted);
    }

    [Fact]
    public void DisabledRulesStillRecordObtainedWeaponsAcrossDowngradeAndSerialization()
    {
        using GameAssets assets = new(GameDirectory);
        NativeWeaponShopDefinitions definitions = assets.ReadNativeWeaponShopDefinitions();
        NativeEconomy economy = EconomyWithMaterials(assets, definitions, 0, 1, 2);
        var prepared = NativeWeaponShopTransaction.Begin(34, definitions, economy, assets.ReadNewGameCharacterVitals(), assets.ReadNewGameWeaponRecipes());
        var upgraded = prepared.Shop.Remodel(1, prepared.Vitals, prepared.Recipes, out bool accepted);
        Assert.True(accepted);
        var downgraded = upgraded.Shop.Remodel(0, upgraded.Vitals, upgraded.Recipes, out accepted);
        Assert.True(accepted);
        Assert.Equal(0, downgraded.Vitals.Records[0].Weapon);
        NativeWeaponRecipes recipes = JsonSerializer.Deserialize<NativeWeaponRecipes>(JsonSerializer.Serialize(downgraded.Recipes))!;
        Assert.Equal(3u, recipes.ObtainedWeaponsBits & 3u);
        var strict = NativeWeaponShopTransaction.Begin(34, definitions, downgraded.Shop.Commit(economy), downgraded.Vitals, recipes, new GameplayPreferences { WeaponUpgradeOrder = true, WeaponMagazineRequired = true });
        NativeWeaponShopTransaction restored = JsonSerializer.Deserialize<NativeWeaponShopTransaction>(JsonSerializer.Serialize(strict.Shop))!;
        Assert.True(restored.WeaponUpgradeOrder);
        Assert.True(restored.WeaponMagazineRequired);
        Assert.False(restored.MissingPreviousUpgrade(2));
        restored.Remodel(2, strict.Vitals, strict.Recipes, out accepted);
        Assert.False(accepted);
    }

    [Fact]
    public void LegacyRecipeStateDefaultsHistoryAndLearnsOnlyEquippedWeapons()
    {
        using GameAssets assets = new(GameDirectory);
        NativeWeaponRecipes original = assets.ReadNewGameWeaponRecipes();
        string legacy = $$"""{"InitOutSha256":"{{original.InitOutSha256}}","Bits":{{original.Bits}}}""";
        NativeWeaponRecipes recipes = JsonSerializer.Deserialize<NativeWeaponRecipes>(legacy)!;
        Assert.Equal(0u, recipes.ObtainedWeaponsBits);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().DeepCopy();
        vitals.Records[0] = vitals.Records[0] with { Weapon = 1 };
        var prepared = NativeWeaponShopTransaction.Begin(34, assets.ReadNativeWeaponShopDefinitions(), assets.ReadNewGameEconomy(), vitals, recipes, new GameplayPreferences { WeaponUpgradeOrder = true });
        Assert.NotEqual(0u, prepared.Recipes.ObtainedWeaponsBits & 2u);
        Assert.Equal(0u, prepared.Recipes.ObtainedWeaponsBits & 4u);
        Assert.False(prepared.Shop.MissingPreviousUpgrade(2));
    }

    [Fact]
    public void MagazineRuleRejectsPreviouslyDiscoveredRecipeUntilItsMagazinePageIsRead()
    {
        using GameAssets assets = new(GameDirectory);
        NativeWeaponShopDefinitions definitions = assets.ReadNativeWeaponShopDefinitions();
        NativeEconomy economy = EconomyWithMaterials(assets, definitions, 1);
        NativeWeaponRecipes original = assets.ReadNewGameWeaponRecipes();
        var discovered = NativeWeaponShopTransaction.Begin(34, definitions, economy, assets.ReadNewGameCharacterVitals(), original);
        var strict = NativeWeaponShopTransaction.Begin(34, definitions, economy, discovered.Vitals, discovered.Recipes, new GameplayPreferences { WeaponMagazineRequired = true });
        Assert.Contains((byte)0x41, strict.Shop.AvailableRecipes);
        Assert.True(strict.Shop.MissingMagazine(1));
        var selected = strict.Shop.SelectCharacter(0, strict.Recipes);
        Assert.DoesNotContain((byte)0xC1, selected.Shop.AvailableRecipes);
        NativeWeaponShopTransaction forged = selected.Shop with { AvailableRecipes = [(byte)0xC1] };
        var rejected = forged.Remodel(1, strict.Vitals, selected.Recipes, out bool accepted);
        Assert.False(accepted);
        Assert.Same(strict.Vitals, rejected.Vitals);
        Assert.Equal(forged.Gil, rejected.Shop.Gil);
        Assert.Equal(forged.Counts, rejected.Shop.Counts);
        NativeWeaponRecipes legacy = JsonSerializer.Deserialize<NativeWeaponRecipes>($$"""{"InitOutSha256":"{{original.InitOutSha256}}","Bits":{{discovered.Recipes.Bits}}}""")!;
        Assert.Equal(0u, legacy.MagazineRecipeBits);
        var reopened = NativeWeaponShopTransaction.Begin(34, definitions, economy, strict.Vitals, legacy, new() { WeaponMagazineRequired = true });
        Assert.DoesNotContain((byte)0xC1, reopened.Shop.AvailableRecipes);
        NativeMagazinePage page = new(178, 4, 1, 255, 255, []);
        NativeWeaponRecipes learned = page.View(economy.AddItem(178, 1, out _), strict.Recipes, null).Recipes!;
        learned = JsonSerializer.Deserialize<NativeWeaponRecipes>(JsonSerializer.Serialize(learned))!;
        Assert.Equal(2u, learned.MagazineRecipeBits);
        var unlocked = NativeWeaponShopTransaction.Begin(34, definitions, economy, strict.Vitals, learned, new() { WeaponMagazineRequired = true });
        Assert.Contains((byte)0xC1, unlocked.Shop.AvailableRecipes);
        Assert.False(unlocked.Shop.MissingMagazine(1));
        NativeWeaponShopTransaction restored = JsonSerializer.Deserialize<NativeWeaponShopTransaction>(JsonSerializer.Serialize(unlocked.Shop))!;
        Assert.False(restored.MissingMagazine(1));
        unlocked.Shop.Remodel(1, unlocked.Vitals, unlocked.Recipes, out accepted);
        Assert.True(accepted);
        var disabled = NativeWeaponShopTransaction.Begin(34, definitions, economy, strict.Vitals, strict.Recipes);
        Assert.Contains((byte)0xC1, disabled.Shop.AvailableRecipes);
        Assert.Equal(0u, disabled.Recipes.MagazineRecipeBits);
        var unread = NativeWeaponShopTransaction.Begin(34, definitions, economy, discovered.Vitals, original, new GameplayPreferences { WeaponMagazineRequired = true });
        Assert.DoesNotContain(unread.Shop.AvailableRecipes, offer => (offer & 0x3F) == 1);
        Assert.Equal(0u, unread.Recipes.Bits & 2u);
    }

    [Theory]
    [InlineData(false, 655350u)]
    [InlineData(true, 491512u)]
    public void WideRemodelPriceUsesBothRecipeBytesAndChecksFullFundsBeforeDiscount(bool haggle, uint price)
    {
        using GameAssets assets = new(GameDirectory);
        NativeWeaponShopDefinitions definitions = assets.ReadNativeWeaponShopDefinitions();
        NativeWeaponRecipe recipe = definitions.Recipes[1];
        recipe = recipe with { CostBase = 255, RecipeWords = recipe.RecipeWords.SetItem(2, 255).SetItem(3, 255) };
        definitions = definitions with { Recipes = definitions.Recipes.SetItem(1, recipe) };
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().DeepCopy();
        NativeGuardianForceVital guardian = vitals.GuardianForces[0];
        if (haggle)
        {
            vitals.GuardianForces[0] = guardian with { Flags = 1, LearnedBank = new(0, 1UL << (92 - 64)) };
        }
        NativeWeaponRecipes recipes = assets.ReadNewGameWeaponRecipes();
        NativeEconomy money = EconomyWithMaterials(assets, definitions, 1) with { Gil = 655350 };
        NativeMenuRules policy = new() { WideWeaponRemodelPrice = true };
        var original = NativeWeaponShopTransaction.Begin(34, definitions, money, vitals, recipes);
        Assert.Equal(haggle ? 1912u : 2550u, original.Shop.Price(1));
        var poor = NativeWeaponShopTransaction.Begin(34, definitions, money with { Gil = 655349 }, vitals, recipes, menuRules: policy);
        Assert.Equal(0u, poor.Recipes.Bits & 2u);
        Assert.DoesNotContain(poor.Shop.AvailableRecipes, offer => (offer & 0x3F) == 1);
        var opened = NativeWeaponShopTransaction.Begin(34, definitions, money, vitals, recipes, menuRules: policy);
        Assert.Contains((byte)0xC1, opened.Shop.AvailableRecipes);
        var selected = opened.Shop.SelectCharacter(0, opened.Recipes);
        NativeWeaponShopTransaction resumed = JsonSerializer.Deserialize<NativeWeaponShopTransaction>(JsonSerializer.Serialize(selected.Shop))!;
        Assert.Equal(price, resumed.Price(1));
        (resumed with { Gil = 655349 }).Remodel(1, opened.Vitals, selected.Recipes, out bool poorAccepted);
        Assert.False(poorAccepted);
        var bought = resumed.Remodel(1, opened.Vitals, selected.Recipes, out bool accepted);
        Assert.True(accepted);
        Assert.Equal(money.Gil - price, bought.Shop.Gil);
    }

    private static NativeEconomy EconomyWithMaterials(GameAssets assets, NativeWeaponShopDefinitions definitions, params int[] recipeIds)
    {
        NativeEconomy economy = assets.ReadNewGameEconomy().DeepCopy() with { Gil = 100000 };
        byte[] items = recipeIds.SelectMany(id => definitions.Recipes[id].Materials).Where(material => material.ItemId != 0).Select(material => material.ItemId).Distinct().ToArray();
        Array.Fill(economy.Items, new NativeItemStock(0, 0));
        for (int slot = 0; slot < items.Length; slot++)
        {
            economy.Items[slot] = new NativeItemStock(items[slot], 100);
        }
        return economy;
    }

}
