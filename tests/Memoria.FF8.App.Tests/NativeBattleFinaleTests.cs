using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleFinaleTests
{
    [Fact]
    public void Original_final_formation_drains_its_death_cinematic_before_automatic_victory_return()
    {
        string directory = TestResources.GameDirectory;
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory);
        GameSession session = null!;
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, 511, requireMaximumParty: false,
            captureSession: source => session = source, prepareParty: records =>
            {
                for (int row = 0; row < 3; row++)
                {
                    records[row] = records[row] with { HitPointBonus = 9500, HitPoints = new(9999, 9999) };
                }
            }, additionalEnemies: 0, allies: 3);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        BattleEncounterOccurrence occurrence = Assert.IsType<BattleEncounterOccurrence>(session.State.PendingBattleEncounter);
        Assert.Equal(0x10, battle.ReadDefinition().NativeEntry!.FormationFlags & 0x10);
        uint victories = session.State.BattleStatistics!.Victories;
        BattleCombatant attacker = battle.Combatants.First(actor => actor.IsPlayer);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: attacker.Id);
        int cinematicFrames = 0;
        bool enteredOutcome = false;
        bool startedScreenBlend = false;
        List<int> spokenLines = [];
        BattleCombatant? finalForm = null;
        int finalRevivals = 0;
        int? lastFinalHp = null;
        int eventCursor = 0;

        for (int callback = 0; callback < 6500 && ReferenceEquals(battle, world.Battle); callback++)
        {
            if (battle.NativeEntryReady && battle.ActiveAction is null && battle.QueuedActions.Count == 0 &&
                battle.Combatants.FirstOrDefault(actor => (actor.ModelId is 121 or 122 or 124 or 126) && actor.IsActive && actor.IsAlive && !actor.Untargetable && !actor.Hidden && !actor.Suspended) is { } target)
            {
                // Shorten the phase fights while leaving all native AI, death scripts and attack callbacks in control.
                attacker.Atb = BattleSession.AtbMaximum;
                if (battle.CanChoosePlayerCommand(attacker.Id))
                {
                    target.CurrentHp = 1;
                    battle.QueueAttack(attacker.Id, target.Id);
                }
            }

            if (cinematicFrames == 0)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
            }
            else
            {
                battle.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
                world.SynchronizeBattlePresentation();
            }
            finalForm ??= battle.Combatants.FirstOrDefault(actor => actor.ModelId == 126 && actor.IsActive);
            if (finalForm is not null)
            {
                if (finalForm.CurrentHp == 100 && lastFinalHp != 100)
                {
                    Assert.True(finalForm.IsAlive);
                    Assert.False(finalForm.AiDeathHandled);
                    finalRevivals++;
                    if (finalRevivals == 1)
                    {
                        BattleSession restored = battle.ForkForContinuation();
                        BattleCombatant restoredForm = restored.Combatants.Single(actor => actor.Id == finalForm.Id);
                        Assert.Equal(100, restoredForm.CurrentHp);
                        Assert.False(restoredForm.AiDeathHandled);
                        restored.Tick();
                        world.ApplyBattleInput(new(BattleInputKind.Tick));
                        Assert.Equal(battle.NativeHostCallbacks, restored.NativeHostCallbacks);
                        Assert.Equal(finalForm.CurrentHp, restoredForm.CurrentHp);
                        Assert.Equal(battle.Outcome, restored.Outcome);
                    }
                }
                lastFinalHp = finalForm.CurrentHp;
            }
            foreach (BattleEvent entry in battle.Events.Skip(eventCursor))
            {
                if (entry.NativeTextIdentity is { File: "c0m126_dialogue_battle", Ordinal: >= 5 and <= 15 } text)
                {
                    spokenLines.Add(text.Ordinal);
                }
            }
            eventCursor = battle.Events.Count;
            if (cinematicFrames != 0)
            {
                startedScreenBlend |= presentation.Graphics.Auxiliary.Slots.Any(task => task.Kind == NativeBattleAuxiliaryKind.ScreenBlend501E80 && (task.Flags & 1) != 0);
            }
            if (presentation.ActiveActionToken is not null && presentation.Graphics.OriginalEffect is { Binding.Effect: 77 })
            {
                cinematicFrames++;
                enteredOutcome |= presentation.Graphics.NativeOutcome?.ExitModeDE8 == 2;
                Assert.Equal(BattleOutcome.Active, battle.Outcome);
                Assert.Null(presentation.Graphics.NativeOutcome?.ResultByte6E7);
                Assert.DoesNotContain(occurrence.OccurrenceId, session.State.AppliedBattleResultIds);
            }
        }

        Assert.True(cinematicFrames > 100, $"The original cinematic advanced {cinematicFrames} frames. Battle: {battle.Outcome}, callback {battle.NativeHostCallbacks}. Actors: {string.Join(", ", battle.Combatants.Select(actor => $"{actor.Id}/{actor.ModelId}/{actor.CurrentHp}/{actor.IsActive}"))}.");
        Assert.True(enteredOutcome);
        Assert.True(startedScreenBlend, $"The original screen blend did not start. Battle: {battle.Outcome}, callback {battle.NativeHostCallbacks}, cinematic frames {cinematicFrames}.");
        Assert.Equal(5, finalRevivals);
        Assert.Equal(Enumerable.Range(5, 11), spokenLines);
        Assert.Single(battle.EnemyDefeats, defeat => defeat.AllocationId == finalForm!.Id);
        Assert.Null(world.Battle);
        Assert.True(presentation.TerminalFinished);
        Assert.Equal((byte)1, presentation.Graphics.NativeOutcome?.FadeStyleE01);
        Assert.Equal((byte)0, presentation.Graphics.NativeOutcome?.FadeDurationB0C);
        Assert.Equal(BattleOutcome.Victory, battle.Outcome);
        Assert.Equal((byte)4, session.State.LastNativeBattle?.Result);
        Assert.Equal(victories + 1, session.State.BattleStatistics!.Victories);
        Assert.Single(session.State.AppliedBattleResultIds, id => id == occurrence.OccurrenceId);
        Assert.Null(world.Events.LastFault);
    }
}
