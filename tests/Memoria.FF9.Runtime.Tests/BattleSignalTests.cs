using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

/// <summary>Isolated to the battle effect with a script-visible event signal.</summary>
public static class BattleSignalTests
{
    public static void Run(string gameRoot)
    {
        using Ff9Resources resources = new(gameRoot);
        BattleResources encounter = resources.LoadBattle(337);
        BattleSequenceSignal signal = encounter.SequenceSignals[1];
        Require(signal is { EffectId: 418, Callback: 112, TriggerFrame: 224, FinishFrame: 249 }, "installed effect states and callback");

        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 2, 7, -1];
        byte[] globals = new byte[2048];
        globals[199] = 0x20;
        Ff9Battle battle = new(encounter, progress, resources.Party, globals, seed: 1);
        for (int i = 0; i < 3000 && !battle.Actions.Any(action => action.Kind == BattleActionKind.ScriptSequence); i++)
        {
            battle.Tick(battle.AutoPlayInput());
        }

        BattleAction start = battle.Actions.Single(action => action.Kind == BattleActionKind.ScriptSequence);
        Require(start.Ability == 1 && battle.SequencePlaying && !battle.Finished, "script started the effect");
        while (battle.Frame < start.Frame + signal.TriggerFrame)
        {
            Require((globals[199] & 16) == 0 && !battle.Finished, "the interruption waits for the callback");
            battle.Tick();
        }

        Require((globals[199] & 16) == 0, "frame before callback");
        battle.Tick();
        Require((globals[199] & 48) == 48 && battle.SequencePlaying, "callback preserves unrelated event flags");
        while (battle.Frame < start.Frame + signal.FinishFrame)
        {
            Require(!battle.Finished && battle.SequencePlaying, "sequence remains busy through recovery");
            battle.Tick();
        }

        battle.Tick();
        Require(!battle.SequencePlaying, "effect returns after the final state");
        for (int i = 0; i < 120 && !battle.Finished; i++)
        {
            battle.Tick(battle.AutoPlayInput());
        }

        Require(battle.Finished && battle.Result == 5 && !battle.Rewards.Paid, "scripted interruption reaches the result event");
    }

    private static void Require(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Battle signal test failed: {name}.");
        }
    }
}
