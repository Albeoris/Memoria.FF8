using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

[assembly: InternalsVisibleTo("Memoria.FF8.Rendering")]
[assembly: InternalsVisibleTo("Memoria.FF8.Assets.Tests")]

namespace Memoria.FF9.Runtime;

public sealed record Ff9BattleEffectPose(Vector3 Position, float Heading, int Motion, int MotionFrame, bool Hidden, int HiddenMeshes, int? AnimationId = null, int? Scale = null)
{
    public Vector3 ColorOffset { get; init; }
    public Vector3 WeaponColorOffset { get; init; }
    public bool Translucent { get; init; }
    public bool WeaponTranslucent { get; init; }
    public bool WeaponHidden { get; init; }
    public float Pitch { get; init; }
    public float Roll { get; init; }
    public Vector3? AxisScale { get; init; }
}

public sealed record BattleCommandTiming(BattleActionKind Kind, int Slot, int Ability, int TargetMask, int Start, int Impact, int End);

internal readonly record struct BattleMeshChange(int Frame, int Slot, int HiddenMeshes);

internal readonly record struct BattleStatusReset(int Frame, int Slot, bool Initialize)
{
    public const uint Removable = ~(uint)(BattleCondition.EasyKill | BattleCondition.Death | BattleCondition.LowHp | BattleCondition.Stop);
}

/// <summary>One command's visual and combat timeline, shared by interactive and headless simulation.</summary>
internal sealed class BattlePerformance
{
    internal sealed record Playback(int EffectId, int Start, bool Overlay, int TargetSlot, Vector3 Target, IReadOnlyList<Ff9BattleEffectFrame> Frames);

    internal sealed record Launch(BattleAction Action, Ff9Battle.Command Command, BattleUnit.Appearance[] Actors, bool FixedCamera = false, bool? OpeningCamera = null);
    internal sealed record Snapshot(Launch Opening, BattleCommandTiming Timing, BattleReflection? Reflection, bool ItemSpent, bool Miss, int? Sacrifice,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BattleStill? Still = null);

    private readonly Dictionary<int, int> impacts = [];
    private readonly List<(int Frame, int Mask)> figures = [];
    private readonly Launch opening;
    public Snapshot Capture() => new(opening, Timing, Reflection, ItemSpent, Miss, Sacrifice, Still);
    public BattleStill? Still { get; private set; }

    public void ObserveScreen(Ff9Battle battle)
    {
        if (RequestsScreen(battle.Frame - 1))
        {
            Still = BattleStill.Capture(battle);
        }
    }

    public void RestoreScreen(BattleStill? still, int frame)
    {
        if (still != null && (still.Tick < 0 || still.Tick >= frame || !RequestsScreen(still.Tick) || still.Actors?.Length != opening.Actors.Length))
        {
            throw new InvalidDataException("Invalid screen capture in battle command.");
        }
        Still = still;
    }

    private bool RequestsScreen(int tick)
    {
        foreach (Playback effect in Effects)
        {
            int index = tick - effect.Start;
            if ((uint)index < effect.Frames.Count && effect.Frames[index].Snapshot == index)
            {
                return true;
            }
        }
        return false;
    }
    public BattleCommandTiming Timing { get; }
    public BattleChange? RowChange { get; }
    public bool ItemSpent { get; set; }
    public int? TranceChangeFrame { get; }
    public List<BattleStatusReset> StatusResets { get; } = [];
    public List<BattleMeshChange> MeshChanges { get; } = [];
    public HashSet<int> EventSignals { get; } = [];
    public HashSet<int> Titles { get; } = [];
    public BattleReflection? Reflection { get; }
    public Ff9BattleEffectSequence? Sequence { get; }
    public List<Playback> Effects { get; } = [];
    public bool Miss { get; set; }
    public bool HasCalculation { get; }
    public int? Sacrifice { get; set; }
    public int TargetsAt(int frame) => impacts.GetValueOrDefault(frame);

    public int FigureFrame(int frame, int mask)
    {
        if (opening.Action.Program is 40 or 41)
        {
            return frame;
        }
        int next = int.MaxValue;
        foreach ((int at, int targets) in figures)
        {
            if (at >= frame && (targets & mask) != 0)
            {
                next = Math.Min(next, at);
            }
        }
        return next == int.MaxValue ? frame : next;
    }

