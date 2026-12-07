using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.KernelBin;
using Albeoris.Games.FF8.Msd;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeDrawPointCatalogTests
{
    private static GameAssets Assets() => new(TestResources.GameDirectory);

    [Fact]
    public void ExpandedKernelPreservesCommandMappingAndSupportsNewByteEncodedStock()
    {
        using GameAssets assets = Assets();
        FF8Encoding encoding = FF8Encoding.CreateEuropean(FF8TextLanguage.EN);
        KernelData kernel = KernelData.ReadFromArray(assets.ReadResource(new("main/kernel.bin")), encoding);
        var appended = kernel.MagicSpells[1];
        kernel.MagicSpells.Add(appended);
        byte[] selected = kernel.WriteToArray(encoding);
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(assets.Resources);
        NativeDrawPointCatalog original = assets.ReadNativeDrawPointCatalog();
        NativeDrawPointCatalog expanded = NativeDrawPointCatalogReader.Read(memory, selected, language: "en");
        Assert.Equal(original.CommandIds.ToArray(), expanded.CommandIds.ToArray());
        Assert.Equal(appended.Name, expanded.MagicNames[57]);
        Assert.Contains(appended.Name!, expanded.FormatMessage(2, 57), StringComparison.Ordinal);

        NativeCharacterVitals stock = NativeCharacterInitialization.Read(assets.ReadResource(new("main/init.out")), selected);
        JsonNode legacy = JsonNode.Parse(JsonSerializer.Serialize(stock))!;
        JsonObject system = (JsonObject)legacy[nameof(NativeCharacterVitals.MagicSystem)]!;
        byte[] history = new byte[NativeMagicStock.OriginalKernelRecordCount];
        history[56] = 1;
        string encodedHistory = Convert.ToBase64String(history);
        system[nameof(MagicSystemState.HistoriesInitialized)] = true;
        system[nameof(MagicSystemState.InfiniteMagic)] = true;
        system[nameof(MagicSystemState.SharedFieldMasks)] = encodedHistory;
        system[nameof(MagicSystemState.SharedBattleMasks)] = encodedHistory;
        system[nameof(MagicSystemState.PersonalFieldMasks)] = new JsonArray(stock.Records.Select(_ => JsonValue.Create(encodedHistory)).ToArray());
        system[nameof(MagicSystemState.PersonalBattleMasks)] = new JsonArray(stock.Records.Select(_ => JsonValue.Create(encodedHistory)).ToArray());
        stock = legacy.Deserialize<NativeCharacterVitals>()!;
        Assert.Equal(1, stock.MagicSystem.PersonalFieldMasks[0][56]);
        Assert.Equal(0, stock.MagicSystem.PersonalFieldMasks[0][57]);
        stock = stock.AddMagicUnit(0, 57, out int result);
        Assert.Equal(0, result);
        Assert.Equal(1, stock.GetMagicCount(0, 57));
        Assert.Same(stock, stock.AddMagicUnit(0, 58, out result));
        Assert.Equal(2, result);
        stock = MagicCastingService.Commit(MagicCastingService.Reserve(stock, 0, 57, MagicCastContext.Field, "selected-spell"), "selected-spell");
        NativeCharacterVitals restored = JsonSerializer.Deserialize<NativeCharacterVitals>(JsonSerializer.Serialize(stock))!;
        restored.Validate();
        Assert.Equal(1, restored.GetMagicCount(0, 57));
        Assert.Equal(1, restored.MagicSystem.PersonalFieldMasks[0][57]);
        Assert.Throws<ArgumentOutOfRangeException>(() => restored.ChangeMagicStock(0, 64, 1, MagicOperationReason.DrawPoint, out _));
        BattleNativePlayerStatRules rules = new BattlePlayerStatReader(selected).ReadRules(restored, 0);
        Assert.Equal(expanded.MagicNames.Length, rules.MagicRecords.Length);

        int nextSection = BinaryPrimitives.ReadInt32LittleEndian(selected.AsSpan(12));
        BinaryPrimitives.WriteInt32LittleEndian(selected.AsSpan(12), nextSection - 1);
        Assert.Throws<InvalidDataException>(() => NativeDrawPointCatalogReader.Read(memory, selected, language: "en"));
    }

    [Fact]
    public void ExternalExpandedKernelAndScanTablesResolveThroughNormalReaders()
    {
        string? fixture = Environment.GetEnvironmentVariable("MEMORIA_FF8_EXPANDED_RESOURCE_FIXTURE");
        Assert.SkipUnless(fixture is not null && Directory.Exists(fixture), "Set MEMORIA_FF8_EXPANDED_RESOURCE_FIXTURE to an external expanded kernel and Scan fixture directory.");
        using GameAssets assets = Assets();
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(assets.Resources);
        byte[] kernel = File.ReadAllBytes(Path.Combine(fixture!, "kernel.bin"));
        NativeDrawPointCatalog draw = NativeDrawPointCatalogReader.Read(memory, kernel, language: "en");
        Assert.True(draw.MagicNames.Length > NativeMagicStock.OriginalKernelRecordCount);
        Assert.False(string.IsNullOrEmpty(draw.MagicNames[57]));
        Assert.Contains(draw.MagicNames[57], draw.FormatMessage(2, 57), StringComparison.Ordinal);
        Assert.Contains((byte)6, draw.CommandIds);
        FF8Encoding encoding = FF8Encoding.CreateEuropean(FF8TextLanguage.EN);
        string[] entries = MsdFile.Read(File.ReadAllBytes(Path.Combine(fixture!, "battle_scans.msd")), encoding).Texts.ToArray();
        Assert.True(entries.Length > NativeBattleScanTextResources.OriginalDescriptionCount);
        StaticTextResource descriptions = new(StaticTextResource.BattleScans, entries.ToImmutableArray(), "fixture", "battle_scans.msd");
        NativeBattleScanTextResources scan = NativeBattleScanTextResourcesReader.ApplyDescriptions(assets.ReadNativeScanTextResources(), descriptions);
        Assert.Equal(entries.Length, scan.DescriptionOffsets.Length);
        Assert.NotEqual(0u, scan.DescriptionPointer(entries.Length - 1));
        Assert.Throws<NotSupportedException>(() => scan.DescriptionPointer(entries.Length));

        KernelData typed = KernelData.ReadFromArray(kernel, encoding);
        Assert.True(typed.BattleItems.Count > NativeShopDefinitionReader.FirstFieldItemId);
        ResourceKey kernelKey = new("main/kernel.bin");
        using IResourceSource source = GameDataSourceFactory.Open(TestResources.GameDirectory);
        ResourceService selected = new(source);
        selected.Prepare(null, encodedResources: [new(kernelKey, "bin", 1, "fixture", kernel)]).Commit();
        using BattleAssets battle = new(TestResources.GameDirectory, selected);
        using GameAssets selectedAssets = new(TestResources.GameDirectory, resources: selected);
        NativeShopDefinitions shops = selectedAssets.ReadNativeShopDefinitions();
        int firstFieldItem = NativeShopDefinitionReader.FirstFieldItemId;
        Assert.Null(typed.BattleItems[firstFieldItem].Name);
        int firstExtendedItem = 199;
        BattleActionDefinition action = Assert.Single(battle.ActionDefinitions, action => action.Ability == BattleAbility.Item && action.Id == firstExtendedItem);
        Assert.Equal(typed.FieldItems[firstExtendedItem - firstFieldItem].Name, action.Name);
        Assert.Equal(typed.FieldItems[0].Name, shops.Prices[firstFieldItem].Name);
        Assert.DoesNotContain(battle.ActionDefinitions, action => action.Ability == BattleAbility.Item && action.Id == firstFieldItem);
        int placeholder = typed.BattleItems.Count - 1;
        Assert.Contains(battle.NativeKernelRecords, row => row.Section == 7 && row.Index == placeholder);
        Assert.DoesNotContain(battle.ActionDefinitions, action => action.Ability == BattleAbility.Item && action.Id == firstExtendedItem + placeholder - firstFieldItem);
    }

    [Fact]
    public void ExpandedFieldMagicTablesUseThePublishedSpellIdentities()
    {
        byte[] fieldCast = new byte[62 * 4];
        fieldCast[61 * 4] = 1;
        Assert.Equal(1, NativeMagicMenuTables.ReadFieldCastFlags(fieldCast)[61]);
        Assert.Throws<InvalidDataException>(() => NativeMagicMenuTables.ReadFieldCastFlags(fieldCast.AsSpan(..^1)));
        byte[] sorting = new byte[7 * 64];
        sorting[0] = 61;
        sorting[1] = 63;
        Assert.Equal(new byte[] { 61, 63 }, NativeMagicMenuTables.ReadSortOrders(sorting)[0].ToArray());
        sorting[1] = 64;
        Assert.Throws<InvalidDataException>(() => NativeMagicMenuTables.ReadSortOrders(sorting));
    }

    [Fact]
    public void DrawPointEligibilityUsesTheThreeEquippedCommandBytes()
    {
        using GameAssets assets = Assets();
        NativeDrawPointCatalog catalog = assets.ReadNativeDrawPointCatalog();
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        uint draw = checked((uint)(20 + vitals.MenuDefinitions.CommandAbilityCommands.IndexOf(6)));
        NativeCharacterVital actor = vitals.Records[0];

        Assert.True(catalog.HasDrawCommand(actor with { Junction = actor.Junction with { Commands = draw << 16 } }));
        Assert.False(catalog.HasDrawCommand(actor with { Junction = actor.Junction with { Commands = draw << 24 } }));
    }

    [Fact]
    public void OriginalCommonResourcesRetainTemplatesHashesAndMagicNames()
    {
        using GameAssets assets = Assets();
        NativeDrawPointCatalog catalog = assets.ReadNativeDrawPointCatalog();
        catalog.ValidateInteractionResources();
        Assert.Equal("Found a draw point!{Line}{Name 32} found.", catalog.Message(2));
        Assert.Equal("Found a draw point!{Line}Nothing there...", catalog.Message(3));
        Assert.Equal("Who will draw?{Line}Don’t draw{Line}{Color Disabled}{Char Squall}      {Line}{Color Disabled}{Char Squall}      {Line}{Color Disabled}{Char Squall}      ", catalog.Message(4));
        Assert.Equal("{Char Squall} stocked {Var 55} {Name 32}s.", catalog.Message(5));
        Assert.Equal("{Char Squall} is unable to stock {Name 32}.", catalog.Message(6));
        Assert.Equal(catalog.NoEligibleMessage, catalog.Message(7));
        Assert.Equal(catalog.CommonMessageHash, catalog.MessageHash(7));
        Assert.Equal("Found a draw point!{Line}Blizzaga found.", catalog.FormatMessage(2, 6));
        Assert.Equal("{Char Quistis} stocked 4 Blizzagas.", catalog.FormatMessage(5, 6, 3, 4));
        Assert.Equal("{Char Ward} is unable to stock Fire.", catalog.FormatMessage(6, 1, 10));
        FF8Encoding encoding = FF8Encoding.CreateEuropean(FF8TextLanguage.EN);
        for (int id = 0; id < 8; id++)
        {
            byte[] bytes = catalog.CommonMessageBytes[id].ToArray();
            Assert.Equal(0, bytes[^1]);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), catalog.MessageHash(id));
            Assert.Equal(encoding.GetString(bytes.AsSpan(0, bytes.Length - 1)), catalog.Message(id));
        }
        Assert.Throws<InvalidDataException>(() => (catalog with { CommonMessageBytes = default }).Validate());
        Assert.Throws<NotSupportedException>(() => catalog.FormatMessage(2, 63));
    }

    [Fact]
    public void NativeStockInsertionPreservesFirstMatchOrderRetainedCountAndFailureCodes()
    {
        using GameAssets assets = Assets();
        NativeCharacterVitals original = assets.ReadNewGameCharacterVitals();
        NativeCharacterVitals WithStocks(params NativeMagicStock[] values)
        {
            NativeMagicStock[] inventory = Enumerable.Range(0, 32).Select(_ => new NativeMagicStock(0, 0)).ToArray();
            values.CopyTo(inventory, 0);
            NativeCharacterVital[] records = original.Records.ToArray();
            records[0] = records[0] with { MagicInventory = inventory };
            return original with { Records = records };
        }
        NativeCharacterVitals state = WithStocks(new NativeMagicStock(4, 9), new NativeMagicStock(6, 98), new NativeMagicStock(6, 1));
        NativeCharacterVitals first = state.AddMagicUnit(0, 6, out int result);
        Assert.Equal(0, result);
        Assert.Equal(new NativeMagicStock(6, 99), first.Records[0].MagicInventory[1]);
        Assert.Equal(new NativeMagicStock(6, 1), first.Records[0].MagicInventory[2]);
        Assert.Equal(new NativeMagicStock(6, 98), state.Records[0].MagicInventory[1]);
        NativeCharacterVitals second = first.AddMagicUnit(0, 6, out result);
        Assert.Equal(0, result);
        Assert.Same(second, second.AddMagicUnit(0, 6, out result));
        Assert.Equal(1, result);
        Assert.Equal(1, NativeCharacterVitals.GetMagicCapacity(second.Records[0], 6));

        state = WithStocks(new NativeMagicStock(4, 9), new NativeMagicStock(0, 255), new NativeMagicStock(0, 7));
        first = state.AddMagicUnit(0, 6, out result);
        Assert.Equal(0, result);
        Assert.Equal(new NativeMagicStock(6, 0), first.Records[0].MagicInventory[1]);
        Assert.Equal(new NativeMagicStock(0, 7), first.Records[0].MagicInventory[2]);
        first = first.AddMagicUnit(0, 7, out result);
        Assert.Equal(0, result);
        Assert.Equal(new NativeMagicStock(7, 8), first.Records[0].MagicInventory[2]);

        state = WithStocks(Enumerable.Range(1, 32).Select(id => new NativeMagicStock((byte)id, 1)).ToArray());
        Assert.Same(state, state.AddMagicUnit(0, 40, out result));
        Assert.Equal(2, result);
        Assert.Same(state, state.AddMagicUnit(0, 0, out result));
        Assert.Equal(0, result);
        Assert.Equal(0, NativeCharacterVitals.GetMagicCapacity(state.Records[0], 0));
        Assert.Throws<NotSupportedException>(() => state.AddMagicUnit(8, 6, out _));
    }

    [Fact]
    public void SelectionPreservesFieldOrderOriginalStylingAndFirstFfBoundary()
    {
        using GameAssets assets = Assets();
        NativeDrawPointCatalog catalog = assets.ReadNativeDrawPointCatalog();
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        NativeCharacterVital[] records = vitals.Records.ToArray();
        NativeMagicStock[] inventory = records[0].MagicInventory.ToArray();
        inventory[0] = new NativeMagicStock(6, 100);
        records[0] = records[0] with { MagicInventory = inventory };
        byte[] junctions = records[3].Junction.MagicJunctions.ToArray();
        junctions[19] = 6;
        records[3] = records[3] with { Junction = records[3].Junction with { MagicJunctions = junctions } };
        vitals = vitals with { Records = records, CombatParty = [0, 1, 3] };
        string selection = catalog.FormatSelection([3, 0, 1], vitals, 6, 4);
        Assert.Equal("Who will draw?{Line}Don’t draw{Line}{Color White}{Char Quistis} {Key 65}   {Line}{Color Disabled}{Char Squall}      {Line}{Color Disabled}{Char Zell}      ", selection);
        Assert.Equal("Who will draw?{Line}Don’t draw{Line}{Color White}{Char Quistis} {Key 65}   ", catalog.FormatSelection([3, 255, 0], vitals, 6, 4));
        Assert.Equal("Who will draw?{Line}Don’t draw", catalog.FormatSelection([255, 3, 0], vitals, 6, 4));
        Assert.Equal("Who will draw?{Line}Don’t draw{Line}{Color Disabled}{Char Irvine}      ", catalog.FormatSelection([2, 255, 255], vitals, 6, 7));
        Assert.Equal(new NativeMagicStock(6, 100), vitals.Records[0].MagicInventory[0]);
    }
    [Fact]
    public void JunctionLookupInspectsAllTwentyBytesAndExcludesMagicZero()
    {
        using GameAssets assets = Assets();
        NativeCharacterVital character = assets.ReadNewGameCharacterVitals().Records[0];
        byte[] junctions = new byte[20];
        junctions[19] = 6;
        character = character with { Junction = character.Junction with { MagicJunctions = junctions } };
        Assert.True(NativeCharacterVitals.IsMagicJunctioned(character, 6));
        Assert.False(NativeCharacterVitals.IsMagicJunctioned(character, 5));
        Assert.False(NativeCharacterVitals.IsMagicJunctioned(character, 0));
    }
}
