using System.Numerics;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

/// <summary>Samples the two most recent displayed FFVII actor poses without advancing the battle clock.</summary>
internal sealed class Ff7BattleActorMotionTimeline
{
    private readonly CommittedPresentationHistory<long, Ff7BattleActorVisual?[]> history = new(static (first, second) => first == second, static (first, second) => second == first + 1);
    private readonly Func<Ff7BattleActorVisual?[]> prepare;
    private readonly Ff7BattleActorVisual?[] first = new Ff7BattleActorVisual?[10];
    private readonly Ff7BattleActorVisual?[] second = new Ff7BattleActorVisual?[10];
    private Ff7BattleActorVisual?[]? previous;
    private Ff7BattleActorVisual?[]? current;
    private long callback;
    private float fraction;

    internal Ff7BattleActorMotionTimeline()
    {
        prepare = Prepare;
    }

    private Ff7BattleActorVisual?[] Prepare()
    {
        Ff7BattleActorVisual?[] next = ReferenceEquals(current, first) ? second : first;
        Array.Clear(next);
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
        Array.Clear(first);
        Array.Clear(second);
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

    internal (Vector3 Position, float Facing, Ff7BattlePoseBlend? Blend) Sample(int slot, Ff7BattleActorVisual actor, bool attached, Ff7BattleRenderer? renderer)
    {
        if (current is null)
        {
            return (actor.Position, actor.FacingRadians, null);
        }
        if (attached || actor.PresentationTransform.HasValue || actor.ModelModifiers is { Visible: false } or { Alpha: 0 })
        {
            current[slot] = null;
            if (previous is not null)
            {
                previous[slot] = null;
            }
            return (actor.Position, actor.FacingRadians, null);
        }
        current[slot] = actor;
        if (previous?[slot] is not { } before || before.ModelPrefix != actor.ModelPrefix || !ReferenceEquals(before.Limit, actor.Limit) || before.WeaponIndex != actor.WeaponIndex || before.ClipIndex != actor.ClipIndex || before.ModelModifiers?.PoseTransform != actor.ModelModifiers?.PoseTransform)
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
