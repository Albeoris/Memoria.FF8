using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7BattleWorldJoint(float X, float Y, float Z)
{
    public Vector3 ToVector() => new(X, Y, Z);
    public Ff7BattleCameraPoint ToCameraPoint() => new(unchecked((short)(int)X), unchecked((short)(int)Y), unchecked((short)(int)Z));
}

public sealed record Ff7BattleActorRenderState(int Clip, int Frame, Ff7BattlePosition Position, int Yaw, Ff7BattleActorModelModifiers Modifiers, ushort? Limit = null, short ProjectedScreenX = -1)
{
    public int FloatOffset { get; init; }
}
public sealed record Ff7BattleActorFade(byte Remaining, ushort Step, bool Appearing, byte RedStep, byte GreenStep, byte BlueStep);

public sealed record Ff7BattleActorModelState(int Slot, short Action = 0, BattleActionPoseState? Pose = null, bool Ready = true, ushort? Limit = null, long? IdleStarted = null, bool Reaction = false, long PendingSince = -1, Ff7BattleActorModelModifiers? Modifiers = null, Ff7BattlePosition? Position = null, int? FacingYaw = null, Ff7BattleWorldJoint[]? Joints = null, Ff7BattleActorRenderState? Render = null, bool ReactionKnockedOut = false, bool? PresentedKnockedOut = null)
{
    public byte UvAnimationGeneration { get; init; }
    public ushort? NativeUvOffset { get; init; }
    public bool? PresentedFrog { get; init; }
    public bool LinkedAction { get; init; }
    public Ff7BattleMotion? Motion { get; init; }
    public Ff7BattleActorFade? Fade { get; init; }
    public Ff7BattleFloatPresentation? Float { get; init; }
}

public sealed partial class Ff7BattleSession
{
    private bool IsActorPosePaused(int slot)
    {
        return IsGuestActorPosePaused(slot) || IsFinalHeavenPosePaused() ||
            state.Action?.ResolvedSummonAttack == 0x3D && OdinController() is { } odin && (odin.PausedMask & (1 << slot)) != 0;
    }

    private int actorModelCursor;
    private readonly HashSet<int> deferredActorSubmissions = [];
    private readonly HashSet<int> actorDeferAfterSubmission = [];
    private readonly HashSet<int> fixedActorMotionAdvanced = [];

    public short ActorProjectedScreenX(int slot) => ActorModelState(slot).Render?.ProjectedScreenX ?? -1;

    public bool NativeActorModelsReady => state.ActorModels.All(model => model.Ready && model.Fade is null) && (state.ActorSizePresentation is null or { ActiveSlot: null, SmallScales.IsEmpty: true });
    public Ff7BattleActorModelModifiers ActorModelOutput(int slot)
    {
        Ff7BattleActorModelState model = ActorModelState(slot);
        Ff7BattleActorModelModifiers modifiers = model.Render?.Modifiers ?? LiveActorModelOutput(model);
        Ff7BattleActorState actor = Actor(slot);
        return modifiers.Visible && (actor.VisitorJump != null || actor.RemovedFromParty && !HasRemovalPresentation(slot)) ? modifiers with { Visible = false } : modifiers;
    }
    public (int Clip, int Frame) RenderActorPose(int slot) => ActorModelState(slot).Render is { } render ? (render.Clip, render.Frame) : VisualPose(slot);
    public Ff7BattlePlacement RenderActorPlacement(int slot) => ActorModelState(slot).Render is { } render ? new(render.Position.ToVector(), render.Yaw) : PosedActorPlacement(slot);
    public BattleLimitAnimation? RenderActorLimit(int slot) => ActorModelState(slot).Render is { } render ? render.Limit is ushort limit ? animations!.GetLimit(limit) : null : VisualLimit(slot);

    public bool HasActorDeathPresentation(int slot)
    {
        return state.ActorModels.Any(model => model.Slot == slot && model.ReactionKnockedOut)
            || state.ActorMotion?.Slots.Any(death => death?.Target == slot) == true
            || state.PrimaryEffects?.Slots.Any(callback => callback is Ff7BattlePrimaryDeathController death && death.State.Target == slot) == true;
    }

    private Ff7BattleActorModelModifiers LiveActorModelOutput(int slot) => LiveActorModelOutput(ActorModelState(slot));

