using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

/// <summary>Samples the two most recent displayed FFVII actor poses without advancing the battle clock.</summary>
internal sealed class Ff7BattleActorMotionTimeline
{
    private sealed class Poses
    {
        public readonly Ff7BattleActorVisual?[] Actors = new Ff7BattleActorVisual?[10];
        public Ff7BattleSummonModelDraw? Summon;
        public IReadOnlyList<Ff7BattlePrimaryDraw>? Projectiles;

        public void Clear()
        {
            Array.Clear(Actors);
            Summon = null;
            Projectiles = null;
        }
    }

    private readonly CommittedPresentationHistory<long, Poses> history = new(static (first, second) => first == second, static (first, second) => second == first + 1);
    private readonly Func<Poses> prepare;
    private readonly Poses first = new();
    private readonly Poses second = new();
    private Poses? previous;
    private Poses? current;
    private long callback;
    private float fraction;

    internal Ff7BattleActorMotionTimeline()
    {
        prepare = Prepare;
    }

    private Poses Prepare()
    {
        Poses next = ReferenceEquals(current, first) ? second : first;
        next.Clear();
        return next;
    }

    internal void Reset()
    {
        if (current is null)
        {
            return;
        }
        history.Reset();
        previous = null;
        current = null;
        first.Clear();
        second.Clear();
    }

    internal static float Fraction(long tick, double remainderSeconds)
    {
        const int steps = Ff7BattleSession.LogicUpdatesPerPresentation;
        const double rate = Ff7BattleSession.LogicUpdatesPerSecond;
        // The presentation callback runs on the first update of each group.
        return tick == 0 ? 1 : CommittedPresentationTime.Fraction((tick - 1) % steps / rate + remainderSeconds, rate / steps);
    }

    internal void BeginFrame(long presentationTick, long tick, double remainderSeconds)
    {
        if (current is not null && callback != presentationTick)
        {
            history.Commit(presentationTick, prepare);
        }
        callback = presentationTick;
        fraction = Fraction(tick, remainderSeconds);
        (previous, current) = history.Sample(presentationTick, fraction, prepare);
    }

    internal Ff7BattleProjectileBlend? SampleProjectiles(IReadOnlyList<Ff7BattlePrimaryDraw>? draws)
    {
        if (current is null)
        {
            return null;
        }
        current.Projectiles = draws;
        return draws is { Count: > 0 } && previous?.Projectiles is { Count: > 0 } before ? new(before, fraction) : null;
    }

    internal Ff7BattleSummonBlend? SampleSummon(Ff7BattleSummonModelDraw? model, Ff7BattleSummonAnimation? animation)
    {
        if (current is null)
        {
            return null;
        }
        current.Summon = model;
        if (model is null || model.Transparency == 4096 || previous?.Summon is not { } before || before.Transparency == 4096 || before.Clip != model.Clip || !string.Equals(before.ArchivePrefix, model.ArchivePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        int delta = model.Frame - before.Frame;
        if (delta is not (0 or 1) && !(model.Frame == 0 && animation?.Model.BodyClips[model.Clip].FrameCount == before.Frame + 1))
        {
            return null;
        }
        return new(before, fraction);
    }

    internal (Vector3 Position, float Facing, Ff7BattlePoseBlend? Blend) Sample(int slot, Ff7BattleActorVisual actor, bool attached, Ff7BattleRenderer? renderer)
    {
        if (current is null)
        {
            return (actor.Position, actor.FacingRadians, null);
        }
        if (attached || actor.PresentationTransform.HasValue || actor.ModelModifiers is { Visible: false } or { Alpha: 0 })
        {
            current.Actors[slot] = null;
            if (previous is not null)
            {
                previous.Actors[slot] = null;
            }
            return (actor.Position, actor.FacingRadians, null);
        }
        current.Actors[slot] = actor;
        if (previous?.Actors[slot] is not { } before || before.ModelPrefix != actor.ModelPrefix || !ReferenceEquals(before.Limit, actor.Limit) || before.WeaponIndex != actor.WeaponIndex || before.ClipIndex != actor.ClipIndex || before.ModelModifiers?.PoseTransform != actor.ModelModifiers?.PoseTransform)
        {
            return (actor.Position, actor.FacingRadians, null);
        }
        int delta = actor.ClipFrame - before.ClipFrame;
        if (delta is not (0 or 1) && !(actor.ClipFrame == 0 && renderer?.GetClipFrameCount(actor.ModelPrefix, actor.ClipIndex, actor.Limit) == before.ClipFrame + 1))
        {
            return (actor.Position, actor.FacingRadians, null);
        }
        float yaw = before.FacingRadians + MathF.IEEERemainder(actor.FacingRadians - before.FacingRadians, MathF.Tau) * fraction;
        return (Vector3.Lerp(before.Position, actor.Position, fraction), yaw, delta == 0 ? null : new Ff7BattlePoseBlend(before.ClipFrame, fraction));
    }
}
