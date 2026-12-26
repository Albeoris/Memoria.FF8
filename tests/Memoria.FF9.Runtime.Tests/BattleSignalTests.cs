using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

/// <summary>Individual battle effects that signal the event interpreter.</summary>
public static class BattleSignalTests
{
    public static void CheckFinalSequence(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 9000;
            member.Level = 70;
        }
        byte[] globals = new byte[2048];
        globals[199] = 0x20;
        Ff9Battle battle = new(resources.LoadBattle(938), progress, resources.Party, globals, seed: 26);
        List<int> fades = [];
        battle.Sound += sound =>
        {
            if (sound is { Command: 0x8601, Parameter: 30, Value: 0 })
            {
                fades.Add(battle.Frame);
            }
        };
        AdvanceTo(370);
        ((Memoria.FF9.Events.IBattleEventHost)battle).WriteMember(4, 36, 1);
        AdvanceTo(805);
        Require(battle.CurrentTiming is { Kind: BattleActionKind.ScriptSequence, Ability: 4, Start: 675, End: 1506 }, "the final script starts its own sequence");
        Require(fades.Count == 0 && globals[199] == 0x20 && battle.Fade == null, "precomputation did not advance either event wait");
        battle.Tick(battle.AutoPlayInput());
        Require(fades.SequenceEqual([805]) && globals[199] == 0x20, "the first signal fades music and the script clears just the handshake bit");
        AdvanceTo(1473);
        Require(battle.Fade == null && globals[199] == 0x20, "the second wait remains active");
        battle.Tick(battle.AutoPlayInput());
        Require(battle.Fade is { StartFrame: 1473, Frames: 1, Red: 255, Green: 255, Blue: 255 } && globals[199] == 0x30, "the second signal starts the installed screen fade");
        AdvanceTo(1506);
        Require(battle.SequencePlaying && !battle.Finished && battle.Result == 0, "the exit waits for effect completion");
        battle.Tick(battle.AutoPlayInput());
        Require(!battle.SequencePlaying && !battle.Finished && battle.Result == 5, "the post-battle event runs before returning to the field");
        AdvanceTo(1513);
        Require(battle.Finished && battle.NextMap == 2929 && fades.Count == 1, "the event returns to the selected map after a single music fade");

        void AdvanceTo(int frame)
        {
            while (battle.Frame < frame && !battle.Finished)
            {
                battle.Tick(battle.AutoPlayInput());
            }
            Require(battle.Frame == frame, "the battle did not exit prematurely");
        }
    }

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