    private Ff7BattleActorModelModifiers LiveActorModelOutput(Ff7BattleActorModelState model)
    {
        Ff7BattleActorModelModifiers modifiers = model.Modifiers!;
        short scale = GetActorScale(model.Slot);
        return modifiers.NativeScale == scale && modifiers.NativeUvOffset == model.NativeUvOffset
            ? modifiers
            : modifiers with { NativeScale = scale, NativeUvOffset = model.NativeUvOffset };
    }

    private void InitializeActorModels(bool fresh = false)
    {
        ushort recoveredSmall = InitializeSmallActorSizes();
        if (animations is null)
        {
            return;
        }
        bool absent = state.ActorModels.Length == 0;
        if (absent)
        {
            state = state with { ActorModels = state.Actors.Select(actor => new Ff7BattleActorModelState(actor.Actor.Slot)).ToArray() };
        }
        state = state with { ActorModels = state.ActorModels.Select(model => model with { Modifiers = model.Modifiers ?? new(Visible: model.Slot < 3 || IsAlive(Actor(model.Slot)) && (Enemy(model.Slot).InitialConditionFlags & 1) != 0 || state.Action is { } action && (action.Command.TargetMask & (1 << model.Slot)) != 0) }).ToArray() };
        foreach (Ff7BattleActorModelState model in state.ActorModels.Where(model => model.PresentedFrog is null).ToArray())
        {
            bool frog = (Actor(model.Slot).Actor.Statuses & 0x800) != 0 && !IsGuestVitalsSlot(model.Slot);
            ReplaceActorModel(frog ? model with { PresentedFrog = true, Pose = null, Render = null, Joints = null, Limit = null } : model with { PresentedFrog = false });
        }
        foreach (Ff7BattleActorModelState model in state.ActorModels.Where(model => (recoveredSmall & (1 << model.Slot)) != 0).ToArray())
        {
            ReplaceActorModel(model with { Render = null, Joints = null });
        }
        if (absent && state.Action is { Applied: true } source)
        {
            PublishSourceModel(source, source.Pose);
        }
        foreach (Ff7BattleActorModelState model in state.ActorModels.Where(model => model.Joints is null).ToArray())
        {
            string prefix = ActorModel(model.Slot);
            Ff7BattleWorldJoint[] joints = new Ff7BattleWorldJoint[animations.BoneCount(prefix)];
            if ((!fresh || cameraScripts is null) && joints.Length != 0)
            {
                ReadLiveJoints(joints, prefix, VisualPose(model.Slot), model.Slot, PosedActorPlacement(model.Slot), LiveActorModelOutput(model).PoseTransform);
            }
            ReplaceActorModel(model with { Joints = joints });
        }
    }

    private Ff7BattleActorModelState? FindActorModelState(int slot)
    {
        int index = ActorIndex(slot);
        return (uint)index < state.ActorModels.Length ? state.ActorModels[index] : null;
    }

    private Ff7BattleActorModelState ActorModelState(int slot) => FindActorModelState(slot) ?? throw new InvalidOperationException("The FFVII actor slot has no model state.");

    private void ReplaceActorModel(Ff7BattleActorModelState model)
    {
        int index = ActorIndex(model.Slot);
        if ((uint)index < state.ActorModels.Length)
        {
            // Capture and restore copy both the model array and the joint buffers.
            state.ActorModels[index] = model;
        }
    }

    private void BeginSourceModel(Ff7BattleActionState action)
    {
        if (state.ActorModels.Length == 0 || action.Animation < 0)
        {
            return;
        }
        Ff7BattleActorModelState model = ActorModelState(action.Command.ActorSlot);
        ReplaceActorModel(model with { Action = checked((short)action.Animation), Pose = null, Ready = false, Limit = LimitOverlay(action.Command), IdleStarted = null, Reaction = false, PendingSince = -1, LinkedAction = false, Motion = null });
    }