    private void AddEvents(Ff9BattleEffectNative execution, int start)
    {
        foreach (BattleMeshChange change in execution.MeshChanges)
        {
            MeshChanges.Add(change with { Frame = start + change.Frame });
        }
        foreach (BattleStatusReset reset in execution.StatusResets)
        {
            StatusResets.Add(reset with { Frame = start + reset.Frame });
        }
        foreach (int titleFrame in execution.TitleFrames)
        {
            Titles.Add(start + titleFrame);
        }
        foreach (int signalFrame in execution.SignalFrames)
        {
            EventSignals.Add(start + signalFrame);
        }
        foreach ((int frame, int mask) in execution.Impacts)
        {
            int at = start + frame;
            impacts[at] = impacts.GetValueOrDefault(at) | mask;
        }
        foreach ((int frame, int mask) in execution.Figures)
        {
            figures.Add((start + frame, mask));
        }
    }

    public BattlePerformance(Ff9Battle battle, BattleAction action, BattleReflection? reflection, Ff9Battle.Command command, BattleCommandTiming? restoredTiming = null, Launch? restoredLaunch = null, Func<bool>? selectOpeningCamera = null)
    {
        // These inputs describe only this performance. Host preferences can
        // change without changing an already sampled effect during restoration.
        opening = new Launch(action, command, battle.Units.Select(unit => unit.CapturePose()).ToArray(), restoredLaunch?.FixedCamera ?? battle.Configuration.Settings.FixedCamera, restoredLaunch?.OpeningCamera);
        Reflection = reflection;
        BattleAction first = reflection == null ? action : action with { TargetMask = reflection.FirstTargets };
        Ff9Resources resources = battle.Resources.Assets;
        BattleUnit actor = battle.Units.First(unit => unit.Slot == action.Slot);
        BattleGuestCommand? guest = battle.GuestCommand(command);
        if (guest is { Presentation: null })
        {
            Titles.Add(action.Frame);
            int frames = battle.Rig.Clip(actor, 9).FrameCount;
            int impact = action.Frame + frames;
            impacts.Add(impact, first.TargetMask);
            if (reflection is { Direct: not 0 })
            {
                impacts.Add(impact + frames, reflection.Destinations);
            }
            HasCalculation = true;
            Timing = new BattleCommandTiming(action.Kind, action.Slot, action.Ability, action.TargetMask, action.Frame, impact, impacts.Keys.Max() + 1);
            return;
        }
        if (command.CommandId == 7)
        {
            Titles.Add(action.Frame);
            RowChange = new BattleChange(battle, actor);
            int impact = action.Frame + RowChange.Impact;
            impacts.Add(impact, actor.Mask);
            HasCalculation = true;
            Timing = new BattleCommandTiming(action.Kind, action.Slot, action.Ability, actor.Mask, action.Frame, impact, action.Frame + RowChange.Duration);
            return;
        }

        IReadOnlyList<BattleEffectCue> cues;
        switch (action.Kind)
        {
            case BattleActionKind.Defend:
                Titles.Add(action.Frame);
                cues = [];
                break;
            case BattleActionKind.Attack:
                cues = [new BattleEffectCue(100 + actor.Member!.SerialId)];
                break;
            case BattleActionKind.Steal:
                int effect = actor.Member!.SerialId switch
                {
                    0 => 200,
                    1 => 273,
                    14 => 19,
                    15 => 119,
                    _ => 20
                };
                cues = [new BattleEffectCue(effect)];
                break;
            case BattleActionKind.Throw:
                int shape = resources.Party.Items[action.Ability].Shape;
                int projectile = shape switch
                {
                    1 => 272,
                    2 => 266,
                    3 or 4 => 267,
                    5 => 268,
                    6 => 269,
                    7 => 265,
                    8 or 9 or 10 => 270,
                    11 => 271,
                    12 => 277,
                    _ => throw new NotSupportedException($"Unsupported thrown weapon shape {shape}.")
                };
                cues = [new BattleEffectCue(projectile)];
                break;
            case BattleActionKind.Trance:
                cues = [new BattleEffectCue(actor.Has(BattleCondition.Trance) ? 257 : 489)];
                break;
            case BattleActionKind.Item:
                int item = action.Ability - (resources.Party.Items.Length - resources.Party.ItemEffects.Length);
                cues = [new BattleEffectCue((int)(resources.Party.ItemEffects[item].Command >> 8 & 511), Flags: 2)];
                break;
            case BattleActionKind.Jump:
            case BattleActionKind.Spear:
            case BattleActionKind.Spell:
                BattleAttack spell = command.ReturnMagic ? battle.Resources.Scene.Attacks[action.Ability] : guest?.Presentation ?? resources.Party.Abilities[action.Ability];
                bool alternate = command.ShortSummon || command.MeteorMiss || command.CommandId is 32 or 33 || spell.Cursor == 3 && BitOperations.IsPow2(action.TargetMask);
                byte flags = command.CommandId is 57 or 58 ? (byte)1 : spell.Program == 63 ? (byte)4 : (byte)0;
                cues = [new BattleEffectCue(alternate ? spell.SecondaryVisualId : spell.VisualId, Flags: flags)];
                break;
            default:
                BattleVisualSequence script = BattleVisualSequence.Read(resources.BattleSequence(battle.Resources.Id).Span, action.Ability);
                Sequence = new Ff9BattleEffectSequence(battle.Rig, script, battle, action);
                Sequence.OpeningCamera = opening.OpeningCamera;
                cues = script.Effects;
                break;
        }

        int start = action.Frame;
        int duration = 1;
        if (action.Kind == BattleActionKind.Defend)
        {
            // A guard already in progress in an older save retains its recorded end.
            duration = restoredTiming?.End == start + 1 ? 1 : battle.Rig.Clip(actor, 12).FrameCount;
        }
        int? signalStart = null;
        int? signalFinish = null;
        for (int i = 0; i < cues.Count; i++)
        {
            BattleEffectCue cue = cues[i];
            Ff9BattleEffectNative execution = new(resources, battle.Rig, battle, first, cue, reflection?.Sources ?? 0)
            {
                AutoPotion = command.CommandId == 51,
                FixedCamera = opening.FixedCamera
            };
            IReadOnlyList<Ff9BattleEffectFrame> frames = execution.Capture(Sequence, i, selectOpeningCamera);
            if (Sequence?.OpeningCamera != opening.OpeningCamera)
            {
                opening = opening with { OpeningCamera = Sequence?.OpeningCamera };
            }
            Sequence?.Finish(i, frames.Count);
            int offset = Sequence?.Timing(i).Request ?? 0;
            Effects.Add(new Playback(cue.Id, start + offset, execution.Overlay, execution.TargetSlot, execution.Target, frames));
            duration = Math.Max(duration, offset + frames.Count);
            if (action.Kind == BattleActionKind.Trance)
            {
                TranceChangeFrame = start + offset + (execution.TranceChangeFrame ?? throw new InvalidDataException("A trance effect ended before the model change."));
            }

            if (action.Kind == BattleActionKind.ScriptSequence && battle.Resources.SequenceSignals.TryGetValue(action.Ability, out BattleSequenceSignal? signal) && signal.EffectId == cue.Id)
            {
                if (signal.Callback != 112 || execution.SignalFrames.Count != 1 || execution.SignalFrames[0] - execution.StartFrame != signal.TriggerFrame)
                {
                    throw new InvalidDataException($"Effect {cue.Id} callback differs from the event schedule.");
                }
                signalStart = start + offset + execution.StartFrame;
                signalFinish = signalStart + signal.FinishFrame;
            }

            AddEvents(execution, start + offset);
        }

        if (Sequence != null)
        {
            duration = Math.Max(duration, Sequence.Duration);
            foreach (int tick in Sequence.Calculations)
            {
                impacts[start + tick] = first.TargetMask;
            }
        }

        if (reflection is { Direct: not 0 })
        {
            // When only some targets reflect, the native command plays the
            // direct portion first and then requests a second effect pass.
            int offset = duration;
            BattleAction returned = action with { Frame = start + offset, TargetMask = reflection.Destinations };
            Ff9BattleEffectNative execution = new(resources, battle.Rig, battle, returned, new BattleEffectCue(reflection.Effect, Flags: 17)) { FixedCamera = opening.FixedCamera };
            IReadOnlyList<Ff9BattleEffectFrame> frames = execution.Capture(null, 0);
            Effects.Add(new Playback(reflection.Effect, returned.Frame, execution.Overlay, execution.TargetSlot, execution.Target, frames));
            duration += frames.Count;
            if (execution.Impacts.Count == 0)
            {
                throw new InvalidDataException("A reflected spell ended before its return impact.");
            }
            AddEvents(execution, returned.Frame);
        }

        // Scripted sequences issue no combat program. Their start receipt corresponds
        // to the overlay entry after loading, where its event-relative clock begins.
        HasCalculation = impacts.Count != 0;
        // A message or motion alone never invokes the attack program,
        // even when the sequence has a physical ability record.
        bool presentation = !HasCalculation && Sequence != null && (cues.Count == 0 || action.Program == 64);
        if (action.Kind == BattleActionKind.ScriptSequence || presentation)
        {
            impacts.Clear();
            impacts[signalStart ?? start] = action.TargetMask;
        }
        else if (action.Kind is BattleActionKind.Defend or BattleActionKind.Trance)
        {
            impacts[start] = action.TargetMask;
        }
        else if (impacts.Count == 0)
        {
            throw new NotSupportedException($"Battle {battle.Resources.Id} {action.Kind} {action.Ability} has no impact instruction.");
        }

        Timing = new BattleCommandTiming(action.Kind, action.Slot, action.Ability, action.TargetMask, start, impacts.Keys.Min(), signalFinish ?? Math.Max(start + duration, impacts.Keys.Max() + 1));
    }
}
