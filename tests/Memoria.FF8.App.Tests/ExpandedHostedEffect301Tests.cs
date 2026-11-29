using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ExpandedHostedEffect301Tests
{
    [Fact]
    public void Installed_final_Sorceress_initialization_retires_with_its_neutral_self_context()
    {
        const ushort formation = 436;
        const ushort effect = 301;
        string directory = TestResources.GameDirectory;
        GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, ExpandedBattleEffectMatrixTests.PrepareField(directory), formation, requireMaximumParty: false, additionalEnemies: 0, allies: 3);
        try
        {
            BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
            BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
            BattleCombatant attacker = battle.Combatants.First(actor => actor.IsPlayer);
            BattleCombatant[] companions = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive).ToArray();
            Assert.Equal(3, companions.Length);
            List<BattleDiagnosticEffectDispatch> dispatches = [];
            battle.DiagnosticEffectDispatched += dispatch =>
            {
                if (dispatch.RequestedEffect == effect)
                {
                    dispatches.Add(dispatch);
                }
            };

            foreach (BattleCombatant companion in companions)
            {
                TickUntil(() => battle.NativeEntryReady && battle.ActiveAction is null && battle.QueuedActions.Count == 0 && !process.HasActiveAction);
                attacker.Atb = BattleSession.AtbMaximum;
                TickUntil(() => battle.CanChoosePlayerCommand(attacker.Id));
                companion.CurrentHp = 1;
                world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: attacker.Id, TargetId: companion.Id) { ForcePhysical = true });
                TickUntil(() => !companion.IsAlive);
            }

            TickUntil(() => process.Graphics.OriginalEffect is { RequestedEffect: effect, Parameters: not null });
            BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor is { IsPlayer: false, IsActive: true, ModelId: 94 });
            NativeBattleActionHeaderSlot header = process.ActionPackets.ReadHeader(process.Graphics.OriginalEffect!.Parameters!.Header);
            Assert.Equal((8, 265, 16), ((int)header.Command, (int)header.Action, (int)header.Sequence));
            Assert.Equal(1, header.ContactCount);
            BattleModelOwner owner = battle.ReadPresentationModelOwner(caster.Id);
            Assert.Equal(owner, header.Source);
            NativeBattleContactPacket packet = process.ActionPackets.ReadContact(header.FirstContact);
            Assert.Equal(owner, packet.Primary.Recipient);
            Assert.Equal(0, packet.Primary.PresentedAmount);
            Assert.Null(packet.Secondary);
            var vitals = (caster.CurrentHp, caster.NativeStatus0, caster.NativeStatus1);
            BattleSession restored = battle.ForkForContinuation();

            for (int callback = 0; callback < 1200 && battle.ObserveDiagnosticDrainBlockers().Count != 0; callback++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
                restored.Tick();
                Assert.Equal(battle.NativeHostCallbacks, restored.NativeHostCallbacks);
            }
            Assert.Empty(battle.ObserveDiagnosticDrainBlockers());
            Assert.Empty(restored.ObserveDiagnosticDrainBlockers());
            Assert.Equal(vitals, (caster.CurrentHp, caster.NativeStatus0, caster.NativeStatus1));
            BattleCombatant restoredCaster = Assert.Single(restored.Combatants, actor => actor.Id == caster.Id);
            Assert.Equal(vitals, (restoredCaster.CurrentHp, restoredCaster.NativeStatus0, restoredCaster.NativeStatus1));
            Assert.DoesNotContain(battle.Events, entry => entry.Kind == "EffectContact" && entry.ActorId == caster.Id);
            BattleDiagnosticEffectDispatch invocation = Assert.Single(dispatches);
            Assert.Equal(caster.Id, invocation.ActorId);
            Assert.Equal(effect, invocation.ExecutedEffect);
            Assert.Equal((byte?)0, invocation.NativeAiCallbackStage);

            void TickUntil(Func<bool> condition)
            {
                for (int callback = 0; callback < 1200 && !condition(); callback++)
                {
                    world.ApplyBattleInput(new(BattleInputKind.Tick));
                }
                Assert.True(condition(), string.Join(", ", battle.Events.TakeLast(12).Select(entry => $"{entry.Kind}/{entry.ActorId}")));
            }
        }
        catch
        {
            try
            {
                world.Dispose();
            }
            catch (InvalidOperationException)
            {
                // Preserve the original battle callback failure.
            }
            throw;
        }
        world.Dispose();
    }
}
