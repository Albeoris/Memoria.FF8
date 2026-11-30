using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativePlayerSpeedAtbTests
{
    private const byte Triple = 34;
    private const byte SpeedPlus20 = 54;
    private const uint Haste = 2;

    [Theory]
    [InlineData(0, 0, 0, 0u, null, 21, 51, 12000, 236)]
    [InlineData(0, 0, 0, Haste, null, 21, 76, 12000, 158)]
    [InlineData(121, 100, SpeedPlus20, Haste, null, 254, 426, 12000, 29)]
    [InlineData(255, 100, SpeedPlus20, 0u, null, 255, 285, 12000, 43)]
    [InlineData(255, 100, SpeedPlus20, Haste, null, 255, 427, 12000, 29)]
    [InlineData(255, 100, SpeedPlus20, Haste, (byte)0, 255, 427, 4000, 10)]
    [InlineData(255, 100, SpeedPlus20, Haste, (byte)4, 255, 427, 20000, 47)]
    public void Original_Speed_and_Haste_fill_the_native_gauge_to_its_saved_limit(byte speedBonus, byte stock, byte ability, uint status, byte? battleSpeed, byte speed, int gain, int maximum, int polls)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        NativeCharacterVitals vitals = SquallWithSpeedJunction(game, speedBonus, stock, ability, extendedStock: false);
        BattleSession battle = CreateBattle(game, assets, vitals, status, battleSpeed);
        BattleCombatant player = battle.Combatants.Single(actor => actor.IsPlayer);
        Assert.Equal(speed, player.NativeAtbSpeed);
        Assert.Equal(new NativeBattleAtbState(maximum, 0), player.NativeAtb);

        NativeBattleUiServices ui = NativeBattleUiServices.Initialize();
        for (int poll = 1; poll <= polls + 1; poll++)
        {
            battle.AdvanceExpandedUiAtbService(ui);
            Assert.Equal(Math.Min(poll * gain, maximum), player.NativeAtb!.Current);
            Assert.Equal(poll >= polls, player.IsReady);
        }
        Assert.Equal(BattleSession.AtbMaximum, player.Atb);
        Assert.Equal(speed, player.NativeAtbSpeed);
    }

    [Fact]
    public void Hasted_player_ATB_uses_extended_junction_stock_at_entry_and_after_a_debit()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        NativeCharacterVitals vitals = SquallWithSpeedJunction(game, 164, 100, 0, extendedStock: true);
        BattleSession battle = CreateBattle(game, assets, vitals, Haste);
        BattleCombatant player = battle.Combatants.Single(actor => actor.IsPlayer);
        NativeBattleUiServices ui = NativeBattleUiServices.Initialize();

        Assert.Equal(255, player.Speed);
        battle.AdvanceExpandedUiAtbService(ui);
        Assert.Equal(427, player.NativeAtb!.Current);

        Assert.Equal(1, player.RemoveMagicStock(Triple, 1));
        Assert.Equal(254, player.Speed);
        BattleSession fork = battle.ForkForContinuation();
        battle.AdvanceExpandedUiAtbService(ui);
        fork.AdvanceExpandedUiAtbService(ui);
        Assert.Equal(new NativeBattleAtbState(12000, 853), player.NativeAtb);
        Assert.Equal(player.NativeAtb, fork.Combatants.Single(actor => actor.IsPlayer).NativeAtb);
    }

    private static NativeCharacterVitals SquallWithSpeedJunction(GameAssets game, byte speedBonus, byte stock, byte ability, bool extendedStock)
    {
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        NativeCharacterVital squall = vitals.Records[0];
        byte[] junctions = squall.Junction.MagicJunctions.ToArray();
        NativeMagicStock[] inventory = squall.MagicInventory.ToArray();
        if (stock > 0)
        {
            junctions[5] = Triple;
            if (extendedStock)
            {
                vitals = vitals with { MagicSystem = vitals.MagicSystem with { RecordZeroExtension = [new(Triple, stock)] } };
            }
            else
            {
                inventory[0] = new(Triple, stock);
            }
        }
        squall = squall.WithBonusSources(squall.Growth.Sources.Add(NativeStatBonusSources.Items, 0, [0, 0, 0, 0, speedBonus, 0], false));
        squall = squall with { Junction = squall.Junction with { MagicJunctions = junctions, Abilities = ability }, MagicInventory = inventory };
        return vitals with { Records = [squall, .. vitals.Records.Skip(1)] };
    }

    private static BattleSession CreateBattle(GameAssets game, BattleAssets assets, NativeCharacterVitals vitals, uint status, byte? battleSpeed = null)
    {
        NativeCharacterVital squall = vitals.Records[0];
        BattleCombatantDefinition player = new()
        {
            Id = "party", Name = "Squall", IsPlayer = true, MagicRecordId = 0,
            Speed = assets.ReadPlayerStats(vitals, 0).Speed, NativeGrowth = squall.Growth,
            NativePlayerStatRules = assets.ReadPlayerNativeStatRules(vitals, 0), NativeMagicInventory = squall.MagicInventory,
            NativeStatus1 = status
        };
        BattleDefinition definition = new()
        {
            MagicVitals = vitals,
            NativeClockRules = assets.ReadNativeClockRules(),
            NativeBattleSpeed = battleSpeed ?? game.ReadNewGameInputConfiguration().NativeBattleSpeedByte,
            Combatants = [player, new() { Id = "enemy", Name = "Enemy", Speed = 1 }]
        };
        BattleSession battle = new(definition, BattleAtbMode.Normal);
        battle.ActivateExpandedHostedClock();
        return battle;
    }
}
