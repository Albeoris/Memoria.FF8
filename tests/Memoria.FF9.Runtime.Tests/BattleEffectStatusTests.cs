using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static class BattleEffectStatusTests
{
    public static void CheckPotion(Ff9Resources resources, int effect)
    {
        int item = effect switch
        {
            8 => 236,
            141 => 237,
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        foreach (bool waiting in new[] { true, false })
        {
            GameProgress progress = new() { LastBattle = 884 };
            PartyState.Initialize(resources.Party, progress);
            progress.Party.Slots = [5, 1, 2, 3];
            progress.AddItem(item, 1);
            byte[] globals = new byte[2048];
            Ff9Battle initial = new(resources.LoadBattle(884), progress, resources.Party, globals, seed: 26, retainEffectGraphics: false);
            BattleUnit actor = initial.Units[0];
            actor.Queued = waiting;
            actor.Stance = waiting ? new BattleStance(9, 1, true) : null;
            actor.Hp = 1;
            Ff9Battle.Command potion = new(BattleActionKind.Item, 0, 1, item, 51);
            Ff9Battle.Command turn = new(BattleActionKind.Attack, 0, 16, 176, 1);
            Ff9Battle.Snapshot saved = initial.Capture(false) with { Queue = waiting ? [potion, turn] : [potion] };
            Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
            int before = progress.ItemCount(item);
            battle.Tick();
            BattleCommandTiming timing = battle.CurrentTiming ?? throw new InvalidOperationException("Expected an Auto-Potion command.");
            while (battle.Frame <= timing.Impact && !battle.Finished)
            {
                battle.Tick();
            }
            progress.Ticks = battle.Frame;
            battle = Ff9Battle.Restore(resources, progress, globals, battle.Capture(false), retainEffectGraphics: true);
            BattlePerformance.Playback clip = battle.Performance!.Effects.Single();
            int last = clip.Frames[^1].Poses.Single(pose => pose.Slot == 0).Pose.Motion;
            int end = effect == 8 ? 104 : waiting ? 111 : 117;
            if (clip.EffectId != effect || timing.End != end || last != (waiting ? 9 : 0))
            {
                throw new InvalidDataException($"Unexpected recovery after effect {effect}. Motion {last} at {timing.End}.");
            }
            while (battle.Frame < end && !battle.Finished)
            {
                battle.Tick();
            }
            if (battle.Frame != end || battle.Units[0].CommandIdle != waiting || progress.ItemCount(item) != before - 1 || battle.Units[0].Hp <= 1)
            {
                throw new InvalidDataException($"The reaction did not preserve the pending order and apply item {item} once.");
            }
        }
    }

    public static void CheckRoulette(Ff9Resources resources)
    {
        BattleEffectActorRules rules = resources.Catalog.BattleModels.EffectActorRules;
        if (rules.ProbeMissingTarget != 237 || rules.MissingTargetStatus != (uint)BattleCondition.Death)
        {
            throw new InvalidDataException("Unexpected missing target query in battle actor metadata.");
        }

        GameProgress progress = new() { LastBattle = 884 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [5, 1, 2, 3];
        Ff9Battle battle = new(resources.LoadBattle(884), progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false);
        BattleAction action = new(0, BattleActionKind.Spell, 0, 16, 82, 25, 0, false, false);
        Ff9Battle.Command order = new(action.Kind, action.Slot, action.TargetMask, action.Ability, 24);
        CheckSpin(230, 271);
        for (int slot = 1; slot < 4; slot++)
        {
            ((Memoria.FF9.Events.IBattleEventHost)battle).WriteMember(slot, 33, 0);
        }
        CheckSpin(222, 263);
        for (int slot = 1; slot < 4; slot++)
        {
            ((Memoria.FF9.Events.IBattleEventHost)battle).WriteMember(slot, 32, 0);
            battle.Units[slot].Hp = 0;
            battle.Units[slot].UpdateHealth();
        }
        CheckSpin(222, 263);

        void CheckSpin(int impact, int end)
        {
            BattlePerformance execution = new(battle, action, null, order);
            if (execution.Timing.Impact != impact || execution.Timing.End != end || execution.TargetsAt(impact) != 16)
            {
                throw new InvalidDataException($"Roulette failed to skip unavailable slots before the selected target. Got {execution.Timing}.");
            }
        }
    }

    private static void CheckPlayerReset(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 938 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        progress.Party.Members[0].EquippedSupport = 1UL << (int)SupportAbility.AutoHaste;
        byte[] globals = new byte[2048];
        globals[199] = 0x20;
        Ff9Battle initial = new(resources.LoadBattle(938), progress, resources.Party, globals, seed: 26, retainEffectGraphics: false);
        Ff9Battle.Command order = new(BattleActionKind.ScriptSequence, 4, 1, 6);
        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, initial.Capture(false) with { Queue = [order] }, retainEffectGraphics: false);
        while (battle.Frame < 164 && !battle.Finished)
        {
            battle.Tick();
        }
        BattleUnit actor = battle.Units[0];
        actor.PulseTime[16] = 400;
        actor.StatusTime[27] = 600;
        if (actor.PermanentStatuses == 0 || actor.ImmuneStatuses == 0 || battle.Frame != 164)
        {
            throw new InvalidDataException("Expected Auto-Haste and Slow immunity before the second callback.");
        }
        battle.Tick();
        progress.Ticks = battle.Frame;
        battle = Ff9Battle.Restore(resources, progress, globals, battle.Capture(false), retainEffectGraphics: false);
        battle.Tick();
        actor = battle.Units[0];
        if (actor.Status != 0 || actor.PermanentStatuses != 0 || actor.ImmuneStatuses != 0 || actor.StatusTime.Any(value => value != 0) || actor.PulseTime.Any(value => value != 0))
        {
            throw new InvalidDataException("Player status initialization must survive an in-flight restore.");
        }
    }

    public static void Check(Ff9Resources resources, int effect)
    {
        if (effect == 497)
        {
            CheckPlayerReset(resources);
        }
        (int encounter, int sequence) = effect switch
        {
            431 => (525, 9),
            432 => (211, 12),
            438 => (889, 4),
            439 => (931, 3),
            497 => (938, 6),
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        GameProgress progress = new() { LastBattle = encounter };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        byte[] globals = new byte[2048];
        globals[199] = 0x20;
        Ff9Battle initial = new(resources.LoadBattle(encounter), progress, resources.Party, globals, seed: 26, retainEffectGraphics: false);
        Ff9Battle.Command order = new(BattleActionKind.ScriptSequence, 4, 16, sequence);
        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, initial.Capture(false) with { Queue = [order] }, retainEffectGraphics: false);
        int[] offsets = effect switch
        {
            431 => [55],
            432 or 438 => [51],
            439 => [62],
            497 => [85, 164],
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        BattleUnit enemy = battle.Units.Single(unit => unit.Slot == 4);
        enemy.Status |= (uint)(BattleCondition.Blind | BattleCondition.Stop);
        battle.Tick();
        Require(battle.Performance?.Effects.Single().EffectId == effect && battle.Performance.StatusResets.Count == offsets.Length, "one timeline entry for each reset");
        foreach (int offset in offsets)
        {
            while (battle.Frame < offset && !battle.Finished)
            {
                battle.Tick();
            }
            Require(battle.Frame == offset && enemy.Has(BattleCondition.Blind), "no premature removal");
            uint before = enemy.Status;
            Restore();
            Require(enemy.Status == before, "rebuilding the timeline has no side effects");
            battle.Tick();
            uint retained = (uint)(BattleCondition.EasyKill | BattleCondition.Death | BattleCondition.LowHp | BattleCondition.Stop) | enemy.PermanentStatuses;
            Require(enemy.Status == (before & retained) && !enemy.Has(BattleCondition.Blind), "only removable conditions are cleared on the callback frame");
            enemy.Status |= (uint)BattleCondition.Blind;
            Restore();
            battle.Tick();
            Require(enemy.Has(BattleCondition.Blind), "no replay on resume");
        }

        void Restore()
        {
            progress.Ticks = battle.Frame;
            battle = Ff9Battle.Restore(resources, progress, globals, battle.Capture(false), retainEffectGraphics: false);
            enemy = battle.Units.Single(unit => unit.Slot == 4);
        }

        void Require(bool condition, string detail)
        {
            if (!condition)
            {
                throw new InvalidOperationException($"Effect {effect}, frame {battle.Frame}, status {enemy.Status:X8} failed checkpoint '{detail}'.");
            }
        }
    }
}
