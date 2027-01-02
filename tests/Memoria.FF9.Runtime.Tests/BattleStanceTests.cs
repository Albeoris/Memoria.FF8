using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleStanceTests
{
    internal static void TestStances(Ff9Resources resources)
    {
        TestDefend(resources, false);
        TestDefend(resources, true);
        TestDamage(resources, false);
        TestDamage(resources, true);
        TestRecovery(resources, false);
        TestRecovery(resources, true);
    }

    internal static void TestMissingSequenceClip(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        Ff9Battle battle = new(resources.LoadBattle(935), progress, resources.Party, new byte[2048], seed: 1, retainEffectGraphics: false);
        BattleVisualSequence script = BattleVisualSequence.Read(resources.BattleSequence(935).Span, 0);
        int[] clips = script.Steps.Where(step => step.Operation == BattleVisualOperation.Animation).Select(step => step.Value).ToArray();
        Require(clips.Length == 5 && !resources.HasAnimation(clips[2]), "the approach has an absent clip between two available animations");

        BattleAction action = new(0, BattleActionKind.EnemyCommand, 4, 1, 0, 0, 0, false, false);
        Ff9BattleEffectSequence sequence = new(battle.Rig, script, battle, action);
        int approach = script.Steps.Single(step => step.Operation == BattleVisualOperation.Approach).Value;
        int missing = battle.Rig.Clip(clips[0]).FrameCount + approach;
        Ff9BattleEffectPose previous = sequence[missing - 1];
        Require(previous.AnimationId == clips[1], "the approach samples its own motion");
        for (int tick = 0; tick < 2; tick++)
        {
            Ff9BattleEffectPose held = sequence[missing + tick];
            Require(held.AnimationId == previous.AnimationId && held.MotionFrame == previous.MotionFrame, "an unavailable clip preserves the previous skeletal pose");
        }
        Require(sequence.AnimationEnds.Contains(missing + 2) && sequence[missing + 2].AnimationId == clips[3], "the explicit wait includes the absent clip's one tick before the return");

        BattleVisualStep[] steps = [new(BattleVisualOperation.Animation, clips[2]), new(BattleVisualOperation.WaitAnimation, 1)];
        Ff9BattleEffectSequence only = new(battle.Rig, new BattleVisualSequence([], steps), battle, action);
        Require(only.Count == 1 && only[0].AnimationId == null, "an absent first clip keeps the standing pose for exactly one animation tick");
    }

    private static Ff9Battle Ready(Ff9Resources resources, GameProgress progress, byte[] globals)
    {
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, -1, -1];
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        foreach (BattleUnit unit in battle.Units)
        {
            unit.Atb = unit.Slot == 0 ? unit.MaxAtb : 0;
        }
        for (int i = 0; i < 20 && battle.ReadySlot == null; i++)
        {
            battle.Tick();
        }
        Require(battle.ReadySlot == 0, "the submitted actor is ready");
        return battle;
    }

    private static void TestDefend(Ff9Resources resources, bool weak)
    {
        GameProgress progress = new() { LastBattle = 336 };
        byte[] globals = new byte[2048];
        Ff9Battle battle = Ready(resources, progress, globals);
        BattleUnit actor = battle.Units[0];
        if (weak)
        {
            ((IBattleEventHost)battle).WriteMember(0, 36, 1);
        }
        int rise = weak ? 11 : 10;
        int start = battle.Frame;
        int duration = battle.Rig.Clip(actor, rise).FrameCount;
        int guard = battle.Rig.Clip(actor, 12).FrameCount;
        battle.Tick(new FieldInput(Ff9Session.CancelButton));
        Require(actor.Stance == new BattleStance(rise, 0, true) && actor.Queued && !actor.Has(BattleCondition.Defend), "readying uses the current idle variant before protection");
        Require(Ff9BattlePose.StandMotion(actor) == rise && Ff9BattlePose.AnimationTick(actor, 300) == 0, "the visual transition starts at the clip origin");

        actor.Status |= (uint)BattleCondition.Stop;
        battle.Tick();
        Require(actor.Stance?.Frame == 0, "stopped actors do not advance their animation");
        progress.Ticks = battle.Frame;
        Ff9Battle resumed = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress other, out byte[] variables);
        actor = resumed.Units[0];
        actor.Status &= ~(uint)BattleCondition.Stop;
        for (int tick = 1; tick <= duration; tick++)
        {
            resumed.Tick();
            Require(actor.Stance == new BattleStance(rise, tick, true) && resumed.CurrentTiming == null, "all frames of the installed transition must finish");
        }
        resumed.Tick();
        BattleCommandTiming timing = resumed.CurrentTiming ?? throw new InvalidOperationException("The prepared guard did not start.");
        Require(timing.Start == start + duration + 2 && timing.End == timing.Start + guard && timing.Impact == timing.Start, "the protection and recovery clocks use different clips");
        Require(actor.Stance == new BattleStance(12, 0, false) && actor.Has(BattleCondition.Defend) && actor.Queued && resumed.Actions.Count == 1, "guard applies once at the start of the crouch");
        other.Ticks = resumed.Frame;
        Ff9Battle.Snapshot saved = resumed.Capture(false);
        BattlePerformance.Snapshot performing = saved.Performance!;
        Require(performing.Opening.Actors[0].Stance == new BattleStance(9, 1, false), "launch uses the command-ready clip with the queue flag cleared");

        if (!weak)
        {
            BattleCommandTiming legacy = timing with { End = timing.Start + 1 };
            saved.Units[0] = saved.Units[0] with { Pose = saved.Units[0].Pose with { Stance = null } };
            performing.Opening.Actors[0] = performing.Opening.Actors[0] with { Stance = null };
            Ff9Battle old = Ff9Battle.Restore(resources, other, variables, saved with { Performance = performing with { Timing = legacy } }, retainEffectGraphics: false);
            Require(old.CurrentTiming == legacy && Ff9BattlePose.StandMotion(old.Units[0]) == 13, "an older guard keeps its recorded end and pose from status");
            old.Tick();
            Require(old.CurrentTiming == null && old.Actions.Count == 1 && !old.Units[0].Queued, "the earlier command retires without replaying the guard");
            return;
        }

        Ff9Battle copy = BattleSnapshotTests.Resume(resources, resumed, other, variables, out _, out _);
        while (copy.Frame <= timing.End)
        {
            copy.Tick();
        }
        actor = copy.Units[0];
        Require(actor.Stance == new BattleStance(13, 0, false) && !actor.Queued && actor.Atb < actor.MaxAtb, "guard loops only after the crouching animation finishes");
        actor.Atb = actor.MaxAtb;
        copy.Tick();
        copy.Tick(new FieldInput(Ff9Session.CancelButton));
        Require(actor.Stance == new BattleStance(14, 0, true) && !actor.Has(BattleCondition.Defend), "the following order leaves guard through its own transition");
        int leave = copy.Rig.Clip(actor, 14).FrameCount;
        BattleCommandTiming next = BattleTestInput.WaitForCommand(copy, "The second guard did not start.");
        Require(next.Start == timing.End + 3 + leave && copy.Actions.Count == 2, "the next command waits for the full guard exit");
    }

    private static void TestDamage(Ff9Resources resources, bool heavy)
    {
        Ff9Battle battle = Ready(resources, new GameProgress { LastBattle = 336 }, new byte[2048]);
        BattleUnit first = battle.Units[0];
        BattleUnit next = battle.Units[1];
        next.Atb = next.MaxAtb;
        battle.Tick(new FieldInput(Ff9Session.CancelButton));
        first.ShowImpact(battle.Frame - 1, 1, false, heavy ? 0x81 : 0, hitMotion: true);
        battle.Tick();
        Require(first.Stance?.Motion == (heavy ? 3 : 2), "damage interrupts the waiting animation");
        battle.Tick(new FieldInput(Ff9Session.CancelButton));
        Require(next.CommandIdle, "a second actor may queue while the first recovers");
        List<int> motions = [];
        for (int i = 0; i < 120 && first.CommandIdle; i++)
        {
            if (motions.Count == 0 || motions[^1] != first.Stance!.Value.Motion)
            {
                motions.Add(first.Stance!.Value.Motion);
            }
            Require(battle.CurrentTiming == null && battle.Actions.Count == 0, "a later request cannot overtake the recovering actor");
            battle.Tick();
        }
        Require(motions.SequenceEqual(heavy ? [3, 6, 11] : [2, 10]) && battle.Actions is [{ Slot: 0 }], "damage recovers by the correct readying path");
        Require(next.Stance is { Motion: 9, Waiting: true }, "the waiting actor has reached the ready loop");
        if (heavy)
        {
            ((IBattleEventHost)battle).WriteMember(1, 36, 0);
            battle.Tick();
            Require(next.Knockout is { Motion: 32, Frame: 0 } && !next.Queued, "a knockout without recoil first lowers the waiting weapon");
            int remaining = battle.Rig.Clip(next, 32).FrameCount;
            for (int i = 0; i < remaining; i++)
            {
                battle.Tick();
            }
            Require(next.Knockout is { Motion: 7, Frame: 0 }, "the normal collapse starts after lowering the weapon");
            return;
        }

        ((IBattleEventHost)battle).WriteMember(1, 34, 0);
        Require(next.Stance == new BattleStance(32, 0, false) && !next.Queued, "cancelling an already raised order returns the weapon to idle");
        int frames = battle.Rig.Clip(next, 32).FrameCount;
        for (int i = 0; i <= frames; i++)
        {
            battle.Tick();
        }
        Require(next.Stance == null && battle.Actions.Count == 1, "the cancelled order cannot execute after recovery");
    }

    private static void TestRecovery(Ff9Resources resources, bool weak)
    {
        GameProgress progress = new() { LastBattle = 336 };
        byte[] globals = new byte[2048];
        Ff9Battle battle = Ready(resources, progress, globals);
        BattleUnit actor = battle.Units[0];
        if (weak)
        {
            ((IBattleEventHost)battle).WriteMember(0, 36, 1);
        }
        actor.ShowImpact(battle.Frame - 1, 1, false, 0x81, hitMotion: true);
        AdvanceClip(3);
        Require(actor.Stance == new BattleStance(6, 0, false), "a surviving target gets up after the heavy hit");
        progress.Ticks = battle.Frame;
        battle = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
        actor = battle.Units[0];
        AdvanceClip(6);
        if (!weak)
        {
            Require(actor.Stance == new BattleStance(5, 0, false), "a healthy target also rises from the kneeling pose");
            AdvanceClip(5);
        }
        Require(actor.Stance == null && Ff9BattlePose.StandMotion(actor) == (weak ? 1 : 0), "recovery returns to the current idle stance");

        void AdvanceClip(int motion)
        {
            int duration = battle.Rig.Clip(actor, motion).FrameCount;
            for (int tick = 0; tick < duration; tick++)
            {
                Require(actor.Stance == new BattleStance(motion, tick, false), "recovery plays its entire installed clip");
                battle.Tick();
            }
        }
    }

    private static void Require(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Battle stance test failed for {name}.");
        }
    }
}
