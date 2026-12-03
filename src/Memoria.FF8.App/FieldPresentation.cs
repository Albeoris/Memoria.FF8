using System.Collections.Frozen;
using System.Numerics;
using System.Runtime.InteropServices;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record FieldActorSample(object Owner, long PositionRevision, long AnimationRevision, ActorVisual Visual, int FirstFrame, int TerminalFrame, bool Loop, int AnimationStep);
internal sealed record FieldPresentationFrame(object Owner, long Frame, int CameraIndex, IReadOnlyList<FieldActorSample> Actors, BackgroundScrollFrame Scroll, long CameraRevision = 0, int? CameraActorId = null, NativeDrawPointParticles? DrawPointParticles = null, NativeFieldFadeState? Fade = null, IReadOnlyDictionary<int, Vector3>? BackgroundShades = null, NativeFieldParticlesState? FieldParticles = null, IReadOnlyList<NativeFieldParticleSprite>? FieldParticleSprites = null);
internal sealed record FieldPresentationSample(IReadOnlyList<ActorVisual> Actors, FieldBackgroundBlend? Background, DrawPointParticleBlend? DrawPointBlend = null, FieldFadeSample? Fade = null, IReadOnlyDictionary<int, Vector3>? BackgroundShades = null, FieldParticleBlend? FieldParticles = null);

/// <summary>Render-only history of completed field callbacks. Drawing never advances the VM or writes actors.</summary>
internal sealed class FieldPresentation
{
    private readonly CommittedPresentationHistory<(object Owner, long Frame), FieldPresentationFrame> history;
    private readonly Dictionary<int, FieldActorSample> previousActors = [];
    private FieldPresentationFrame? indexedFrame;

    public FieldPresentation()
    {
        history = new(
            (first, second) => ReferenceEquals(first.Owner, second.Owner) && first.Frame == second.Frame,
            (first, second) => ReferenceEquals(first.Owner, second.Owner) && second.Frame == first.Frame + 1,
            (first, second) => first.CameraIndex == second.CameraIndex && first.CameraRevision == second.CameraRevision && first.CameraActorId == second.CameraActorId && SameBackgroundOwner(first.Scroll.NativeWrap, second.Scroll.NativeWrap) && !HasPlacementChange(first, second));
    }

    public void Reset()
    {
        history.Reset();
        IndexPrevious(null);
    }

    private void IndexPrevious(FieldPresentationFrame? frame)
    {
        if (ReferenceEquals(frame, indexedFrame) && (frame is not null || previousActors.Count == 0))
        {
            return;
        }
        indexedFrame = null;
        previousActors.Clear();
        if (frame is not null)
        {
            for (int index = 0; index < frame.Actors.Count; index++)
            {
                FieldActorSample actor = frame.Actors[index];
                previousActors.Add(actor.Visual.ObjectId, actor);
            }
        }
        indexedFrame = frame;
    }

    public void Commit(object owner, long frame, Func<FieldPresentationFrame> prepare)
    {
        history.Commit((owner, frame), prepare);
    }

    public FieldPresentationSample Sample(FieldPresentationFrame latest, float fraction, bool smoothAnimation)
    {
        var (before, _) = history.Sample((latest.Owner, latest.Frame), fraction, () => latest, current => SameSnapshot(current, latest), reportPreviousCallbackError: true);
        IndexPrevious(before);
        ActorVisual[] actors = latest.Actors.Count == 0 ? [] : new ActorVisual[latest.Actors.Count];
        for (int index = 0; index < actors.Length; index++)
        {
            FieldActorSample newest = latest.Actors[index];
            actors[index] = Interpolate(previousActors.GetValueOrDefault(newest.Visual.ObjectId), newest, fraction, smoothAnimation);
        }
        FieldBackgroundBlend? background = before is null ? null : new(ToBackground(before.Scroll), ToBackground(latest.Scroll), fraction);
        DrawPointParticleBlend? particles = before?.DrawPointParticles is { } oldParticles && latest.DrawPointParticles is not null ? new(oldParticles, fraction) : null;
        FieldFadeSample? fade = latest.Fade is null ? null : before?.Fade is { } previousFade ? FieldFadeSample.Interpolate(previousFade, latest.Fade, fraction) : FieldFadeSample.FromNative(latest.Fade.Draw);
        IReadOnlyDictionary<int, Vector3>? shades = InterpolateShades(before?.BackgroundShades, latest.BackgroundShades, fraction);
        FieldParticleBlend? fieldParticles = before?.FieldParticles is { } previousPool && before.FieldParticleSprites is { } previousSprites && latest.FieldParticles is not null ? new(previousPool, previousSprites, fraction) : null;
        return new FieldPresentationSample(ImmutableCollectionsMarshal.AsImmutableArray(actors), background, particles, fade, shades, fieldParticles);
    }

