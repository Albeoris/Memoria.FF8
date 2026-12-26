using System.Numerics;
using System.Runtime.CompilerServices;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

[assembly: InternalsVisibleTo("Memoria.FF8.Rendering")]

namespace Memoria.FF9.Runtime;

public sealed record Ff9BattleEffectPose(Vector3 Position, float Heading, int Motion, int MotionFrame, bool Hidden, int HiddenMeshes, int? AnimationId = null, int? Scale = null);

public sealed record BattleCommandTiming(BattleActionKind Kind, int Slot, int Ability, int TargetMask, int Start, int Impact, int End);

/// <summary>One command's visual and combat timeline, shared by interactive and headless simulation.</summary>
internal sealed class BattlePerformance
{
    internal sealed record Playback(int Start, bool Overlay, int TargetSlot, Vector3 Target, IReadOnlyList<Ff9BattleEffectFrame> Frames);

    private readonly Dictionary<int, int> impacts = [];
    public BattleCommandTiming Timing { get; }
    public Ff9BattleEffectSequence? Sequence { get; }
    public List<Playback> Effects { get; } = [];
    public bool Miss { get; set; }
    public int? Sacrifice { get; set; }
    public int TargetsAt(int frame) => impacts.GetValueOrDefault(frame);

    public BattlePerformance(Ff9Battle battle, BattleAction action)
    {
        Ff9Resources resources = battle.Resources.Assets;
        BattleUnit actor = battle.Units.First(unit => unit.Slot == action.Slot);
        IReadOnlyList<BattleEffectCue> cues;
        switch (action.Kind)
        {
            case BattleActionKind.Defend:
                cues = [];
                break;
            case BattleActionKind.Attack:
                cues = [new BattleEffectCue(100 + actor.Member!.SerialId)];
                break;
            case BattleActionKind.Trance:
                cues = [new BattleEffectCue(actor.Has(BattleCondition.Trance) ? 257 : 489)];
                break;
            case BattleActionKind.Item:
                int item = action.Ability - (resources.Party.Items.Length - resources.Party.ItemEffects.Length);
                cues = [new BattleEffectCue((int)(resources.Party.ItemEffects[item].Command >> 8 & 511), Flags: 2)];
                break;
            case BattleActionKind.Spell:
                BattleAttack spell = resources.Party.Abilities[action.Ability];
                cues = [new BattleEffectCue(spell.Cursor == 3 && BitOperations.IsPow2(action.TargetMask) ? spell.SecondaryVisualId : spell.VisualId)];
                break;
            default:
                BattleVisualSequence script = BattleVisualSequence.Read(resources.BattleSequence(battle.Resources.Id).Span, action.Ability);
                Sequence = new Ff9BattleEffectSequence(battle.Rig, script, battle, action);
                cues = script.Effects;
                break;
        }

        int start = action.Frame;
        int duration = 1;
        int? signalStart = null;
        int? signalFinish = null;
        for (int i = 0; i < cues.Count; i++)
        {
            BattleEffectCue cue = cues[i];
            Ff9BattleEffectNative execution = new(resources, battle.Rig, battle, action, cue);
            IReadOnlyList<Ff9BattleEffectFrame> frames = execution.Capture(Sequence, i);
            Sequence?.Finish(i, frames.Count);
            int offset = Sequence?.Timing(i).Request ?? 0;
            Effects.Add(new Playback(start + offset, execution.Overlay, execution.TargetSlot, execution.Target, frames));
            duration = Math.Max(duration, offset + frames.Count);

            if (action.Kind == BattleActionKind.ScriptSequence && battle.Resources.SequenceSignals.TryGetValue(action.Ability, out BattleSequenceSignal? signal) && signal.EffectId == cue.Id)
            {
                if (execution.SignalFrame - execution.StartFrame != signal.TriggerFrame)
                {
                    throw new InvalidDataException($"Effect {cue.Id} callback differs from the event schedule.");
                }
                signalStart = start + offset + execution.StartFrame;
                signalFinish = signalStart + signal.FinishFrame;
            }

            foreach ((int frame, int mask) in execution.Impacts)
            {
                int at = start + offset + frame;
                impacts[at] = impacts.GetValueOrDefault(at) | mask;
            }
        }

        if (Sequence != null)
        {
            duration = Math.Max(duration, Sequence.Duration);
            foreach (int tick in Sequence.Calculations)
            {
                impacts[start + tick] = action.TargetMask;
            }
        }

        // Scripted sequences issue no combat program. Their start receipt corresponds
        // to the overlay entry after loading, where its event-relative clock begins.
        if (action.Kind == BattleActionKind.ScriptSequence || action.Program == 64)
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
