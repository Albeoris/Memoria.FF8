using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class InstalledExpandedConfuseTests
{
    [Fact]
    public void EveryInstalledConfuseStockRecordHasAnExpandedContactContract()
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        BattleNativeAction[] spells = assets.NativeActions.Where(action => action.Command == 2 && action.ActionId is >= 1 and <= 56).ToArray();
        BattleNativeAction[] items = assets.NativeActions.Where(action => action.Command == 4 && action.ActionId > 0 && action.RawRecord.Length == 24 && (action.RawRecord[21] & 1) != 0).ToArray();
        Assert.Equal(Enumerable.Range(1, 56), spells.Select(action => (int)action.ActionId).Order());
        Assert.Equal(Enumerable.Range(1, 29), items.Select(action => (int)action.ActionId).Order());
        foreach (BattleNativeAction action in spells.Concat(items))
        {
            BattleAbility ability = action.Command == 2 ? BattleAbility.Magic : BattleAbility.Item;
            Assert.True(ExpandedBattleActionRules.SupportsCompelledAction(ability, action), $"{action.Command}/{action.ActionId} {action.Name}");
        }
    }

    [Theory]
    [InlineData(2, 19)]
    [InlineData(2, 27)]
    [InlineData(2, 51)]
    [InlineData(2, 53)]
    [InlineData(4, 9)]
    [InlineData(4, 10)]
    [InlineData(4, 17)]
    public void ConfuseForksAndExecutesAnInstalledActionWithOneStockDebit(byte command, ushort id)
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        using GameAssets game = new(TestResources.GameDirectory);
        BattleAbility ability = command == 2 ? BattleAbility.Magic : BattleAbility.Item;
        BattleActionDefinition action = Assert.Single(assets.ActionDefinitions, action => action.Ability == ability && action.Id == id);
        BattleNativeAction native = action.NativeAction!;
        bool ejects = native.Statuses1 == 0x10000;
        bool clearsPoison = (native.Statuses0 & 2) != 0;
        var (definition, selected, graphics) = ExpandedBattlePresentationProcessEntryTests.CreateDefinitions(game, assets, 1, 1, 1, expanded: false);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        BattleCombatantDefinition party = definition.Combatants.Single(actor => actor.IsPlayer);
        int record = Array.FindIndex(vitals.Records, row => row.CharacterId == party.ModelId);
        NativeCharacterVital row = vitals.Records[record];
        BattleNativePlayerStatRules stats = assets.ReadPlayerNativeStatRules(vitals, record);
        BattleNativeCharacterGrowth growth = new(row.HitPointBonus, [.. row.StatBonuses]);
        NativeMagicStock[] stocks = BattleCombatant.ExpandMagicStocks(command == 2 ? [new BattleStock(id, 2)] : []);
        BattleNativePlayerStatistics projected = stats.Project(stocks, growth);
        BattleCombatantDefinition enemy = definition.Combatants.Single(actor => !actor.IsPlayer) with { CurrentHp = 300, MaximumHp = 500, Speed = 1, NativeStatusResistances = new byte[40] };
        byte? messageSpeed = game.ReadNewGameInputConfiguration().BattleMessageSpeed;
        NativeVibrationProcessState vibration = NativeVibrationProcessState.FromColdProcess();
        BattleSession battle = new(definition with
        {
            Combatants =
            [
                party with { CurrentHp = projected.MaximumHp / 2, MaximumHp = projected.MaximumHp, Speed = projected.Speed, Magic = projected.Magic,
                    NativeStatus0 = 2, NativeStatus1 = 0x4000, NativeCommandSlots = [command, command, command, command], Abilities = [ability], NativePlayerStatRules = stats,
                    NativeGrowth = growth, NativeStatusResistances = stats.ProjectStatusResistances(stocks).ToArray(), NativeMagicInventory = stocks },
                enemy
            ],
            ActionDefinitions = [action],
            Items = command == 4 ? [new BattleStock(id, 2)] : [],
            NativeActions = assets.NativeActions.Where(candidate => candidate.ActionId == id && (candidate.Command == command || command == 2 && candidate.Command == 247)).ToArray(),
            NativeFieldBattleRules = 0,
            NativeMessageSpeed = messageSpeed,
            NativeCommandSequences = selected.NativeCommandSequences,
            NativeRetainedMemory = selected.NativeRetainedMemory,
            NativeStatusRules = assets.ReadNativeStatusRules(0),
            NativeVibrationProcess = vibration,
            InitialRandom = NativeBattleRandomState.ForecastPhase(8)
        }, BattleAtbMode.TurnBased);
        selected = selected with
        {
            NativeMessageSpeed = messageSpeed,
            NativeEffectMeshes = game.ReadNativeEffectMeshes(),
            NativeEffectCatalog = game.ReadNativeEffectCatalogForEffects([native.MagicId]),
            NativeCommonEffectTexture = game.ReadNativeCommonEffectTexture(),
            NativeActionCameraRules = game.ReadNativeActionCameraRules(),
            NativeVibrationProcess = vibration
        };
        battle.AttachPresentation(new(selected, graphics));
        for (int frame = 0; frame < 1200 && battle.ActiveAction is null; frame++)
        {
            battle.Tick();
        }
        Assert.Equal(command, battle.ActiveAction!.NativeQueuedCommand);
        Assert.Equal(id, battle.ActiveAction.ActionId);
        BattleSession restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 1200 && !battle.Events.Any(entry => entry.Kind == "ActionComplete" && entry.ActorId == party.Id); frame++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.Equal(1, Assert.Single(command == 2 ? battle.Combatants[0].MagicStocks : battle.Items).Count);
        Assert.Single(battle.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == party.Id);
        Assert.Equal(ejects, battle.Combatants[1].IsEjected);
        Assert.Equal(clearsPoison ? 0 : 2, battle.Combatants[0].PersistentStatus & 2);
        if (native is { AttackType: 2, Power: > 0 })
        {
            Assert.Contains(battle.Events, entry => entry.Kind == "Damage" && entry.TargetId == enemy.Id && entry.Amount > 0);
        }
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }
}
