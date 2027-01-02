namespace Memoria.FF9.Runtime;

/// <summary>One non-looping hit, fall or recovery sample. A fade rate runs from 32 to zero.</summary>
public readonly record struct BattleKnockoutPose(int Motion, int Frame, int? FadeRate = null);

public sealed partial class Ff9Battle
{
    internal readonly record struct Segment(int Start, int End, int Motion, int FirstFrame = 0);
    internal sealed record FallState(bool Down, int End, int Sound, int Fade, int StoppedMotion, Segment[] Clips);

    private sealed class KnockoutTrack(int start, bool down)
    {
        private readonly List<Segment> clips = [];
        private int stoppedMotion;

        public bool Down { get; } = down;
        public int End { get; private set; } = start;
        public int Sound { get; set; } = -1;
        public int Fade { get; private set; } = -1;

        public FallState Capture() => new(Down, End, Sound, Fade, stoppedMotion, [.. clips]);

        public static KnockoutTrack Restore(Ff9Battle battle, BattleUnit unit, FallState saved)
        {
            if (saved.End < 0 || saved.Clips == null || saved.Clips.Any(clip => clip.Start < 0 || clip.Start > clip.End || clip.End > saved.End || clip.FirstFrame < 0 || clip.FirstFrame > int.MaxValue - (clip.End - clip.Start)) ||
                saved.Fade >= 0 && (saved.Clips.Length == 0 || saved.Fade != saved.End - 16))
            {
                throw new InvalidDataException("Invalid saved knockout track.");
            }
            KnockoutTrack track = new(saved.End, saved.Down) { Sound = saved.Sound, Fade = saved.Fade, stoppedMotion = saved.StoppedMotion };
            track.clips.AddRange(saved.Clips);
            if (saved.Fade >= 0 && unit.Monster is { } monster)
            {
                if ((uint)saved.StoppedMotion >= monster.MotionIds.Count || (uint)saved.Clips[^1].Motion >= monster.MotionIds.Count)
                {
                    throw new InvalidDataException("Invalid saved collapse motion.");
                }
                if (!battle.Resources.Assets.HasAnimation(monster.MotionIds[saved.StoppedMotion]))
                {
                    // Early snapshots kept the requested motion even when the clip was absent.
                    track.stoppedMotion = saved.Clips[^1].Motion;
                    unit.Knockout = track.At(battle.Frame - 1);
                }
            }
            return track;
        }

        public void Add(int motion, int length, int firstFrame = 0)
        {
            int end = checked(End + length);
            clips.Add(new Segment(End, end, motion, firstFrame));
            End = end;
        }

        public void Dissolve(int motion)
        {
            stoppedMotion = motion;
            Fade = End;
            End += 16;
        }

        public BattleKnockoutPose? At(int frame)
        {
            foreach (Segment segment in clips)
            {
                if (frame < segment.End)
                {
                    return new BattleKnockoutPose(segment.Motion, segment.FirstFrame + (frame - segment.Start));
                }
            }
            if (Fade >= 0)
            {
                Segment last = clips[^1];
                return new BattleKnockoutPose(stoppedMotion, last.FirstFrame + (last.End - last.Start) - 1, Math.Max(0, End - frame) * 2);
            }
            return Down ? new BattleKnockoutPose(4, 0) : null;
        }
    }

    private readonly KnockoutTrack?[] _knockouts = new KnockoutTrack?[8];
    private int _nextDeathSound;

