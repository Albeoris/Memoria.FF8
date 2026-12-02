using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ExpandedHostedEffect301Tests
{
    [Fact]
    public void Installed_final_Sorceress_initialization_retires_with_its_neutral_self_context()
    {
        AssertStoryInitialization(TestResources.GameDirectory, null, repeat: false);
    }

    internal static void AssertStoryInitialization(string directory, ResourceService? resources, bool repeat)
    {
        const ushort formation = 436;
        GameSession? session = null;
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory, selectedResources: resources);
        GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, formation, requireMaximumParty: false, captureSession: value => session = value, additionalEnemies: 0, allies: 3, selectedResources: resources);
        try
        {
            AssertActiveStoryInitialization(world, repeat);
            if (repeat)
            {
                BattleSession first = Assert.IsType<BattleSession>(world.Battle);
                world.ApplyBattleInput(new(BattleInputKind.InstantVictory));
                for (int callback = 0; callback < 1200 && world.Battle is not null && !first.CanReturnToField; callback++)
                {
                    world.ApplyBattleInput(new(BattleInputKind.Tick));
                }
                if (world.Battle is not null)
                {
                    Assert.True(first.CanReturnToField);
                    world.ApplyBattleInput(new(BattleInputKind.Return));
                }
                Assert.Null(world.Battle);
                GameSession owner = Assert.IsType<GameSession>(session);
                string source = world.Events.Capture().GetProperty("ProgramHash").GetString()!;
                RandomEncounterSessionState random = Assert.IsType<RandomEncounterSessionState>(owner.State.RandomEncounters);
                owner.SetRandomEncounters(random with { Pending = new(SceneKind.Field, owner.State.FieldId, world.Events.Frame, formation, source) });
                world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: 0));
                AssertActiveStoryInitialization(world, restart: true);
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

    private static void AssertActiveStoryInitialization(GameWorld world, bool restart)
    {
        const ushort effect = 301;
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
        NativeBattleEffect301Resources resources = Assert.IsType<NativeBattleEffect301Resources>(process.Graphics.OriginalEffect!.Binding.Effect301Resources);
        Assert.Equal(restart, resources.RestartParticleScriptOnEntry);
        if (restart)
        {
            TickUntil(() => process.Graphics.OriginalEffect is { Pools.IsEmpty: false });
            Assert.Equal(NativeBattleEffect301Resources.ScriptSourceAddress, process.NativeEffectMemory!.Effect301!.ReadDword(NativeBattleEffect301State.ScriptPointerAddress));
        }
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
        BattlePresentationProcess restoredProcess = Assert.IsType<BattlePresentationProcess>(restored.Presentation);

        for (int callback = 0; callback < 1200 && battle.ObserveDiagnosticDrainBlockers().Count != 0; callback++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
            restored.Tick();
            Assert.Equal(battle.NativeHostCallbacks, restored.NativeHostCallbacks);
            Assert.Equal(process.NativeEffectMemory!.Effect301!.ScriptSourcePending, restoredProcess.NativeEffectMemory!.Effect301!.ScriptSourcePending);
            if (process.NativeEffectMemory.Effect301.ScriptSourcePending == false)
            {
                Assert.Equal(process.NativeEffectMemory.Effect301.ReadDword(NativeBattleEffect301State.ScriptPointerAddress), restoredProcess.NativeEffectMemory.Effect301.ReadDword(NativeBattleEffect301State.ScriptPointerAddress));
            }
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
}