    private static IReadOnlyDictionary<int, Vector3>? InterpolateShades(IReadOnlyDictionary<int, Vector3>? before, IReadOnlyDictionary<int, Vector3>? latest, float fraction)
    {
        if (latest is null)
        {
            return null;
        }
        if (latest.Count == 0)
        {
            return FrozenDictionary<int, Vector3>.Empty;
        }
        if (before is not { Count: > 0 })
        {
            return DetachShades(latest);
        }
        Dictionary<int, Vector3>? result = null;
        foreach ((int module, Vector3 color) in latest)
        {
            if (before.TryGetValue(module, out Vector3 old))
            {
                Vector3 blended = FieldColorInterpolation.Interpolate(old, color, fraction);
                if (blended != color)
                {
                    result ??= new(latest);
                    result[module] = blended;
                }
            }
        }
        return result?.AsReadOnly() ?? DetachShades(latest);
    }

    private static IReadOnlyDictionary<int, Vector3> DetachShades(IReadOnlyDictionary<int, Vector3> shades)
    {
        return shades is FrozenDictionary<int, Vector3> ? shades : new Dictionary<int, Vector3>(shades).AsReadOnly();
    }

    private static FieldBackgroundSample ToBackground(BackgroundScrollFrame frame) => new(frame.LayerOffsets, frame.ActorOffset, frame.NativeWrap, frame.LayerScales);

