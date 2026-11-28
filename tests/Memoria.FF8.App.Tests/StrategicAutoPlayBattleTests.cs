using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicAutoPlayBattleTests
{
    [Fact]
    public void ScansEachAllocationAndFillsEligibleDrawStockBeforeOffense()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Select Remastered resources for the installed strategic encounter check.");
        using GameAssets assets = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, assets.ReadColdProcessNativeBattleMemory()));
        int appliedBattles = session.State.AppliedBattleResultIds.Length;
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: assets);
        ExpandedBattleInstalledEntry.Prepare(world, session, game =>
        {
            NativeCharacterVitals vitals = game.State.CharacterVitals!.AcquireGuardianForce(0).AcquireGuardianForce(1);
            game.SetCharacterVitals(vitals, updateFieldCheckpoints: true);
        }, formation: 89, allies: 3, additionalEnemies: 0);
        AutoPlayController controller = new(session, () => world, _ => throw new InvalidOperationException("This battle requires no exploration rollback."), TestResources.ArtifactFile("strategic-combat"), deadlineTime: new AutoPlayFullBattleTests.PausedInspectionClock())
        {
            StrategicCombat = true
        };
        controller.StartFromCurrentState();
        controller.Advance(1);
        Assert.True(controller.Error is null, controller.Error);
        Assert.True(controller.State.StrategicScanSeeded);
        Assert.True(session.State.FullBattlePlaythrough);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant[] opponents = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive).ToArray();
        Assert.Equal(2, opponents.Length);
        Assert.Equal(opponents[0].ModelId, opponents[1].ModelId);

        BattleCombatant[] drawers = battle.Combatants.Where(actor => actor.IsPlayer && actor.Abilities.Contains(BattleAbility.Draw)).ToArray();
        Assert.NotEmpty(drawers);
        foreach (int spell in opponents.SelectMany(actor => actor.NativeDrawSlots.Select(slot => (int)slot.Id)).Distinct().Where(spell => spell is > 0 and <= 56 && spell != StrategicAutoPlayParty.ScanSpell))
        {
            foreach (BattleCombatant drawer in drawers)
            {
                int count = drawer.MagicStocks.FirstOrDefault(stock => stock.Id == spell)?.Count ?? 0;
                drawer.AddMagic(spell, 99 - count);
            }
        }

        bool fighting = false;
        for (int step = 0; step < 1600 && ReferenceEquals(world.Battle, battle); step++)
        {
            controller.Advance(1);
            Assert.True(controller.Error is null, $"Battle frame {battle.Frame}, Quezacotl phase {battle.StrategicAutoPlayQuezacotlPhase}. {controller.Error}");
            Assert.Null(battle.DebugOutcome);
            if (fighting)
            {
                continue;
            }
            fighting = battle.QueuedActions.Concat(battle.GuardianForceCasts.Select(cast => cast.Command)).Any(action => battle.Combatants.Any(actor => actor.Id == action.ActorId && actor.IsPlayer) &&
                (action.Ability != BattleAbility.Draw || action.DrawCast) && (action.Ability != BattleAbility.Magic || action.ActionId != StrategicAutoPlayParty.ScanSpell) &&
                opponents.Any(opponent => opponent.Id == (action.DrawCastTargetId ?? action.TargetId)));
            if (fighting)
            {
                BattleStrategicAutoPlayProgress progress = battle.ReadStrategicAutoPlayProgress();
                Assert.Equal(0, progress.EligibleUnscanned);
                Assert.Equal(0, progress.EligibleUnstocked);
                Assert.Equal(opponents.Select(opponent => opponent.Id).Order(), battle.ScanKnowledge.Observations.Where(observation => observation.Observer == BattleObserverSide.Party).Select(observation => observation.TargetId).Order());
                Assert.Contains(battle.Events, entry => entry.Kind == "Draw" && entry.Amount > 0);
            }
        }
        Assert.True(fighting);
        Assert.Equal(BattleOutcome.Victory, battle.Outcome);
        Assert.Null(world.Battle);
        Assert.Equal(appliedBattles + 1, session.State.AppliedBattleResultIds.Length);
        Assert.NotEmpty(controller.State.StrategicCombatActions!);
    }
}
