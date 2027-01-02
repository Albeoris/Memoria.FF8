using System.Buffers.Binary;
using System.Numerics;
using Memoria.Battle;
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

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte Delay { get; init; }

    internal Ff7BattleMotion CopyForSnapshot()
    {
        return VerticalSteps is null ? this : this with { VerticalSteps = (short[])VerticalSteps.Clone() };
    }

    internal bool HasValidSteps()
    {
        return Remaining is >= 0 and <= 255 && (VerticalSteps is null || VerticalSteps.Length is 5 or 8 && Remaining <= VerticalSteps.Length);
    }

    public Ff7BattleMotion Advance()
    {
        if (Delay != 0)
        {
            return this with { Delay = (byte)(Delay - 1) };
        }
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
        if (AttachedTargetWorld(slot) is { } parent)
        {
            return home with { Position = parent.Translation, Yaw = 0 };
        }
        Vector3 position = model?.Position?.ToVector() ?? home.Position;
        int yaw = model?.FacingYaw ?? home.Yaw;
        if (state.Action is { ResolvedSummonAttack: 0x3B, Summon: { } ramuh } cast && (cast.EffectHitMask & (1 << slot)) != 0)
        {
            position.X += Ff7BattlePrimaryEffects.RamuhTargetShake(ramuh.Age - 16);
        }
        if (state.Action is { ResolvedSummonAttack: 0x45 } && state.PrimaryEffects is { } primary)
        {
            foreach (var callback in primary.Slots)
            {
                if (callback is Ff7BattlePrimaryTypoonTarget target && target.Target == slot)
                {
                    position.Y = target.Height;
                    break;
                }
            }
        }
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
            int runYaw = DepartureYaw(home.Yaw);
            int direction = runYaw == 0 ? 1 : -1;
            return home with { Position = home.Position + new Vector3(0, 0, direction * 400 * state.TerminalFrames), Yaw = runYaw };
        }
        if (Outcome == Ff7BattleOutcome.Victory && CelebrateVictory && Layout is 2 or 4)
        {
            return home with { Yaw = Layout == 2 ? 2048 : 0 };
        }
        return home with { Position = position, Yaw = yaw };
    }

    public const int PlayerKnockedOutClip = 6;
    public const int PlayerVictoryClip = 2;
    public const int PlayerEscapeClip = 7;

    public static byte? TargetReactionDelay(BattleActionInstruction instruction) => instruction.Opcode is 0xF7 or 0xBE ? instruction.Operands.Span[0] : null;

    public BattleTechnique? PerformingTechnique => state.Action?.Command is { CommandId: (byte)Ff7BattleCommand.Technique } command ? Technique(command) : null;

    public bool IsPlayerVictoryPose(int slot, int clip) => slot is >= 0 and < 3 && clip == PlayerVictoryClip && Outcome == Ff7BattleOutcome.Victory && CelebrateVictory;

    public bool IsPlayerEscapePose(int slot, int clip) => slot is >= 0 and < 3 && clip == PlayerEscapeClip && (Outcome == Ff7BattleOutcome.Escaped || state.EscapePoseStarted.HasValue);

    public bool IsPlayerHitPose(int slot, int clip)
    {
        if (slot is < 0 or >= 3)
        {
            return false;
        }
        if (FindActorModelState(slot) is { } model)
        {
            // A reaction runs an action script. Its display clip is not the action selector.
            return model is { Reaction: true, LinkedAction: false, PendingSince: < 0, Action: >= 0 and <= byte.MaxValue }
                && animations?.ActorResources?.PlayerHurtActions.Contains((byte)model.Action) == true;
        }
        return state.Reaction?.Slot == slot && clip == Actor(slot).Actor.HurtAction;
    }

    public (int Clip, int Frame) VisualPose(int slot)
    {
        Ff7BattleActorState actor = Actor(slot);
        Ff7BattleActorModelState? modelState = FindActorModelState(slot);
        if (IsActorPosePaused(slot) && modelState?.Render is { } held)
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
            return (PlayerKnockedOutClip, 0);
        }
        if (slot < 3 && Outcome == Ff7BattleOutcome.Victory && CelebrateVictory)
        {
            int count = animations!.ClipFrameCount(prefix, PlayerVictoryClip);
            int elapsed = Math.Max(0, state.TerminalFrames - 1);
            int frame = actor.Identity == 1 ? elapsed % count : Math.Min(elapsed, count - 1);
            return (PlayerVictoryClip, frame);
        }
        if (slot < 3 && Outcome == Ff7BattleOutcome.Escaped)
        {
            return (PlayerEscapeClip, Math.Max(0, state.TerminalFrames - 1) % animations!.ClipFrameCount(prefix, PlayerEscapeClip));
        }
        if (slot < 3 && state.EscapePoseStarted is long start && CanAct(actor))
        {
            return (PlayerEscapeClip, (int)((PresentationTick - start) % animations!.ClipFrameCount(prefix, PlayerEscapeClip)));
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
        return state.Action is { Animation: >= 0, Command: var command } && command.ActorSlot == slot ? LimitOverlay(command) : null;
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

    private static string ActorModelPrefix(Ff7BattleActorState actor, bool frog)
    {
        if (actor.VincentForm is { PendingModel: false } form)
        {
            return form.ModelPrefix;
        }
        return frog ? "rs" : Ff7BattleAnimationResources.ModelPrefix(actor.Identity, actor.Actor.Slot >= 4);
    }

    private string ActorModel(int slot) => ActorModelPrefix(slot);

    private Vector3 BonePosition(int slot, int bone)
    {
        Ff7BattleActorModelState? model = FindActorModelState(slot);
        if (model?.Joints is { } joints)
        {
            return CachedJoint(joints, bone).ToVector();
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
        Matrix4x4 world = AttachedTargetWorld(slot) is { } parent
            ? Matrix4x4.CreateScale(transform?.Scale ?? 1) * parent
            : BattleRigidPose.WorldTransform(placement.Position, placement.Yaw * MathF.Tau / 4096, transform);
        Span<Matrix4x4> transforms = JointBuffer(joints.Length);
        animations!.WriteJointTransforms(prefix, pose.Clip, pose.Frame, ReadLiveLimit(slot), world, transforms, transform);
        for (int bone = 0; bone < joints.Length; bone++)
        {
            Vector3 point = transforms[bone].Translation;
            joints[bone] = new(point.X, point.Y, point.Z);
        }
    }

    private Matrix4x4[] jointBuffer = [];

    private Span<Matrix4x4> JointBuffer(int count)
    {
        if (jointBuffer.Length < count)
        {
            jointBuffer = new Matrix4x4[count];
        }
        return jointBuffer.AsSpan(0, count);
    }

    private Matrix4x4? AttachedTargetWorld(int slot)
    {
        if (state.Action is not { AttachedTargetBone: byte bone } action || state.ModelPrimaryTarget != slot)
        {
            return null;
        }
        int source = action.Command.ActorSlot;
        if (slot == source || ActorIndex(slot) < 0 || animations is null)
        {
            throw new InvalidDataException("A battle attachment requires two distinct physical actors.");
        }
        string prefix = ActorModel(source);
        Span<Matrix4x4> transforms = JointBuffer(animations.BoneCount(prefix));
        if (bone + 1 >= transforms.Length)
        {
            throw new InvalidDataException("The selected attachment bone is outside the battle model.");
        }
        (int clip, int frame) = VisualPose(source);
        Ff7BattlePlacement placement = PosedActorPlacement(source);
        BattleActorPoseTransform? transform = LiveActorModelOutput(source).PoseTransform;
        Matrix4x4 world = BattleRigidPose.WorldTransform(placement.Position, placement.Yaw * MathF.Tau / 4096, transform);
        animations.WriteJointTransforms(prefix, clip, frame, ReadLiveLimit(source), world, transforms, transform);
        return transforms[bone + 1];
    }

    public Matrix4x4? RenderActorAttachment(int slot)
    {
        if (AttachedTargetWorld(slot) is not { } parent)
        {
            return null;
        }
        Ff7BattlePlacement placement = RenderActorPlacement(slot);
        return Matrix4x4.CreateTranslation(-placement.Position) * parent;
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

    private Ff7BattleMotion? BeginActorApproach(Ff7BattleActionState action, BattleActionInstruction instruction, int? actor = null)
    {
        ReadOnlySpan<byte> operands = instruction.Operands.Span;
        if (instruction.Opcode == 0xD0)
        {
            short[] vertical = animations!.JumpDeltas(operands[2]);
            return BeginApproach(action, BinaryPrimitives.ReadInt16LittleEndian(operands), vertical.Length, vertical, actor)?.Advance();
        }
        byte delay = instruction.Opcode == 0x99 ? operands[0] : (byte)0;
        ReadOnlySpan<byte> approach = operands[^5..];
        return BeginApproach(action, BinaryPrimitives.ReadInt16LittleEndian(approach), approach[4], actor: actor, delay: delay)?.Advance();
    }

    private Ff7BattleMotion? BeginApproach(Ff7BattleActionState action, int standoff, int steps, short[]? verticalSteps = null, int? actor = null, byte delay = 0, bool doubleCenter = false)
    {
        Ff7BattleQueuedCommand command = action.Command;
        Span<int> targets = stackalloc int[Ff7NativeAtb.SlotCount];
        int targetCount = 0;
        foreach (Ff7BattleActorState recipient in state.Actors)
        {
            if ((command.TargetMask & 1 << recipient.Actor.Slot) != 0)
            {
                targets[targetCount++] = recipient.Actor.Slot;
            }
        }
        if (targetCount == 0 || steps == 0)
        {
            return actor is null ? action.Motion : ActorModelState(actor.Value).Motion;
        }
        int source = actor ?? command.ActorSlot;
        Ff7BattlePosition origin = Ff7BattlePosition.FromVector(VisualPlacement(source).Position);
        if (actor is null && action.Motion is { } motion)
        {
            origin = motion.Position;
        }
        bool multiple = targetCount > 1 || state.ModelPrimaryTarget == 15;
        int target = targets[0];
        Ff7BattleCameraPoint center = TargetRootCenter(command.TargetMask);
        if (doubleCenter)
        {
            center = center with { X = unchecked((short)(center.X * 2)), Z = unchecked((short)(center.Z * 2)) };
        }
        Ff7BattleCameraMath angles = animations!.Placement.Angles;
        int sourceScale = GetActorScale(source);
        int distance = standoff * sourceScale >> 12;
        int angle;
        int height = 0;
        if (multiple)
        {
            short radii = 0;
            short scales = 0;
            int yawSum = 0;
            foreach (int slot in targets[..targetCount])
            {
                yawSum += HomePlacement(slot).Yaw;
                radii = unchecked((short)(radii + animations.CollisionRadius(ActorModel(slot))));
                scales = unchecked((short)(scales + GetActorScale(slot)));
            }
            angle = yawSum / targetCount;
            distance += radii / targetCount * (scales / targetCount) >> 12;
        }
        else
        {
            Ff7BattlePosition point = Ff7BattlePosition.FromVector(VisualPlacement(target).Position);
            int? facing = actor is null ? action.FacingYaw : ActorModelState(source).FacingYaw;
            angle = facing is int saved ? saved - 0x800 : angles.Angle(point.X - origin.X, point.Z - origin.Z);
            distance += CollisionRadius(target);
            if (source >= 4)
            {
                height = (point.Y * GetActorScale(target) >> 12) - (origin.Y * sourceScale >> 12);
            }
        }
        int yaw = unchecked((short)(0x800 - angle));
        distance = unchecked((short)distance);
        int x = unchecked((short)(center.X - (angles.Sine(yaw) * distance >> 12)));
        int z = unchecked((short)(center.Z + (angles.Cosine(yaw) * distance >> 12)));
        Ff7BattlePosition step = !multiple && source == target ? default : new(unchecked((short)((x - origin.X) / steps)), unchecked((short)(height / steps)), unchecked((short)((z - origin.Z) / steps)));
        return new(origin, step, steps, verticalSteps) { Delay = delay, WrapHorizontalPosition = true };
    }

    private Ff7BattleMotion BeginReturnMotion(Ff7BattleActionState action, byte delay, byte steps)
    {
        if (steps == 0)
        {
            throw new InvalidDataException("A native FFVII return motion requires a nonzero duration.");
        }
        int source = action.Command.ActorSlot;
        Ff7BattlePosition origin = action.Motion?.Position ?? Ff7BattlePosition.FromVector(VisualPlacement(source).Position);
        Ff7BattlePosition destination = Ff7BattlePosition.FromVector(HomePlacement(source).Position);
        Ff7BattlePosition step = source == state.ModelPrimaryTarget ? default : (destination - origin) / steps;
        return new(origin, step, steps) { Delay = delay };
    }

    private void BeginDepartureMotion(int slot, ReadOnlySpan<byte> operands)
    {
        Ff7BattleActorModelState model = ActorModelState(slot);
        Ff7BattlePlacement placement = VisualPlacement(slot);
        int yaw = DepartureYaw(placement.Yaw);
        int distance = BinaryPrimitives.ReadInt16LittleEndian(operands);
        Ff7BattlePosition step = new(0, 0, yaw == 0 ? distance : -distance);
        Ff7BattleMotion motion = new Ff7BattleMotion(Ff7BattlePosition.FromVector(placement.Position), step, operands[2]) { WrapHorizontalPosition = true }.Advance();
        fixedActorMotionAdvanced.Add(slot);
        ReplaceActorModel(model with { Position = motion.Position, FacingYaw = Layout == 4 ? yaw : model.FacingYaw, Motion = motion.Remaining == 0 ? null : motion });
        AppendSounds(Ff7NativeBattleSound.Escape(state.Sounds ?? Ff7BattleSoundState.Empty));
    }

    private int DepartureYaw(int currentYaw)
    {
        return Layout switch
        {
            0 or 1 or 8 => 0,
            2 => 2048,
            4 => state.Actors.Any(actor => actor.Actor.Slot >= 4 && IsAlive(actor) && FacingGroup(actor.Actor) == 0) ? 0 : 2048,
            _ => currentYaw
        };
    }

    private Ff7BattleMotion BeginFixedActorMotion(int slot, Ff7BattleMotion? previous, ReadOnlySpan<byte> operands)
    {
        fixedActorMotionAdvanced.Add(slot);
        Ff7BattlePosition position = previous?.Position ?? Ff7BattlePosition.FromVector(VisualPlacement(slot).Position);
        Ff7BattlePosition step = new(BinaryPrimitives.ReadInt16LittleEndian(operands), 0, BinaryPrimitives.ReadInt16LittleEndian(operands[2..]));
        return new Ff7BattleMotion(position, step, operands[4]) { WrapHorizontalPosition = true }.Advance();
    }

    private Ff7BattleActionState PositionForStrike(Ff7BattleActionState action, ReadOnlySpan<byte> operands)
    {
        int target = state.ModelPrimaryTarget;
        if (target >= Ff7NativeAtb.SlotCount)
        {
            throw new InvalidDataException("A direct battle strike requires a physical target.");
        }
        Ff7BattlePosition center = Ff7BattlePosition.FromVector(VisualPlacement(target).Position);
        int yaw = 0x800 - HomePlacement(target).Yaw;
        int offset = BinaryPrimitives.ReadInt16LittleEndian(operands);
        int distance = (offset * GetActorScale(action.Command.ActorSlot) >> 12) + CollisionRadius(target);
        Ff7BattleCameraMath angles = animations!.Placement.Angles;
        int x = unchecked((short)(center.X - (angles.Sine(yaw) * distance >> 12)));
        int z = unchecked((short)(center.Z + (angles.Cosine(yaw) * distance >> 12)));
        Ff7BattlePosition position = new(x, BinaryPrimitives.ReadInt16LittleEndian(operands[2..]), z);
        return action with { Motion = new(position, default, 0), FacingYaw = yaw };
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

    private int? TurnTowardTarget(Ff7BattleActionState action, int? actor = null, bool groupCenter = false)
    {
        int source = actor ?? action.Command.ActorSlot;
        int target = BitOperations.TrailingZeroCount((uint)action.Command.TargetMask);
        if (target >= Ff7NativeAtb.SlotCount || !groupCenter && target == source)
        {
            return actor is null ? action.FacingYaw : ActorModelState(source).FacingYaw;
        }
        if (!groupCenter && state.ModelPrimaryTarget == 15)
        {
            if (Layout == 4)
            {
                if (state.Actors.Any(candidate => (action.Command.TargetMask & 1 << candidate.Actor.Slot) != 0 && FacingGroup(candidate.Actor) == 2))
                {
                    return 0x800;
                }
                if (state.Actors.Any(candidate => (action.Command.TargetMask & 1 << candidate.Actor.Slot) != 0 && FacingGroup(candidate.Actor) == 0))
                {
                    return 0;
                }
            }
            return actor is null ? action.FacingYaw : ActorModelState(source).FacingYaw;
        }
        Vector3 start = actor is null && action.Motion is { } motion ? motion.Position.ToVector() : VisualPlacement(source).Position;
        Vector3 end = groupCenter ? TargetRootCenter(action.Command.TargetMask).ToVector() : VisualPlacement(target).Position;
        return animations!.Placement.Facing(start, end);
    }
}
