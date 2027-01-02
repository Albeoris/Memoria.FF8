using System.Text.Json;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleGiftTests
{
    internal static void Run(Ff9Resources resources)
    {
        TestManualRequest(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        progress.Inventory.Clear();
        progress.AddItem(254, 9);
        byte[] globals = new byte[2048];

        // Only the first five requests take ore. The party must earn each
        // subsequent gift through the preceding encounter's result script.
        foreach (int id in new[] { 251, 192, 841, 216, 188, 365, 631, 723, 920 })
        {
            progress.LastBattle = id;
            Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
            GameProgress? other = null;
            byte[]? variables = null;
            Ff9Battle? copy = null;
            int gifts = 0;
            while (battle.Frame < 1200 && !battle.Finished)
            {
                if (battle.ReadySlot.HasValue && copy == null)
                {
                    Resume();
                }

                FieldInput input = battle.AutoPlayInput();
                int actions = battle.Actions.Count;
                battle.Tick(input);
                progress.Ticks++;
                if (copy != null)
                {
                    Require(input == copy.AutoPlayInput(), "same menu decision after loading");
                    copy.Tick(input);
                    other!.Ticks++;
                    Require(battle.Result == copy.Result && battle.Finished == copy.Finished && globals.SequenceEqual(variables!), "same script progression");
                }

                if (battle.Actions.Count != actions && battle.Actions[^1] is { Kind: BattleActionKind.Item } item)
                {
                    gifts++;
                    Require(copy != null && item.Program == 74 && item.TargetMask == 16, "a requested gem goes to the speaker");
                    Require(((IEventHost)battle).ReadSystem(28) == 14 && ((IEventHost)battle).ReadSystem(29) == item.Ability, "item contact writes the reaction operands");
                    Resume();
                    Require(((IEventHost)copy!).ReadSystem(28) == 14 && ((IEventHost)copy).ReadSystem(29) == item.Ability, "the pending reaction keeps its operands");
                }
            }

            Require(gifts > 0 && battle.Finished && battle.Result == 1 && battle.Rewards.Paid, "the encounter script controls the result and payout");
            Require(battle.Actions[0].Kind == BattleActionKind.EnemyCommand && battle.Actions.All(action => action.Program is 64 or 74), "the opening request and replies complete without attacking");
            Require(copy != null && copy.Actions.SequenceEqual(battle.Actions) && BattleSnapshotTests.Encode(progress).SequenceEqual(BattleSnapshotTests.Encode(other!)), "identical grants, inventory and RNG after resuming");

            void Resume()
            {
                copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out other, out variables);
            }

            void Require(bool condition, string description)
            {
                if (!condition)
                {
                    throw new InvalidOperationException($"Gift encounter {id} failed at frame {battle.Frame} during {description}.");
                }
            }
        }

        if (progress.ItemCount(254) != 0 || progress.ItemCount(227) != 0 || progress.ItemCount(204) != 1 || globals[194] != 255 || (globals[198] & 1) == 0)
        {
            throw new InvalidOperationException("The final gift did not consume the diamond, award the accessory and unlock close attacks.");
        }
    }

    private static void TestManualRequest(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 251 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        progress.AddItem(254, 1);
        byte[] globals = new byte[2048];
        Ff9Battle manual = new(resources.LoadBattle(progress.LastBattle), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        while (manual.Frame < 600 && !manual.Finished)
        {
            manual.Tick();
            progress.Ticks++;
            if (manual.BattleMessage == null || manual.BattleTitle || manual.CurrentTiming is not { Kind: BattleActionKind.EnemyCommand } timing || manual.Resources.Scene.Attacks[timing.Ability].Program != 64)
            {
                continue;
            }

            Ff9Battle.Snapshot saved = manual.Capture(false);
            using JsonDocument document = JsonDocument.Parse(BattleSnapshotTests.Encode(saved));
            if (saved.RequestedGem.HasValue || document.RootElement.TryGetProperty(nameof(saved.RequestedGem), out _))
            {
                throw new InvalidOperationException("Manual dialogue must not run or serialize the automatic gift planner.");
            }
            Ff9Battle automatic = BattleSnapshotTests.Resume(resources, manual, progress, globals, out GameProgress other, out byte[] variables);
            ulong random = other.Random.State;
            int stock = other.ItemCount(254);
            automatic.AutoPlayInput();
            if (automatic.Capture(false).RequestedGem != 254 || other.Random.State != random || other.ItemCount(254) != stock || !globals.SequenceEqual(variables))
            {
                throw new InvalidOperationException("Automatic play must read the restored request without applying a command.");
            }

            // A prior save may retain the first request after the gem's name has left the screen.
            Ff9Battle.Snapshot legacy = saved with { RequestedGem = 254, Text = saved.Text with { Message = null } };
            Ff9Battle restored = Ff9Battle.Restore(resources, progress, globals, legacy, retainEffectGraphics: false);
            restored = BattleSnapshotTests.Resume(resources, restored, progress, globals, out progress, out globals);
            if (restored.Capture(false).RequestedGem != 254)
            {
                throw new InvalidOperationException("Saving a restored encounter must retain its prior request.");
            }
            while (restored.Frame < 1200 && !restored.Finished)
            {
                restored.Tick(restored.AutoPlayInput());
                progress.Ticks++;
                if (restored.Actions.Any(action => action is { Kind: BattleActionKind.Item, Ability: 254, TargetMask: 16 }))
                {
                    return;
                }
            }
            throw new InvalidOperationException("The legacy request did not reach its target through the item menu.");
        }
        throw new InvalidOperationException("The friendly encounter did not display its opening request.");
    }
}
