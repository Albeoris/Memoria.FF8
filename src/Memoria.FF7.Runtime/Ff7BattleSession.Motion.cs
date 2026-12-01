using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7BattlePosition(int X, int Y, int Z)
{
    public Vector3 ToVector() => new(X, Y, Z);
    public static Ff7BattlePosition FromVector(Vector3 position) => new((int)position.X, (int)position.Y, (int)position.Z);
    public static Ff7BattlePosition operator +(Ff7BattlePosition a, Ff7BattlePosition b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Ff7BattlePosition operator -(Ff7BattlePosition a, Ff7BattlePosition b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Ff7BattlePosition operator /(Ff7BattlePosition value, int divisor) => new(value.X / divisor, value.Y / divisor, value.Z / divisor);
}

public sealed record Ff7BattleMotion(Ff7BattlePosition Position, Ff7BattlePosition Step, int Remaining, short[]? VerticalSteps = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool WrapHorizontalPosition { get; init; }

    public Ff7BattleMotion Advance()
    {
        if (Remaining == 0)
        {
            return this;
        }
        Ff7BattlePosition delta = VerticalSteps is { } heights ? Step with { Y = heights[heights.Length - Remaining] } : Step;
        Ff7BattlePosition position = Position + delta;
        if (WrapHorizontalPosition)
        {
            position = position with { X = unchecked((short)position.X), Z = unchecked((short)position.Z) };
        }
        return this with { Position = position, Remaining = Remaining - 1 };
    }
}

public sealed partial class Ff7BattleSession
{
    public Ff7BattlePlacement VisualPlacement(int slot) => VisualPlacement(slot, FindActorModelState(slot));

    private Ff7BattlePlacement VisualPlacement(int slot, Ff7BattleActorModelState? model)
    {
        Ff7BattlePlacement home = HomePlacement(slot);
        Vector3 position = model?.Position?.ToVector() ?? home.Position;
        int yaw = model?.FacingYaw ?? home.Yaw;
        if (state.Action is { } action && action.Command.ActorSlot == slot)
        {
            return home with { Position = action.Motion?.Position.ToVector() ?? position, Yaw = action.FacingYaw ?? yaw };
        }
        if (slot >= 3 || !IsAlive(Actor(slot)))
        {
            return home with { Position = position, Yaw = yaw };
        }
        if (Outcome == Ff7BattleOutcome.Escaped)
        {
            int runYaw = Layout == 4 ? state.Actors.Any(actor => actor.Actor.Slot >= 4 && IsAlive(actor) && FacingGroup(actor.Actor) == 0) ? 0 : 2048 : home.Yaw;
            int direction = runYaw == 0 ? 1 : -1;
            return home with { Position = home.Position + new Vector3(0, 0, direction * 400 * state.TerminalFrames), Yaw = runYaw };
        }
        if (Outcome == Ff7BattleOutcome.Victory && CelebrateVictory && Layout is 2 or 4)
        {
            return home with { Yaw = Layout == 2 ? 2048 : 0 };
        }
        return home with { Position = position, Yaw = yaw };
    }

    public (int Clip, int Frame) VisualPose(int slot)
    {
        Ff7BattleActorState actor = Actor(slot);
        Ff7BattleActorModelState? modelState = FindActorModelState(slot);
        if (IsGuestActorPosePaused(slot) && modelState?.Render is { } held)
        {
            return (held.Clip, held.Frame);
        }
        if (modelState?.Pose is { ClipIndex: >= 0 } modelPose)
        {
            return (modelPose.ClipIndex, modelPose.ClipFrame);
        }
        if (modelState?.IdleStarted is null && state.Action is { Pose: { ClipIndex: >= 0 } pose } action && action.Command.ActorSlot == slot)
        {
            return (pose.ClipIndex, pose.ClipFrame);
        }
        string prefix = ActorModelPrefix(actor, modelState);
        bool knockedOut = (actor.Actor.Statuses & 1) != 0;
        if (slot < 3 && state.Action is { Applied: true } && state.Sounds?.PreparedImpacts.Any(impact => impact.Target == slot) == true)
        {
            knockedOut = modelState?.PresentedKnockedOut ?? knockedOut;
        }
        if (slot < 3 && knockedOut)
        {
            const int knockedOutClip = 6;
            return (knockedOutClip, 0);
        }
        if (slot < 3 && Outcome == Ff7BattleOutcome.Victory && CelebrateVictory)
        {
            const int victoryClip = 2;
            int count = animations!.ClipFrameCount(prefix, victoryClip);
            int elapsed = Math.Max(0, state.TerminalFrames - 1);
            int frame = actor.Identity == 1 ? elapsed % count : Math.Min(elapsed, count - 1);
            return (victoryClip, frame);
        }
        if (slot < 3 && Outcome == Ff7BattleOutcome.Escaped)
        {
            const int runClip = 7;
            return (runClip, Math.Max(0, state.TerminalFrames - 1) % animations!.ClipFrameCount(prefix, runClip));
        }
        if (slot < 3 && state.EscapePoseStarted is long start && CanAct(actor))
        {
            const int runClip = 7;
            return (runClip, (int)((PresentationTick - start) % animations!.ClipFrameCount(prefix, runClip)));
        }
        int clip = actor.Actor.IdleAction;
        int frames = animations!.ClipFrameCount(prefix, clip);
        if (state.ActorModels.Length == 0 && state.Reaction is { } reaction && reaction.Slot == slot)
        {
            int hurt = actor.Actor.HurtAction;
            int elapsed = (int)((Tick - reaction.Tick) / LogicUpdatesPerPresentation);
            if (elapsed < animations.ClipFrameCount(prefix, hurt))
            {
                return (hurt, elapsed);
            }
        }
        long idleFrame = modelState?.IdleStarted is long idleStarted ? PresentationTick - idleStarted : IdlePresentationFrame(slot);
        return (clip, (int)(idleFrame % frames));
    }

    public BattleLimitAnimation? VisualLimit(int slot)
    {
        ushort? limit = VisualLimitId(slot);
        return limit is ushort id ? animations!.GetLimit(id) : null;
    }

    private ushort? VisualLimitId(int slot)
    {
        Ff7BattleActorModelState? model = FindActorModelState(slot);
        if (model is not null)
        {
            return model.Limit;
        }
        return state.Action is { Animation: >= 0, Command: { CommandId: (byte)Ff7BattleCommand.Limit } command } && command.ActorSlot == slot ? command.Argument : null;
    }

    public string ActorModelPrefix(int slot)
    {
        return ActorModelPrefix(Actor(slot), FindActorModelState(slot));
    }

    private string ActorModelPrefix(Ff7BattleActorState actor, Ff7BattleActorModelState? model)
    {
        bool frog = model?.PresentedFrog ?? (actor.Actor.Statuses & 0x800) != 0;
        return ActorModelPrefix(actor, frog && !IsGuestVitalsSlot(actor.Actor.Slot));
    }

    private static string ActorModelPrefix(Ff7BattleActorState actor, bool frog) => frog ? "rs" : Ff7BattleAnimationResources.ModelPrefix(actor.Identity, actor.Actor.Slot >= 4);

    private string ActorModel(int slot) => ActorModelPrefix(slot);

    private Vector3 BonePosition(int slot, int bone)
    {
        Ff7BattleActorModelState? model = FindActorModelState(slot);
        if (model?.Joints is { } joints && (uint)bone < joints.Length)
        {
            return joints[bone].ToVector();
        }
        return LiveBonePosition(slot, bone);
    }

    private Vector3 LiveBonePosition(int slot, int bone)
    {
        (int clip, int frame) = VisualPose(slot);
        ushort? limit = ReadLiveLimit(slot);
        return LiveBonePosition(ActorModel(slot), (clip, frame), PosedActorPlacement(slot), limit, LiveActorModelOutput(slot).PoseTransform, bone);
    }

    private void ReadLiveJoints(Span<Ff7BattleWorldJoint> joints, string prefix, (int Clip, int Frame) pose, int slot, Ff7BattlePlacement placement, BattleActorPoseTransform? transform)
    {
        ushort? limit = ReadLiveLimit(slot);
        for (int bone = 0; bone < joints.Length; bone++)
        {
            Vector3 point = LiveBonePosition(prefix, pose, placement, limit, transform, bone);
            joints[bone] = new(point.X, point.Y, point.Z);
        }
    }

    private ushort? ReadLiveLimit(int slot)
    {
        ushort? limit = VisualLimitId(slot);
        if (limit is ushort id)
        {
            // The live body still requires the selected Limit bank while using a base clip.
            _ = animations!.GetLimit(id);
        }
        return limit;
    }

    private Vector3 LiveBonePosition(string prefix, (int Clip, int Frame) pose, Ff7BattlePlacement placement, ushort? limit, BattleActorPoseTransform? transform, int bone)
    {
        return limit is ushort id
            ? animations!.LimitBonePosition(prefix, pose.Clip, pose.Frame, placement, id, bone, Vector3.Zero, transform)
            : animations!.BonePosition(prefix, pose.Clip, pose.Frame, placement, bone, transform);
    }

    private Ff7BattlePlacement HomePlacement(int slot)
    {
        if (slot >= 4)
        {
            Vector3 position = Enemy(slot).Placement.Position;
            return new(position, Ff7BattlePlacementTables.EnemyYaw(Layout, position));
        }
        int index = slot < 3 ? ActorIndex(slot) : -1;
        bool backRow = (state.Actors[index].Actor.Conditions & 0x40) != 0;
        return animations!.Placement.Party(Layout, partyActorCount, slot, index, backRow);
    }

    private Ff7BattleMotion? BeginApproach(Ff7BattleActionState action, int standoff, int steps, short[]? verticalSteps = null, int? actor = null)
    {
        Ff7BattleQueuedCommand command = action.Command;
        Ff7BattleActorState[] targets = state.Actors.Where(target => (command.TargetMask & 1 << target.Actor.Slot) != 0).ToArray();
        if (targets.Length == 0 || steps == 0)
        {
            return actor is null ? action.Motion : ActorModelState(actor.Value).Motion;
        }
        int source = actor ?? command.ActorSlot;
        Ff7BattlePosition origin = Ff7BattlePosition.FromVector(VisualPlacement(source).Position);
        if (actor is null && action.Motion is { } motion)
        {
            origin = motion.Position;
        }
        Ff7BattlePosition center = default;
        int angle = 0;
        int radii = 0;
        foreach (Ff7BattleActorState target in targets)
        {
            Ff7BattlePlacement placement = HomePlacement(target.Actor.Slot);
            center += Ff7BattlePosition.FromVector(placement.Position);
            double direction = Math.Atan2(placement.Position.X - origin.X, placement.Position.Z - origin.Z);
            angle += (int)Math.Round(direction * 4096 / Math.Tau);
            radii += CollisionRadius(target.Actor.Slot);
        }
        center /= targets.Length;
        int distance = standoff + radii / targets.Length;
        int yaw = (0x800 - angle / targets.Length) & 0xFFF;
        double radians = yaw * Math.Tau / 4096;
        int sine = (int)Math.Round(Math.Sin(radians) * 4096);
        int cosine = (int)Math.Round(Math.Cos(radians) * 4096);
        Ff7BattlePosition destination = new(center.X - (sine * distance >> 12), targets.Length == 1 && source >= 4 ? center.Y : origin.Y, center.Z + (cosine * distance >> 12));
        return new(origin, (destination - origin) / steps, steps, verticalSteps);
    }

    private Ff7BattleMotion BeginFixedActorMotion(int slot, Ff7BattleMotion? previous, ReadOnlySpan<byte> operands)
    {
        fixedActorMotionAdvanced.Add(slot);
        Ff7BattlePosition position = previous?.Position ?? Ff7BattlePosition.FromVector(VisualPlacement(slot).Position);
        Ff7BattlePosition step = new(BinaryPrimitives.ReadInt16LittleEndian(operands), 0, BinaryPrimitives.ReadInt16LittleEndian(operands[2..]));
        return new Ff7BattleMotion(position, step, operands[4]) { WrapHorizontalPosition = true }.Advance();
    }

    private Ff7BattlePosition PositionBesidePrimaryTarget(ReadOnlySpan<byte> operands)
    {
        int target = state.ModelPrimaryTarget;
        Ff7BattlePlacement placement = VisualPlacement(target);
        Ff7BattlePosition position = Ff7BattlePosition.FromVector(placement.Position);
        int distance = BinaryPrimitives.ReadInt16LittleEndian(operands) + CollisionRadius(target);
        int angle = (0x800 - placement.Yaw) & 0xFFF;
        double radians = angle * Math.Tau / 4096;
        int sine = (int)(Math.Sin(radians) * 4096);
        int cosine = (int)(Math.Cos(radians) * 4096);
        return new(unchecked((short)(position.X - (sine * distance >> 12))), BinaryPrimitives.ReadInt16LittleEndian(operands[2..]), unchecked((short)(position.Z + (cosine * distance >> 12))));
    }

    private int? TurnTowardTarget(Ff7BattleActionState action, int? actor = null)
    {
        int source = actor ?? action.Command.ActorSlot;
        int target = BitOperations.TrailingZeroCount((uint)action.Command.TargetMask);
        if (target >= Ff7NativeAtb.SlotCount || target == source)
        {
            return actor is null ? action.FacingYaw : ActorModelState(source).FacingYaw;
        }
        Vector3 start = actor is null ? action.Motion?.Position.ToVector() ?? HomePlacement(source).Position : VisualPlacement(source).Position;
        Vector3 end = HomePlacement(target).Position;
        double direction = Math.Atan2(end.X - start.X, end.Z - start.Z);
        return ((int)Math.Round(direction * 4096 / Math.Tau) + 2048) & 4095;
    }
}
