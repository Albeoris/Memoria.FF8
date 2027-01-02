using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleQuizTests
{
    internal static void Run(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 941 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        byte[] globals = new byte[2048];
        BattleResources quiz = resources.LoadBattle(progress.LastBattle);
        for (int question = 1; question <= 16; question++)
        {
            Ff9Battle battle = new(quiz, progress, resources.Party, globals, seed: question, retainEffectGraphics: false);
            while (!battle.Finished && battle.ReadySlot == null && battle.Frame < 900)
            {
                battle.Tick();
                progress.Ticks++;
            }
            Require(battle.ReadySlot != null && battle.SelectedTarget == 4, "each question opens an attack selection");

            // Compare the two script branches from the same cursor. The
            // question order and correct choices stay with the event program.
            var circle = Answer(4);
            var cross = Answer(6);
            Require((circle.Progress.Gil > progress.Gil) != (cross.Progress.Gil > progress.Gil), "only one response wins the question");
            var winner = circle.Progress.Gil > progress.Gil ? circle : cross;
            Require(winner.Battle.MessageValues[1] == winner.Progress.Gil - progress.Gil && winner.Battle.MessageValues[2] == 100, "the displayed reward agrees with the purse and cumulative score");
            if (question == 1)
            {
                var interrupted = Answer(5);
                Require(interrupted.Progress.Gil == progress.Gil && interrupted.Globals.SequenceEqual(globals), "striking the host abandons the question without recording an answer");
                var timeout = Answer(null);
                Require(timeout.Progress.Gil == progress.Gil && !timeout.Globals.SequenceEqual(globals), "the timed-out question counts against the score");
            }
            progress = winner.Progress;
            globals = winner.Globals;

            (Ff9Battle Battle, GameProgress Progress, byte[] Globals) Answer(int? slot)
            {
                Ff9Battle branch = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress state, out byte[] variables);
                bool submitted = false;
                while (branch.Frame < 1600 && !branch.Finished)
                {
                    FieldInput input = default;
                    if (slot != null && !submitted)
                    {
                        submitted = branch.SelectedTarget == slot;
                        input = submitted ? new FieldInput(Ff9Session.ConfirmButton) : new FieldInput(0, branch.Frame & 1);
                    }
                    branch.Tick(input);
                    state.Ticks++;
                }
                Require(branch.Result == 7 && branch.Finished && !branch.Rewards.Paid, "the script closes the encounter without a regular payout");
                BattleAction? attack = branch.Actions.SingleOrDefault(action => action.Kind == BattleActionKind.Attack);
                Require(slot == null ? attack == null : attack?.TargetMask == 1 << slot.Value, "the attack hits the selected actor");
                return (branch, state, variables);
            }
        }

        int purse = progress.Gil;
        progress.LastBattle = 627;
        Ff9Battle result = new(resources.LoadBattle(progress.LastBattle), progress, resources.Party, globals, seed: 17, retainEffectGraphics: false);
        while (!result.Finished && result.Frame < 900)
        {
            result.Tick();
        }
        Require(result.Finished && result.Result == 1 && result.Rewards.Paid, "the final score triggers a regular victory");
        Require(result.Rewards.Experience == 23852 && progress.Gil == purse + 59630 && progress.ItemCount(209) == 1, "the perfect score awards experience, gil and a Protect Ring");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Quiz encounter failed: {message}.");
        }
    }
}