    private bool HasPlacementChange(FieldPresentationFrame before, FieldPresentationFrame after)
    {
        IndexPrevious(before);
        if (after.CameraActorId is int cameraActor)
        {
            for (int index = 0; index < after.Actors.Count; index++)
            {
                FieldActorSample actor = after.Actors[index];
                if (actor.Visual.ObjectId == cameraActor && (!previousActors.TryGetValue(cameraActor, out FieldActorSample? old) || !ReferenceEquals(old.Owner, actor.Owner) || old.PositionRevision != actor.PositionRevision))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool SameSnapshot(FieldPresentationFrame first, FieldPresentationFrame second)
    {
        if (!ReferenceEquals(first.Owner, second.Owner) || first.Frame != second.Frame || first.CameraIndex != second.CameraIndex || first.CameraRevision != second.CameraRevision || first.CameraActorId != second.CameraActorId || first.Actors.Count != second.Actors.Count || !ReferenceEquals(first.DrawPointParticles, second.DrawPointParticles) || first.Fade != second.Fade || !SameDictionary(first.BackgroundShades, second.BackgroundShades) || !ReferenceEquals(first.FieldParticles, second.FieldParticles) || !ReferenceEquals(first.FieldParticleSprites, second.FieldParticleSprites) || first.Scroll.ActorOffset != second.Scroll.ActorOffset || !SameDictionary(first.Scroll.LayerOffsets, second.Scroll.LayerOffsets) || !SameDictionary(first.Scroll.LayerScales, second.Scroll.LayerScales) || !SameWrap(first.Scroll.NativeWrap, second.Scroll.NativeWrap))
        {
            return false;
        }
        for (int index = 0; index < first.Actors.Count; index++)
        {
            FieldActorSample a = first.Actors[index];
            FieldActorSample b = second.Actors[index];
            if (!ReferenceEquals(a.Owner, b.Owner) || a.PositionRevision != b.PositionRevision || a.AnimationRevision != b.AnimationRevision || a.FirstFrame != b.FirstFrame || a.TerminalFrame != b.TerminalFrame || a.Loop != b.Loop || a.AnimationStep != b.AnimationStep || a.Visual with { SkinTranslations = null, RegisteredTextures = null, GroundShadowRadii601To608 = null } != b.Visual with { SkinTranslations = null, RegisteredTextures = null, GroundShadowRadii601To608 = null } || !SameDictionary(a.Visual.SkinTranslations, b.Visual.SkinTranslations))
            {
                return false;
            }
        }
        return true;
    }

    private static bool SameBackgroundOwner(FieldNativeBackgroundWrapFrame? first, FieldNativeBackgroundWrapFrame? second)
    {
        if (ReferenceEquals(first, second))
        {
            return true;
        }
        if (first is null || second is null || first.FieldId != second.FieldId || first.ProgramHash != second.ProgramHash || first.NativeNormalVersion != second.NativeNormalVersion || first.Layers.Length != second.Layers.Length)
        {
            return false;
        }
        for (int index = 0; index < first.Layers.Length; index++)
        {
            FieldNativeBackgroundWrapLayer left = first.Layers[index];
            FieldNativeBackgroundWrapLayer right = second.Layers[index];
            if (left.Layer != right.Layer || left.PeriodX != right.PeriodX || left.PeriodY != right.PeriodY)
            {
                return false;
            }
        }
        return true;
    }

    private static bool SameWrap(FieldNativeBackgroundWrapFrame? first, FieldNativeBackgroundWrapFrame? second)
    {
        return ReferenceEquals(first, second) || first is not null && second is not null && SameBackgroundOwner(first, second) && first.Left == second.Left && first.Right == second.Right && first.Top == second.Top && first.Bottom == second.Bottom && first.Layers.AsSpan().SequenceEqual(second.Layers.AsSpan()) && first.LayerCurrents.IsDefault == second.LayerCurrents.IsDefault && (first.LayerCurrents.IsDefault || first.LayerCurrents.AsSpan().SequenceEqual(second.LayerCurrents.AsSpan()));
    }

    private static bool SameDictionary<T>(IReadOnlyDictionary<int, T>? first, IReadOnlyDictionary<int, T>? second)
    {
        if (ReferenceEquals(first, second))
        {
            return true;
        }
        if (first is null || second is null || first.Count != second.Count)
        {
            return false;
        }
        foreach ((int key, T expected) in first)
        {
            if (!second.TryGetValue(key, out T? value) || !EqualityComparer<T>.Default.Equals(expected, value))
            {
                return false;
            }
        }
        return true;
    }

    private static ActorVisual Interpolate(FieldActorSample? previous, FieldActorSample current, float fraction, bool smoothAnimation)
    {
        ActorVisual after = current.Visual;
        bool compatible = previous is not null && ReferenceEquals(previous.Owner, current.Owner) && previous.PositionRevision == current.PositionRevision && previous.Visual.ModelId == after.ModelId && previous.Visual.Visible == after.Visible;
        ActorVisual before = compatible ? previous!.Visual : after;
        bool sameAnimation = compatible && previous!.AnimationRevision == current.AnimationRevision && before.AnimationId == after.AnimationId && before.AdditionalControlDisabled == after.AdditionalControlDisabled && previous.FirstFrame == current.FirstFrame && previous.TerminalFrame == current.TerminalFrame && previous.Loop == current.Loop;
        float previousPhase = sameAnimation ? before.AnimationFrame : after.AnimationFrame;
        float currentPhase = after.AnimationFrame;
        int length = current.TerminalFrame - current.FirstFrame;
        if (sameAnimation && current.Loop && length > 0)
        {
            if (current.AnimationStep >= 0 && currentPhase < previousPhase)
            {
                currentPhase += length;
            }
            else if (current.AnimationStep < 0 && currentPhase > previousPhase)
            {
                currentPhase -= length;
            }
        }
        FieldAnimationBlend? animation = smoothAnimation ? new(previousPhase, currentPhase, sameAnimation ? fraction : 1, current.FirstFrame, current.TerminalFrame, current.Loop) : null;
        FieldSpringBoneVisual? springs = after.SpringBones;
        if (smoothAnimation && compatible && springs is not null && before.SpringBones is { } prior && ReferenceEquals(prior.Simulation, springs.Simulation))
        {
            springs = springs with { Previous = prior.Current, Fraction = fraction };
        }
        return after with
        {
            X = Lerp(before.X, after.X, fraction),
            Y = Lerp(before.Y, after.Y, fraction),
            Z = Lerp(before.Z, after.Z, fraction),
            Direction = before.Direction + MathF.IEEERemainder(after.Direction - before.Direction, 256) * fraction,
            RootTranslationZ = Lerp(before.RootTranslationZ, after.RootTranslationZ, fraction),
            PresentationPolygonColor = compatible && fraction < 1 ? Color(before.PolygonColor, after.PolygonColor, fraction) : null,
            GroundShadowCentre = Vector(before.GroundShadowCentre, after.GroundShadowCentre, fraction),
            FirstControlRotation = sameAnimation ? Rotation(before.FirstControlRotation, after.FirstControlRotation, fraction) : after.FirstControlRotation,
            SkinTranslations = sameAnimation ? Translations(before.SkinTranslations, after.SkinTranslations, fraction) : after.SkinTranslations,
            AnimationBlend = animation,
            SpringBones = springs
        };
    }

    private static float Lerp(float first, float second, float fraction) => first + (second - first) * fraction;

    private static Vector3? Vector(Vector3? first, Vector3? second, float fraction) => first is Vector3 a && second is Vector3 b ? Vector3.Lerp(a, b, fraction) : second;

    private static Vector3? Color(Vector3? first, Vector3? second, float fraction) => first is Vector3 a && second is Vector3 b ? FieldColorInterpolation.Interpolate(a, b, fraction) : second;

    private static Vector3? Rotation(Vector3? first, Vector3? second, float fraction)
    {
        if (first is not Vector3 a || second is not Vector3 b)
        {
            return second;
        }
        return a + new Vector3(MathF.IEEERemainder(b.X - a.X, MathF.Tau), MathF.IEEERemainder(b.Y - a.Y, MathF.Tau), MathF.IEEERemainder(b.Z - a.Z, MathF.Tau)) * fraction;
    }

    private static IReadOnlyDictionary<int, Vector3>? Translations(IReadOnlyDictionary<int, Vector3>? first, IReadOnlyDictionary<int, Vector3>? second, float fraction)
    {
        return first is not null && second is { Count: > 0 } && first.Count == second.Count && second.Keys.All(first.ContainsKey) ? second.ToDictionary(pair => pair.Key, pair => Vector3.Lerp(first[pair.Key], pair.Value, fraction)) : second;
    }
}
