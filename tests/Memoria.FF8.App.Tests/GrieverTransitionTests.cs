using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GrieverTransitionTests
{
    [Fact]
    public void GrieverTransitionAfterDuel()
    {
        string directory = TestResources.GameDirectory;
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory);
        using BattleAssets assets = new(directory);
        BattleActionDefinition fire = assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == 1);
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, 511, fire, requireMaximumParty: false,
            prepareParty: records =>
            {
                for (int row = 0; row < 3; row++)
                {
                    records[row] = records[row] with { HitPointBonus = 9500, HitPoints = new(9999, 9999) };
                }
                records[1] = records[1] with { MagicInventory = records[10].MagicInventory.ToArray(), Junction = records[1].Junction with { Commands = records[10].Junction.Commands } };
            }, additionalEnemies: 0, allies: 3);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        BattleCombatant zell = battle.Combatants.Single(actor => actor.IsPlayer && actor.ModelId == 1);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: zell.Id);

        BattleCombatant sorceress = WaitForPhase(121);
        sorceress.CurrentHp = 1;
        battle.QueueAttack(zell.Id, sorceress.Id);
        BattleCombatant griever = WaitForPhase(122);
        BattleCombatant companion = Assert.Single(battle.Combatants, actor => actor.ModelId == 123 && actor.IsActive);
        Assert.True(companion.Untargetable);
        Assert.False(battle.NativeScriptState.DisableAutomaticTargetReplacement);
        int companionHp = companion.CurrentHp;
        int previousHp = griever.CurrentHp;
        // The first bounce samples the hidden actor. Only the resolved spell can deal damage.
        zell.NativeStatus1 |= 0x80;
        battle.QueueAction(zell.Id, zell.Id, BattleAbility.Magic, fire.Id);
        WaitForPhase(122);
        zell.NativeStatus1 &= ~0x80u;
        Assert.Single(battle.Events, entry => entry.Kind == "Reflect" && entry.TargetId == zell.Id);
        Assert.True(griever.CurrentHp < previousHp);
        Assert.Equal(companionHp, companion.CurrentHp);

        // Shorten the phase and keep entering ordinary Duel moves after lethal damage.
        griever.CurrentHp = 120;
        zell.NativeStatus1 |= 1u << ((int)NativeStatusId.Aura - 16);
        zell.CurrentHp = 1;
        Assert.NotEqual((byte)0, battle.RefreshNativeLimit(zell.Id));
        zell.CurrentHp = zell.MaximumHp;
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: zell.Id, TargetId: griever.Id, Ability: BattleAbility.LimitBreak, ActionId: 11 << 16));
        int moves = 0;
        bool continuedAfterLethal = false;
        bool transition = false;
        BattleModelOwner recipient = battle.ReadPresentationModelOwner(companion.Id);
        for (int frame = 0; frame < 3000 && !transition; frame++)
        {
            if (moves < 5 && battle.GetNativeDuel(zell.Id) is { Phase: BattleNativeDuelPhase.Ready, Selection1D28DEF: 254, WidgetPhase: 4 })
            {
                continuedAfterLethal |= griever.CurrentHp == 0;
                BattleNativeDuelChoice move = battle.GetNativeDuelChoices(zell.Id).First(choice => choice.Learned && choice.ActionId < 6);
                foreach (ushort button in move.Buttons)
                {
                    battle.SubmitNativeDuelInput(button);
                    world.ApplyBattleInput(new(BattleInputKind.Tick));
                    battle.SubmitNativeDuelInput(0);
                }
                moves++;
            }
            world.ApplyBattleInput(new(BattleInputKind.Tick));
            if (presentation.Graphics.ActionGraphics?.Header is { } reference && presentation.ActionPackets.ReadHeader(reference) is { Command: 8, Action: 351, Sequence: 15 })
            {
                NativeBattleContactPacket contact = Assert.Single(presentation.ActionPackets.ReadHeaderContacts(reference));
                Assert.Equal(recipient, contact.Primary.Recipient);
                Assert.Equal(0, contact.Primary.Amount6);
                transition = true;
            }
        }
        Assert.True(continuedAfterLethal);
        Assert.True(transition);
        Assert.True(WaitForPhase(124).IsAlive);

        BattleCombatant WaitForPhase(int model)
        {
            for (int frame = 0; frame < 2400; frame++)
            {
                if (battle.NativeEntryReady && battle.ActiveAction is null && battle.QueuedActions.Count == 0 &&
                    battle.Combatants.FirstOrDefault(actor => actor.ModelId == model && actor.IsAlive && !actor.Untargetable && !actor.Hidden && !actor.Suspended) is { } target)
                {
                    zell.Atb = BattleSession.AtbMaximum;
                    if (battle.CanChoosePlayerCommand(zell.Id))
                    {
                        return target;
                    }
                }
                world.ApplyBattleInput(new(BattleInputKind.Tick));
            }
            throw new InvalidOperationException($"Model {model} did not reach its playable phase.");
        }
    }
}
