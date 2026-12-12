using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed partial class NativeBattleComponentSourceTests
{
    [Theory]
    [InlineData(508, 122, 343)]
    [InlineData(508, 124, 342)]
    [InlineData(508, 126, 340)]
    [InlineData(511, 122, 343)]
    [InlineData(511, 124, 342)]
    [InlineData(511, 126, 340)]
    public void Installed_finale_Renzokuken_completes_after_original_phase_allocation(int formation, int targetModel, ushort effect)
    {
        CompleteOriginalRenzokuken(effect, (formation, targetModel));
    }

    private static void PrepareFinaleRenzokukenParty(GameSession session)
    {
        NativeCharacterVitals vitals = Assert.IsType<NativeCharacterVitals>(session.State.CharacterVitals).DeepCopy();
        for (int row = 0; row < 3; row++)
        {
            vitals.Records[row] = vitals.Records[row] with { MemberFlags = (ushort)(vitals.Records[row].MemberFlags | 1), BonusSources = null, HitPointBonus = 9500, HitPoints = new(9999, 9999), Status = 0 };
        }
        session.SetCharacterVitals(vitals);
    }

    private static void AdvanceOriginalFinaleRenzokukenPrelude(BattleSession battle, BattleCombatant attacker, int targetModel)
    {
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        int attacks = 0;
        for (int callback = 0; callback < 9000 && battle.Outcome == BattleOutcome.Active; callback++)
        {
            bool drained = battle.NativeEntryReady && battle.ActiveAction is null && battle.QueuedActions.Count == 0 && process.ActiveActionToken is null && battle.ObserveDiagnosticDrainBlockers().Count == 0;
            if (drained)
            {
                attacker.Atb = BattleSession.AtbMaximum;
                if (battle.CanChoosePlayerCommand(attacker.Id))
                {
                    BattleCombatant? selected = battle.Combatants.FirstOrDefault(actor => !actor.IsPlayer && actor.ModelId == targetModel && Eligible(actor));
                    if (selected is not null)
                    {
                        BattleModelOwner owner = battle.ReadPresentationModelOwner(selected.Id);
                        Assert.Equal(owner, process.FindOriginalActor(NativeBattleModelSlot.Decode(checked((byte)selected.NativeActorIndex!.Value))));
                        Assert.NotNull(process.Graphics.ActorModels.Get(owner).CurrentBodyBoneMatrices);
                        return;
                    }
                    BattleCombatant? preceding = battle.Combatants.FirstOrDefault(actor => !actor.IsPlayer && actor.ModelId is 121 or 122 or 124 or 126 && Eligible(actor));
                    if (preceding is not null)
                    {
                        Assert.True(++attacks <= 16, "The original finale phase prelude exceeded its lethal attack budget.");
                        preceding.CurrentHp = 1;
                        battle.QueueAttack(attacker.Id, preceding.Id);
                    }
                }
            }
            battle.Tick();
        }
        Assert.Fail($"Original formation {battle.EncounterId} did not allocate target model {targetModel} within the bounded phase prelude. Outcome {battle.Outcome}, callback {battle.NativeHostCallbacks}, attacks {attacks}, actors {string.Join(';', battle.Combatants.Where(actor => !actor.IsPlayer).Select(actor => $"{actor.Id}/{actor.ModelId}/{actor.CurrentHp}/{actor.IsActive}/{actor.Suspended}/{actor.Untargetable}"))}.");

        static bool Eligible(BattleCombatant actor)
        {
            return actor.IsActive && actor.IsAlive && !actor.Hidden && !actor.Suspended && !actor.Untargetable;
        }
    }
}