    private void PublishSourceModel(Ff7BattleActionState action, BattleActionPoseState? pose)
    {
        if (state.ActorModels.Length == 0 || action.Animation < 0)
        {
            return;
        }
        Ff7BattleActorModelState model = ActorModelState(action.Command.ActorSlot);
        ObserveModelClip(model, pose);
        model = ActorModelState(model.Slot);
        if (pose is { Completed: true, TerminalOpcode: 0xEE or 0xFE or 0xFF })
        {
            ReplaceActorModel(model with { Action = Actor(model.Slot).Actor.IdleAction, Pose = null, Ready = true, Limit = null, IdleStarted = model.IdleStarted ?? PresentationTick, Reaction = false });
        }
        else
        {
            ReplaceActorModel(model with { Action = checked((short)action.Animation), Pose = pose, Ready = pose is { Completed: true }, Limit = LimitOverlay(action.Command) });
        }
    }

    private void PublishSourceMotion(Ff7BattleActionState action)
    {
        if (state.ActorModels.Length != 0 && action.Animation >= 0)
        {
            Ff7BattleActorModelState model = ActorModelState(action.Command.ActorSlot);
            ReplaceActorModel(model with { Position = action.Motion?.Position ?? model.Position, FacingYaw = action.FacingYaw ?? model.FacingYaw });
        }
    }

    private void ResetActorPosition(int slot)
    {
        if (state.ActorModels.Length != 0)
        {
            ReplaceActorModel(ActorModelState(slot) with { Position = Ff7BattlePosition.FromVector(HomePlacement(slot).Position) });
        }
    }

    private void ResetActorFacing(int slot)
    {
        if (state.ActorModels.Length != 0)
        {
            ReplaceActorModel(ActorModelState(slot) with { FacingYaw = null });
        }
    }

    private void ObserveModelClip(Ff7BattleActorModelState model, BattleActionPoseState? pose)
    {
        if (pose is { ClipIndex: >= 0, ClipFrame: 0, TerminalOpcode: null } && (model.Pose is null || model.Pose.ClipIndex != pose.ClipIndex || model.Pose.ClipFrame != 0 || model.Pose.NextInstruction != pose.NextInstruction))
        {
            SetActorModelDeferral(model.Slot, false);
        }
        if (pose?.TerminalOpcode == 0x9E)
        {
            actorDeferAfterSubmission.Add(model.Slot);
        }
    }

    private bool LinkedModelReady(int actor)
    {
        return actor == state.ModelPrimaryTarget || state.ActorModels.Length == 0 || state.ModelPrimaryTarget < 10 && (state.ActorModels.SingleOrDefault(model => model.Slot == state.ModelPrimaryTarget)?.Ready ?? true);
    }

    private void ApplyActorPaletteColor(int actor, ReadOnlySpan<byte> operands)
    {
        if (actor is < 6 or >= 10 || operands[0] is < 1 or > 7 || FindActorModelState(4) is not { } model)
        {
            throw new NotSupportedException("FFVII battle palette opcode requires the original paired enemy texture layout.");
        }

        int paletteIndex = (actor - 6) * 8 + operands[0];
        uint color = BinaryPrimitives.ReadUInt16LittleEndian(operands[1..]);
        uint argb = 0xFF000000 | (color & 0x7C00) << 9 | (color & 0x03E0) << 6 | (color & 0x001F) << 3;
        Ff7BattleActorModelModifiers modifiers = model.Modifiers!;
        ImmutableDictionary<int, uint> palette = modifiers.TexturePalette ?? ImmutableDictionary<int, uint>.Empty;
        ReplaceActorModel(model with { Modifiers = modifiers with { TexturePalette = palette.SetItem(paletteIndex, argb) } });
    }

    private void DispatchLinkedActorAction(int source, BattleActionInstruction instruction, bool copyFacing)
    {
        ReadOnlySpan<byte> operands = instruction.Operands.Span;
        int target = source + BinaryPrimitives.ReadInt16LittleEndian(operands);
        if (target is < 4 or >= 10 || FindActorModelState(target) is not { } model)
        {
            return;
        }

        int currentFrame = VisualPose(target).Frame;
        ReplaceActorModel(model with
        {
            Action = operands[2],
            Pose = new() { ContinuedClipFrame = currentFrame },
            Ready = false,
            Limit = null,
            IdleStarted = null,
            Reaction = true,
            PendingSince = -1,
            FacingYaw = copyFacing ? VisualPlacement(source).Yaw : model.FacingYaw,
            ReactionKnockedOut = false,
            LinkedAction = true
        });
    }

