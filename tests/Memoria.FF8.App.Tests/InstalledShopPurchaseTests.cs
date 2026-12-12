using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledShopPurchaseTests(InstalledBattleResourceFixture fixture, ITestOutputHelper output) : IClassFixture<InstalledBattleResourceFixture>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FieldAndCallShopPurchaseTheSelectedBatchAndCommitItsNativeDebitOnce(bool called)
    {
        using GameAssets assets = new(TestResources.GameDirectory, resources: fixture.Host.Resources, modelOverrides: fixture.Host);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Flags = 1, LearnedBank = new(0, 1UL << (95 - 64)) };
        NativeShopHistory history = assets.ReadNewGameShopHistory() with { Bytes = new byte[400].ToImmutableArray().SetItem(20 + 16, 1) };
        GameSession initial = GameSession.CreateColdProcess();
        initial.StartNewGame();
        GameSession session = new(initial.State with
        {
            Scene = SceneKind.Field,
            FieldId = 114,
            FieldLoadContext = null,
            FieldRequestPacket = null,
            CharacterVitals = vitals,
            Economy = assets.ReadNewGameEconomy(),
            ShopHistory = history,
            MenuRandom = NativeMenuRandomState.FromColdProcess(),
            InputConfiguration = assets.ReadNewGameInputConfiguration(),
            WeaponRecipes = assets.ReadNewGameWeaponRecipes(),
            ShotAvailability = assets.ReadNewGameShotAvailability(),
            SalaryPresentation = NativeSalaryPresentation.FromColdProcess(),
            WorldControls = NativeWorldControlState.CreateNewGame()
        });
        EventEngine engine = new(session) { ResolveNativeShopDefinitions = assets.ReadNativeShopDefinitions };
        if (called)
        {
            FieldAssets field = assets.LoadField(114);
            engine.LoadField(field.Id, field.Jsm, field.Messages);
            Assert.True(engine.CanOpenFieldMenu);
            Assert.True(engine.ApplyAbilityShop(new(PlayerActionKind.OpenCallShop, 1), false));
        }
        else
        {
            engine.LoadField(74, ShopProgram(), [], nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En);
            for (int callback = 0; engine.PartyMenu?.Phase != NativePartyMenuPhase.Active && callback < 10; callback++)
            {
                engine.Step();
            }
            Assert.Equal(NativePartyMenuPhase.Active, engine.PartyMenu?.Phase);
        }
        NativeShopTransaction ReadShop() => called ? engine.CalledShop! : engine.PartyMenu!.Shop!;
        NativeShopTransaction before = ReadShop();
        byte itemId = before.AvailableItems.First(id => before.Counts[id] <= 98 && before.Price(id) > 0 && before.Gil / before.Price(id) >= 2);
        uint debit = checked(before.Price(itemId) * 2);
        string saved = JsonSerializer.Serialize(session.Economy);
        List<PlayerAction> inputs = [];
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        MenuController menu = new(() => NativeShopMenuProjection.Build(ReadShop(), catalog), action =>
        {
            PlayerAction purchase = NativeShopMenuProjection.PurchaseAction(action);
            inputs.Add(purchase);
            Assert.True(called ? engine.ApplyAbilityShop(purchase, false) : engine.Apply(purchase).Accepted);
        });
        menu.Open("shop-buy");
        menu.SelectEntry("shop-buy", $"item-{itemId}");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Right);
        Assert.Empty(inputs);
        Assert.Equal(saved, JsonSerializer.Serialize(session.Economy));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new(PlayerActionKind.BuyShopItem, itemId, Quantity: 2), Assert.Single(inputs));
        Assert.Equal(before.Counts[itemId] + 2, ReadShop().Counts[itemId]);
        Assert.Equal(before.Gil - debit, ReadShop().Gil);
        Assert.Equal(saved, JsonSerializer.Serialize(session.Economy));
        menu.Execute(new("shop-purchase-confirm"));
        Assert.Single(inputs);
        Assert.True(called ? engine.ApplyAbilityShop(new(PlayerActionKind.CloseAbilityShop), false) : engine.Apply(new(PlayerActionKind.Cancel)).Accepted);
        Assert.Equal(before.Gil - debit, session.Economy!.Gil);
        Assert.Equal(before.Counts[itemId] + 2, session.Economy.Items.Single(stock => stock.ItemId == itemId).Count);
        output.WriteLine($"{(called ? "Call Shop from native field 114" : "MENUSHOP opcode component")}: catalog {before.Catalog}, item {itemId}, quantity 2, debit {debit}, one native transaction and one close commit.");
    }

    private static byte[] ShopProgram()
    {
        byte[] script = new byte[40];
        script[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(script.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(script.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(script.AsSpan(6), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(script.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(script.AsSpan(14), 6);
        int[] operations = [(int)Jsm.Opcode.LBL, (int)Jsm.Opcode.RET << 24 | 8, (int)Jsm.Opcode.LBL, (int)Jsm.Opcode.PSHN_L << 24 | 1, (int)Jsm.Opcode.MENUSHOP, (int)Jsm.Opcode.RET << 24 | 8];
        for (int index = 0; index < operations.Length; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(script.AsSpan(16 + index * 4), operations[index]);
        }
        return script;
    }
}