    private void TickKnockouts()
    {
        foreach (BattleUnit unit in Units)
        {
            if (!unit.Active)
            {
                continue;
            }

            KnockoutTrack? track = _knockouts[unit.Slot];
            if (unit.IsPlayer && !unit.Alive && unit.Has(BattleCondition.AutoLife) && track is { Down: true } && Frame >= track.End && Performance == null)
            {
                unit.Status &= ~(uint)BattleCondition.AutoLife;
                unit.Hp = 1;
                unit.UpdateHealth();
                RestoreAssistedPartyVitals();
            }
            if (unit.Alive && track?.Down == true)
            {
                track = null;
                if (unit.IsPlayer && unit.Knockout is { Motion: 4 or 8 })
                {
                    track = new KnockoutTrack(Frame, down: false);
                    track.Add(6, Rig.Clip(unit, 6).FrameCount);
                    if (!unit.Has(BattleCondition.LowHp))
                    {
                        track.Add(5, Rig.Clip(unit, 5).FrameCount);
                    }
                }
            }
            else if (!unit.Alive && track?.Down != true && !DeathCommandPending(unit))
            {
                track = Fall(unit);
            }

            if (track is { Down: false } && (Frame >= track.End || unit.LastImpact is { HasHitMotion: true } hit && hit.Frame == Frame))
            {
                track = null;
            }
            _knockouts[unit.Slot] = track;
            unit.Knockout = unit.MasterSlot == unit.Slot ? track?.At(Frame) : null;
            if (track == null || unit.Monster == null)
            {
                continue;
            }

            if (Frame == track.Sound && Frame >= _nextDeathSound)
            {
                _nextDeathSound = Frame + 8;
                if (unit.Monster.DeathSoundId != ushort.MaxValue)
                {
                    Sound?.Invoke(new FieldSound(0xd000, unit.Monster.DeathSoundId, 0, 128, 127));
                }
            }
            if (Frame == track.Fade)
            {
                Sound?.Invoke(new FieldSound(0xd000, 121, 0, 128, 127));
                Sound?.Invoke(new FieldSound(0xd000, 120, 0, 128, 127));
            }
        }
    }

    private KnockoutTrack Fall(BattleUnit unit)
    {
        KnockoutTrack track = new(Frame, down: true);
        if (unit.MasterSlot != unit.Slot)
        {
            // A separately targetable part shares the surviving model. Its death
            // signals the battle script without a second fall or dissolve.
            track.Sound = Frame;
            return track;
        }
        if (unit.IsPlayer && !unit.EnteredAlive && Frame == 0)
        {
            return track;
        }
        int hit = unit.LastImpact is { HasHitMotion: true } impact && impact.Frame == Frame ? impact.Motion : -1;
        if (hit >= 0)
        {
            track.Add(hit, Rig.Clip(unit, hit).FrameCount);
        }
        if (unit.IsPlayer)
        {
            // Death from a spell or status can catch an actor with a
            // raised weapon. An actual hit already replaced that pose.
            if (hit < 0 && unit.Stance is { Motion: 32 } lowering)
            {
                int remaining = Rig.Clip(unit, 32).FrameCount - lowering.Frame;
                if (remaining > 0)
                {
                    track.Add(32, remaining, lowering.Frame);
                }
            }
            unit.Stance = null;
            if (hit != 3)
            {
                if (!unit.FellFromLowHp)
                {
                    track.Add(7, Rig.Clip(unit, 7).FrameCount);
                }
                track.Add(8, Rig.Clip(unit, 8).FrameCount);
            }
        }
        else
        {
            bool diesOnHit = hit == 3 && (unit.Monster!.Flags & 2) != 0;
            track.Sound = diesOnHit ? Frame : track.End;
            int collapse = diesOnHit ? 4 : 4 + unit.StandAnimation;
            (int ticks, bool hold) = Rig.MotionTiming(unit.Monster!.MotionIds[collapse]);
            if (hold)
            {
                // A missing collapse clip lasts one tick and does not sample the skeleton.
                // When the killing hit already supplied the fall, it freezes immediately.
                collapse = hit >= 0 ? hit : Ff9BattlePose.DefaultIdle(unit);
                if (!diesOnHit)
                {
                    int count = Rig.Clip(unit, collapse).FrameCount;
                    int held = hit >= 0 ? count - 1 : Math.Max(0, unit.AnimationFrame - 1) % count;
                    track.Add(collapse, ticks, held);
                }
            }
            else if (!diesOnHit)
            {
                track.Add(collapse, ticks);
            }
            track.Dissolve(collapse);
        }
        return track;
    }

    private bool DeathCommandPending(BattleUnit unit)
    {
        return unit.Monster is { } monster && (monster.Flags & 1) != 0 &&
            (_machine.Objects.Any(actor => actor.BattleSlot == unit.Slot && actor.Level <= 2) ||
             _commands.Any(command => command.Slot == unit.Slot && command.Kind == BattleActionKind.Death) ||
             CurrentTiming is { Kind: BattleActionKind.Death } active && active.Slot == unit.Slot);
    }

    private bool Falling(BattleUnit unit) => _knockouts[unit.Slot] is { Down: true } track && Frame < track.End;
}