    private void AdvanceDetachedActorMotion()
    {
        foreach (Ff7BattleActorModelState model in state.ActorModels)
        {
            if (IsActorPosePaused(model.Slot))
            {
                if (model.Pose is null && !model.Reaction)
                {
                    long started = model.IdleStarted ?? PresentationTick - IdlePresentationFrame(model.Slot);
                    ReplaceActorModel(model with { IdleStarted = Math.Min(PresentationTick, checked(started + 1)) });
                }
                continue;
            }
            if (model.Motion is { WrapHorizontalPosition: true } motion && fixedActorMotionAdvanced.Add(model.Slot))
            {
                Ff7BattleMotion advanced = motion.Advance();
                ReplaceActorModel(model with { Position = advanced.Position, Motion = advanced.Remaining == 0 ? null : advanced });
            }
        }
    }

    private void AdvanceActorReactionModels(int minimum, int maximum)
    {
        if (animations is null)
        {
            return;
        }
        for (int slot = minimum; slot < maximum && slot < Ff7NativeAtb.SlotCount; slot++)
        {
            if (FindActorModelState(slot) is not { Reaction: true } previous || previous.PendingSince >= PresentationTick || IsActorPosePaused(slot))
            {
                continue;
            }
            if (previous.Motion is { WrapHorizontalPosition: false } motion)
            {
                motion = motion.Advance();
                previous = previous with { Motion = motion.Remaining == 0 ? null : motion, Position = motion.Position };
                ReplaceActorModel(previous);
            }
            BattleActionSequence sequence = animations.Get(ActorModel(previous.Slot), previous.Action);
            BattleActionPoseUpdate update = sequence.Advance(previous.PendingSince >= 0 ? new() : previous.Pose ?? new(), effectReady: true, primaryCallbacksReady: !HasPrimaryPresentationCallbacks, linkedActorReady: LinkedModelReady(previous.Slot), enemy: previous.Slot >= 4);
            ObserveModelClip(previous, update.State);
            Ff7BattleActorModelState model = ActorModelState(previous.Slot);
            ReplaceActorModel(model with { Pose = update.State, Ready = update.State.Completed, Limit = null, PendingSince = -1 });
            foreach (BattleActionInstruction instruction in update.Events)
            {
                switch (instruction.Opcode)
                {
                    case 0x9C:
                        AppendSounds(Ff7NativeBattleSound.SetChannelGain(state.Sounds ?? Ff7BattleSoundState.Empty, 1, 127));
                        break;
                    case 0xA3:
                        AppendSounds(Ff7NativeBattleSound.SetChannelGain(state.Sounds ?? Ff7BattleSoundState.Empty, 1, 0, instruction.Operands.Span[0]));
                        break;
                    case 0xAD:
                        ScheduleActorGun(previous.Slot, instruction.Operands.Span);
                        break;
                    case 0xB5:
                        ScheduleActorDust(previous.Slot, instruction.Operands.Span);
                        break;
                    case 0x91:
                        ScheduleActionScreenPulse(instruction.Operands.Span[0]);
                        break;
                    case 0x93:
                        ScheduleActionScreenFade();
                        break;
                    case 0x94:
                        ScheduleActorYawMotion(previous.Slot, instruction.Operands.Span);
                        break;
                    case 0x90:
                        ApplyActorPaletteColor(previous.Slot, instruction.Operands.Span);
                        break;
                    case 0xD4:
                        ScheduleActorVerticalMotion(previous.Slot, instruction.Operands.Span);
                        break;
                    case 0xD8:
                        ScheduleActorAnimationSound(instruction.Operands.Span);
                        break;
                    case 0xD7:
                        ScheduleActorHitmark(previous.Slot, instruction.Operands.Span);
                        break;
                    case 0xC0:
                        break;
                    case 0x98:
                        Ff7BattleQueuedCommand titleCommand = state.Action?.Command ?? throw new NotSupportedException("FFVII delayed action title requires its retained active attacker command.");
                        ScheduleActorActionTitle(titleCommand, instruction.Operands.Span[0]);
                        break;
                    case 0x97:
                        StartExplicitActorDeath(previous.Slot, instruction.Operands.Span);
                        break;
                    case 0xC3:
                        StartScriptedActorFade(previous.Slot);
                        break;
                    case 0xB8:
                        SetActorModelVisibility(previous.Slot, false);
                        break;
                    case 0xBF:
                        SetActionClockFlag(instruction.Operands.Span);
                        break;
                    case 0x8E:
                    case 0x8F:
                        UpdateActionCursor(instruction.Opcode);
                        break;
                    case 0xC7:
                        if (!previous.LinkedAction)
                        {
                            DispatchLinkedActorAction(previous.Slot, instruction, copyFacing: false);
                        }
                        break;
                    case 0xC4:
                        BeginDepartureMotion(previous.Slot, instruction.Operands.Span);
                        break;
                    case 0xC8:
                        model = ActorModelState(previous.Slot);
                        Ff7BattleMotion fixedMotion = BeginFixedActorMotion(previous.Slot, model.Motion, instruction.Operands.Span);
                        ReplaceActorModel(model with { Position = fixedMotion.Position, Motion = fixedMotion.Remaining == 0 ? null : fixedMotion });
                        break;
                    case 0xFB:
                        model = ActorModelState(previous.Slot);
                        ReplaceActorModel(model with { Position = PositionBesidePrimaryTarget(instruction.Operands.Span), Motion = null });
                        break;
                    case 0xFA when previous.LinkedAction:
                        ResetActorPosition(previous.Slot);
                        ReplaceActorModel(ActorModelState(previous.Slot) with { Motion = null });
                        break;
                    case 0xFC when previous.LinkedAction:
                        if (state.Action is { } source)
                        {
                            model = ActorModelState(previous.Slot);
                            ReplaceActorModel(model with { FacingYaw = TurnTowardTarget(source, previous.Slot) });
                        }
                        break;
                    case 0xD0 when previous.LinkedAction:
                    case 0xD1 when previous.LinkedAction:
                        if (state.Action is { } parent)
                        {
                            Ff7BattleMotion? approach = BeginActorApproach(parent, instruction, previous.Slot);
                            fixedActorMotionAdvanced.Add(previous.Slot);
                            model = ActorModelState(previous.Slot);
                            ReplaceActorModel(model with { Position = approach?.Position ?? model.Position, Motion = approach });
                        }
                        break;
                    case 0xC9 when previous.LinkedAction:
                    case 0xCA when previous.LinkedAction:
                    case 0xAA when previous.LinkedAction:
                    case 0xB6 when previous.LinkedAction:
                    case 0xF2:
                    case 0x9E:
                        break;
                    case 0xE1:
                    case 0xE2:
                        BeginActorFade(previous.Slot, instruction.Opcode == 0xE1);
                        break;
                    case 0xE7:
                        SetActorModelVisibility(previous.Slot, instruction.Operands.Span[0] != 0);
                        break;
                    case 0xF8:
                        ScheduleActorUvAnimation(previous.Slot, instruction.Operands.Span[0]);
                        break;
                    case 0xF7:
                        if (state.Action?.Command.TargetMask is ushort targets && targets != 0)
                        {
                            state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleTargetReactions(EnsurePrimaryEffects(), targets, instruction.Operands.Span[0]) };
                        }
                        break;
                    case 0xF6:
                        if (previous.ReactionKnockedOut)
                        {
                            ScheduleActorDeath(previous.Slot);
                        }
                        break;
                    case 0xE5:
                        ResetActorFacing(previous.Slot);
                        break;
                    case 0xF1:
                        model = ActorModelState(previous.Slot);
                        ReplaceActorModel(model with { Reaction = false, ReactionKnockedOut = false, LinkedAction = false });
                        break;
                    case 0xEE:
                    case 0xFE:
                    case 0xFF:
                        model = ActorModelState(previous.Slot);
                        ReplaceActorModel(model with { Action = Actor(model.Slot).Actor.IdleAction, Pose = null, Ready = true, IdleStarted = PresentationTick, Reaction = false, ReactionKnockedOut = false, LinkedAction = false, Motion = model.Motion is { WrapHorizontalPosition: true, Remaining: > 0 } ? model.Motion : null });
                        break;
                    default:
                        throw new NotSupportedException($"FFVII actor reaction opcode {instruction.Opcode:X2} requires its native model-event owner.");
                }
            }
        }
    }

    private void AdmitImpactModel(Ff7BattleImpactPresentation impact)
    {
        if (state.ActorModels.Length == 0 || impact.ModelAction is not short selector)
        {
            return;
        }
        int slot = impact.Target;
        if (impact.PostActionSmall is bool small)
        {
            PresentActorSmallSize(slot, small);
        }
        Ff7BattleActorModelState model = ActorModelState(slot);
        bool frog = impact.PostActionFrog ?? (Actor(slot).Actor.Statuses & 0x800) != 0;
        if (model.PresentedFrog != frog && !IsGuestVitalsSlot(slot))
        {
            model = model with { PresentedFrog = frog, Pose = null, Render = null, Joints = null, Limit = null, Action = frog ? (short)5 : Actor(slot).Actor.IdleAction, IdleStarted = PresentationTick, Reaction = false, Ready = true, PendingSince = -1, LinkedAction = false };
            ReplaceActorModel(model);
            if (frog)
            {
                selector = 5;
            }
        }
        (int clip, int frame) = VisualPose(slot);
        model = model with { PresentedKnockedOut = impact.PostActionKnockedOut };
        ReplaceActorModel(model);
        if (impact.Source == slot)
        {
            return;
        }
        if (selector == 0x33)
        {
            if (slot < 3)
            {
                ReplaceActorModel(model with { Ready = true });
            }
            else if (impact.PostActionKnockedOut)
            {
                ScheduleActorDeath(slot);
            }
            return;
        }
        ReplaceActorModel(model with { Action = selector, Pose = new(ClipIndex: clip, ClipFrame: frame), Ready = false, IdleStarted = null, Reaction = true, PendingSince = PresentationTick, ReactionKnockedOut = impact.PostActionKnockedOut, LinkedAction = false, Motion = null });
    }

    private void BeginActorFade(int slot, bool appearing, byte? requestedDuration = null)
    {
        byte duration = requestedDuration ?? state.ActorFadeDuration ?? 14;
        if (duration is 0 or > 127)
        {
            throw new InvalidDataException("FFVII actor fade duration is outside its native signed byte range.");
        }
        Ff7BattleActorModelState model = ActorModelState(slot);
        Ff7BattleActorModelModifiers modifiers = model.Modifiers!;
        Ff7BattleActorFade fade = new(duration, (ushort)(4096 / duration), appearing, (byte)(modifiers.Red / duration), (byte)(modifiers.Green / duration), (byte)(modifiers.Blue / duration));
        ReplaceActorModel(model with { Fade = fade, Modifiers = modifiers with { Visible = appearing || modifiers.Visible, Transparency = appearing ? (ushort)4096 : (ushort)0 } });
    }

    private void AdvanceActorFades()
    {
        foreach (Ff7BattleActorModelState model in state.ActorModels)
        {
            if (model.Fade is not { } fade)
            {
                continue;
            }
            Ff7BattleActorModelModifiers modifiers = model.Modifiers!;
            if (fade.Remaining == 0)
            {
                ReplaceActorModel(model with { Fade = null, Modifiers = modifiers with { Visible = fade.Appearing, Transparency = 0 } });
                continue;
            }

            int direction = fade.Appearing ? 1 : -1;
            ReplaceActorModel(model with
            {
                Fade = fade with { Remaining = (byte)(fade.Remaining - 1) },
                Modifiers = modifiers with
                {
                    Transparency = (ushort)(modifiers.Transparency - direction * fade.Step),
                    Red = unchecked((byte)(modifiers.Red + direction * fade.RedStep)),
                    Green = unchecked((byte)(modifiers.Green + direction * fade.GreenStep)),
                    Blue = unchecked((byte)(modifiers.Blue + direction * fade.BlueStep))
                }
            });
        }
    }

    private void SetActorModelVisibility(int slot, bool visible)
    {
        Ff7BattleActorModelState model = ActorModelState(slot);
        ReplaceActorModel(model with { Modifiers = model.Modifiers! with { Visible = visible && !Actor(slot).RemovedFromParty } });
    }

    private void SetActorModelDeferral(int slot, bool deferred)
    {
        Ff7BattleActorModelState model = ActorModelState(slot);
        ReplaceActorModel(model with { Modifiers = model.Modifiers! with { Deferred = deferred } });
    }

    private static Ff7BattleWorldJoint CachedJoint(Ff7BattleWorldJoint[] joints, int bone)
    {
        if ((uint)bone < joints.Length)
        {
            return joints[bone];
        }
        // The native actor has 50 zero-initialized points. A small auxiliary model
        // can share selectors with its parent without writing all those points.
        if ((uint)bone < 50)
        {
            return default;
        }
        throw new NotSupportedException($"FFVII joint {bone} is outside the actor's point cache.");
    }

    private void PublishActorFrames(bool deferred)
    {
        if (animations is null)
        {
            return;
        }
        foreach (Ff7BattleActorModelState current in state.ActorModels)
        {
            Ff7BattleActorModelState model = current;
            Ff7BattleActorModelModifiers modifiers = LiveActorModelOutput(model);
            if (deferred && !deferredActorSubmissions.Contains(model.Slot))
            {
                continue;
            }
            if (!modifiers.Visible)
            {
                if (model.Render is { } previous)
                {
                    ReplaceActorModel(model with { Render = previous with { Modifiers = modifiers } });
                }
                continue;
            }
            if (state.Intro is { FormationSuccessor: false } intro && intro.Callbacks + 1 < (model.Slot >= 4 ? 6 : PartyModelFirstCallback))
            {
                continue;
            }
            if (!deferred)
            {
                if (modifiers.Deferred)
                {
                    deferredActorSubmissions.Add(model.Slot);
                    continue;
                }
            }
            else if (!deferredActorSubmissions.Contains(model.Slot))
            {
                continue;
            }
            (int clip, int frame) = VisualPose(model.Slot);
            model = AdvanceOriginFloatPresentation(model);
            if (!ReferenceEquals(model, current))
            {
                ReplaceActorModel(model);
            }
            Ff7BattlePlacement placement = PosedActorPlacement(model.Slot);
            string prefix = ActorModel(model.Slot);
            int count = animations.BoneCount(prefix);
            Ff7BattleWorldJoint[] joints = model.Joints is { } buffer && buffer.Length == count ? buffer : new Ff7BattleWorldJoint[count];
            if (joints.Length != 0)
            {
                ReadLiveJoints(joints, prefix, (clip, frame), model.Slot, placement, modifiers.PoseTransform);
            }
            int selector = animations.JointSelector(prefix, 0);
            Vector3 projected = BattleCameraBasis.Create(RenderCameraOutput).Transform(CachedJoint(joints, selector).ToVector());
            short screenX = projected.Z <= 0 ? (short)-1 : unchecked((short)(int)(160 + projected.X * 512 / projected.Z));
            ReplaceActorModel(model with { Joints = joints, Render = new(clip, frame, Ff7BattlePosition.FromVector(placement.Position), placement.Yaw, modifiers, VisualLimitId(model.Slot), screenX) { FloatOffset = model.Float?.Offset ?? 0 } });
        }
        if (!deferred)
        {
            foreach (int slot in actorDeferAfterSubmission)
            {
                SetActorModelDeferral(slot, true);
            }
        }
    }

    private void ApplyActorModelWrite(Ff7BattleActorModelWrite write)
    {
        Ff7BattleActorModelState model = ActorModelState(write.Target);
        Ff7BattlePosition position = model.Position ?? Ff7BattlePosition.FromVector(VisualPlacement(write.Target).Position);
        if (write.ActorScale is short scale && GetActorScale(write.Target) != scale)
        {
            Ff7BattleSizePresentation size = state.ActorSizePresentation ?? Ff7NativeBattleActorSize.Create();
            state = state with { ActorSizePresentation = size with { Scales = size.Scales.SetItem(write.Target, scale) } };
        }
        if (write.WorldX is short x)
        {
            position = position with { X = x };
        }
        if (write.WorldY is short y)
        {
            position = position with { Y = y };
        }
        if (write.WorldZ is short z)
        {
            position = position with { Z = z };
        }
        if (write.RestoreHome)
        {
            position = Ff7BattlePosition.FromVector(HomePlacement(write.Target).Position);
        }
        int? facing = write.WorldYaw ?? model.FacingYaw;
        if (write.YawDelta != 0)
        {
            facing = ((facing ?? HomePlacement(write.Target).Yaw) + write.YawDelta) & 4095;
        }
        ReplaceActorModel(model with { Modifiers = write.Modifiers ?? model.Modifiers, Position = position, FacingYaw = facing, Ready = write.Ready || model.Ready, NativeUvOffset = write.NativeUvOffset ?? model.NativeUvOffset });
    }

    private void ValidateActorModels(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.ActorModels is null || snapshot.ModelPrimaryTarget is < 0 or > 15 || snapshot.ActorModels.Any(model => model is null) || snapshot.ActorModels.Length != 0 && !snapshot.ActorModels.Select(model => model.Slot).SequenceEqual(snapshot.Actors.Select(actor => actor.Actor.Slot)))
        {
            throw new InvalidDataException("FFVII saved actor model ownership is invalid.");
        }
        long presentation = (snapshot.Tick + LogicUpdatesPerPresentation - 1) / LogicUpdatesPerPresentation;
        foreach (Ff7BattleActorModelState model in snapshot.ActorModels)
        {
            if (model.Action < 0 || model.PendingSince < -1 || model.PendingSince > presentation || model.PendingSince >= 0 && !model.Reaction || (model.ReactionKnockedOut || model.LinkedAction) && !model.Reaction || model.IdleStarted < 0 || model.IdleStarted > presentation || model.Pose is { TerminalOpcode: not (null or 0x9E or 0xEE or 0xF1 or 0xFF) })
            {
                throw new InvalidDataException("FFVII saved actor model readiness or pose cursor is invalid.");
            }
            if (model.Fade is { } fade && (fade.Remaining > 127 || fade.Step is 0 or > 4096 || fade.Remaining * fade.Step > 4096))
            {
                throw new InvalidDataException("FFVII saved actor fade is invalid.");
            }
            if (model.Motion is { } motion && (!model.LinkedAction && !motion.WrapHorizontalPosition || !motion.HasValidSteps()))
            {
                throw new InvalidDataException("FFVII saved linked actor motion is invalid.");
            }
            if (model.Float is { } floating && (floating.Tick < 0 || floating.Tick > snapshot.Tick || floating.Remainder is < 0 or >= 120 || floating.Offset > 0 || floating.Offset < -300))
            {
                throw new InvalidDataException("FFVII saved Float presentation is invalid.");
            }
            if (model.Modifiers is { } modifiers && !ValidModelModifiers(modifiers) || model.Render is { } render && (render.Clip < 0 || render.Frame < 0 || render.Modifiers is null || !ValidModelModifiers(render.Modifiers)))
            {
                throw new InvalidDataException("FFVII saved actor model transform or rendered pose is invalid.");
            }
            if (model.Joints is { } joints)
            {
                Ff7BattleActorState actor = snapshot.Actors.Single(actor => actor.Actor.Slot == model.Slot);
                string prefix = ActorModelPrefix(actor, model.PresentedFrog ?? (actor.Actor.Statuses & 0x800) != 0);
                if (animations is null || joints.Length != animations.BoneCount(prefix) || joints.Any(joint => !float.IsFinite(joint.X) || !float.IsFinite(joint.Y) || !float.IsFinite(joint.Z)))
                {
                    throw new InvalidDataException("FFVII saved actor model joint cache is invalid.");
                }
            }
        }
        if (snapshot.Action is { AttachedTargetBone: byte bone } action)
        {
            int source = action.Command.ActorSlot;
            int target = snapshot.ModelPrimaryTarget;
            int index = ActorIndex(source);
            if (animations is null || source == target || (uint)index >= snapshot.ActorModels.Length || ActorIndex(target) < 0 || (action.Command.TargetMask & 1 << target) == 0)
            {
                throw new InvalidDataException("A saved attachment requires distinct source and target models.");
            }
            Ff7BattleActorState actor = snapshot.Actors[index];
            string prefix = ActorModelPrefix(actor, snapshot.ActorModels[index].PresentedFrog ?? (actor.Actor.Statuses & 0x800) != 0);
            if (bone + 1 >= animations.BoneCount(prefix))
            {
                throw new InvalidDataException("The saved attachment bone is outside the source model.");
            }
        }
        ValidateActorMotion(snapshot);
    }

    private static bool ValidModelModifiers(Ff7BattleActorModelModifiers modifiers) => (modifiers.TexturePalette is null || modifiers.TexturePalette.Keys.All(index => index is >= 0 and < 32)) && float.IsFinite(modifiers.ExtraAngleX) && float.IsFinite(modifiers.ExtraAngleY) && float.IsFinite(modifiers.ExtraAngleZ) && float.IsFinite(modifiers.ExtraX) && float.IsFinite(modifiers.ExtraY) && float.IsFinite(modifiers.ExtraZ);
}
