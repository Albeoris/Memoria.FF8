namespace Memoria.FF7.Runtime;

public readonly record struct Ff7VincentBattleForm(byte Index, uint OriginalMaxHitPoints, sbyte MagicDefenseModifier, bool PendingModel)
{
    internal const uint ProtectedStatuses = 0x00800840;
    internal sbyte DexterityModifier => Index switch
    {
        0 => 50,
        1 => -20,
        _ => 0
    };

    internal string ModelPrefix => Index switch
    {
        0 => "sj",
        1 => "sk",
        2 => "sl",
        3 => "sm",
        _ => throw new InvalidDataException("Invalid Vincent model.")
    };

    internal uint MaxHitPoints => Math.Min(9999u, Index switch
    {
        0 => OriginalMaxHitPoints * 13 / 10,
        1 => OriginalMaxHitPoints * 2,
        _ => OriginalMaxHitPoints
    });

    internal Ff7VincentBattleForm WithDefenseChange(int change)
    {
        return this with { MagicDefenseModifier = (sbyte)Math.Clamp(MagicDefenseModifier + change, -100, 100) };
    }

    internal Ff7BattleAiActor RestoreVitals(Ff7BattleAiActor actor)
    {
        return actor with { HitPoints = Math.Min(actor.HitPoints, OriginalMaxHitPoints), MaxHitPoints = OriginalMaxHitPoints, Conditions = actor.Conditions & ~0x10u };
    }

    internal Ff7BattleActorState Restore(Ff7BattleActorState actor)
    {
        return actor with { Actor = RestoreVitals(actor.Actor), VincentForm = null };
    }

    internal void Validate(Ff7BattleActorState actor, Ff7BattleSnapshot snapshot)
    {
        if (actor.Identity != 7 || actor.Actor.Slot >= 3 || actor.RemovedFromParty || Index >= 4 || OriginalMaxHitPoints is 0 or > 9999 || MagicDefenseModifier is < -100 or > 100 || actor.Actor.MaxHitPoints != MaxHitPoints || actor.Actor.HitPoints is 0 || actor.Actor.HitPoints > MaxHitPoints || (actor.Actor.Statuses & (ProtectedStatuses | 1)) != 0 || (actor.Actor.Conditions & 0x10) == 0 || snapshot.AiGlobalMemory is not { Length: 64 } globals || globals[7] != Index)
        {
            throw new InvalidDataException("Invalid saved Vincent battle form.");
        }
        if (PendingModel && (snapshot.Action is not { Applied: true, Command: { CommandId: (byte)Ff7BattleCommand.Limit, Argument: >= 0xAD and <= 0xB0 } } action || action.Command.ActorSlot != actor.Actor.Slot))
        {
            throw new InvalidDataException("Missing Vincent transformation action.");
        }
    }
}

public sealed partial class Ff7BattleSession
{
    private static bool IsVincentStrike(Ff7BattleQueuedCommand command)
    {
        return command is { CommandId: (byte)Ff7BattleCommand.Limit, ActorSlot: >= 0 and < 3, GuestAttack: false, Argument: >= 0x70 and <= 0x77 };
    }

    private Ff7BattleActionState AdvanceVincentModel(Ff7BattleActionState action, byte opcode, byte operand)
    {
        int slot = action.Command.ActorSlot;
        Ff7BattleActorState source = Actor(slot);
        if (source.VincentForm is not { PendingModel: true } form || opcode == 0xAC && operand != form.Index)
        {
            throw new InvalidDataException("A Vincent model transfer has no matching battle form.");
        }
        if (opcode == 0xAC)
        {
            return action;
        }
        Replace(source with { VincentForm = form with { PendingModel = false } });
        Ff7BattleActorModelState model = ActorModelState(slot);
        Ff7BattleWorldJoint[] joints = new Ff7BattleWorldJoint[animations!.BoneCount(form.ModelPrefix)];
        var first = animations.Get(form.ModelPrefix, operand).Advance(new());
        ReadLiveJoints(joints, form.ModelPrefix, (first.State.ClipIndex, first.State.ClipFrame), slot, PosedActorPlacement(slot), LiveActorModelOutput(slot).PoseTransform);
        ReplaceActorModel(model with { Action = operand, Pose = first.State, Render = null, Joints = joints, Ready = false, Limit = null, PresentedFrog = false });
        return action with { Animation = operand, Pose = first.State };
    }

    private void RestoreVincentModel(int slot)
    {
        if (animations is null || state.ActorModels.Length == 0)
        {
            return;
        }
        Ff7BattleActorModelState model = ActorModelState(slot);
        string prefix = ActorModel(slot);
        Ff7BattleWorldJoint[] joints = new Ff7BattleWorldJoint[animations.BoneCount(prefix)];
        ReplaceActorModel(model with { Action = Actor(slot).Actor.IdleAction, Pose = null, Ready = true, Limit = null, IdleStarted = PresentationTick, Reaction = false, ReactionKnockedOut = false, LinkedAction = false, PendingSince = -1, Render = null, Joints = joints });
        ReadLiveJoints(joints, prefix, VisualPose(slot), slot, PosedActorPlacement(slot), LiveActorModelOutput(slot).PoseTransform);
    }

    private void EnterVincentForm(Ff7BattleQueuedCommand command, Ff7BattleActorState source, byte index)
    {
        if (source.Identity != 7 || source.VincentForm.HasValue || index >= 4 || command.Argument is < 0xAD or > 0xB0 || command.MimeSource is not null)
        {
            throw new InvalidDataException("Invalid FFVII Vincent transformation.");
        }
        Ff7BattleAiActor native = source.Actor;
        int defense = index switch { 1 or 2 => 50, 3 => 100, _ => 0 };
        int magicDefense = index switch { 1 => -70, 3 => 100, _ => 0 };
        int evasion = index switch { 0 => 20, 2 => 50, _ => 0 };
        Ff7VincentBattleForm form = new(index, native.MaxHitPoints, (sbyte)Math.Clamp(source.DefensiveModifier + magicDefense, -100, 100), animations is not null);
        uint statuses = native.Statuses & ~Ff7VincentBattleForm.ProtectedStatuses;
        Replace(source with
        {
            VincentForm = form,
            Defending = false,
            LimitGauge = Ff7NativeBattleLimits.Consume(source.LimitGauge),
            DefensiveModifier = (sbyte)Math.Clamp(source.DefensiveModifier + defense, -100, 100),
            EvasionModifier = (sbyte)Math.Clamp(source.EvasionModifier + evasion, -100, 100),
            Actor = native with { Conditions = native.Conditions | 0x10, Statuses = statuses, HitPoints = form.MaxHitPoints, MaxHitPoints = form.MaxHitPoints },
            Timers = Ff7NativeBattleStatusClock.Apply(source.Timers, native.Statuses, statuses)
        });
        byte[] globals = state.AiGlobalMemory!.ToArray();
        globals[7] = index;
        state = state with { AiGlobalMemory = globals, Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, new(0, native.Slot, 0xFF, 0, 0)) };
    }
}
