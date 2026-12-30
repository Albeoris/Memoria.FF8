using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    internal static bool IsFieldHiddenForPresentation(Ff7FieldProcess state)
    {
        // The native renderer first sees a field after its script and fade callbacks.
        // Initialization alone has not published the field's presentation yet.
        return state.Tick == 0 || state.FadeState?.HidesField == true;
    }

    private readonly CommittedPresentationHistory<(Ff7FieldHost Owner, long Tick), Ff7FieldPresentationFrame> fieldHistory = new(
        (first, second) => ReferenceEquals(first.Owner, second.Owner) && first.Tick == second.Tick,
        (first, second) => ReferenceEquals(first.Owner, second.Owner) && second.Tick == first.Tick + 1,
        (first, second) => first.State.Movie is not { Playing: true } && second.State.Movie is not { Playing: true });
    private Ff7FieldHost? springFieldOwner;
    public bool InterpolatePresentation { get; set; } = true;

    private void CommitScenePresentation()
    {
        Ff7Session session = Session!;
        ReleaseDepartedPresentation(session.World);
        if (session.ChocoboRace is null && (chocoboOwner is not null || chocoboVisualSource is not null))
        {
            chocoboOwner = null;
            ReleaseChocoboVisuals();
        }
        if (session.Battle is not null || session.Condor is not null || session.Submarine is not null)
        {
            ResetInterpolationPresentation();
            worldHistory.Reset();
        }
        else if (session.World is { } world)
        {
            ResetInterpolationPresentation();
            CommitWorldPresentation(world);
        }
        else if (session.ChocoboRace is { } race)
        {
            ResetFieldSprings();
            fieldHistory.Reset();
            waterAppearanceEffects.Clear();
            worldHistory.Reset();
            chocoboHistory.Commit((race, race.Tick), () => race.Frame);
        }
        else
        {
            chocoboHistory.Reset();
            worldHistory.Reset();
            Ff7FieldProcess state = session.Host.Process;
            if (appearance is Ff7AppearanceSelection.Selection mapped)
            {
                if (!ReferenceEquals(springFieldOwner, session.Host))
                {
                    ResetFieldSprings();
                    springFieldOwner = session.Host;
                }
                mapped.AdvanceFieldSprings(session, state);
            }
            fieldHistory.Commit((session.Host, state.Tick), () => PrepareFieldPresentation(session, state));
        }
    }

    private void ReleaseDepartedPresentation(Ff7WorldRuntime? world)
    {
        if (worldPresentationOwner is not null && !ReferenceEquals(worldPresentationOwner, world))
        {
            ResetWorldPresentation();
        }
        if (world is not null && renderer is not null)
        {
            ResetFieldRenderer();
        }
    }

    private void ResetFieldRenderer()
    {
        renderer = null;
        renderedModels = null;
        renderedGeneration = -1;
        customLightingEffects.Clear();
    }

    private void ResetInterpolationPresentation()
    {
        ResetFieldSprings();
        fieldHistory.Reset();
        chocoboHistory.Reset();
        waterAppearanceEffects.Clear();
    }

    private void ResetFieldSprings()
    {
        if (springFieldOwner is not null && appearance is Ff7AppearanceSelection.Selection mapped)
        {
            mapped.ResetFieldSprings();
        }
        springFieldOwner = null;
    }

    private float PresentationFraction(int fps)
    {
        bool interpolate = InterpolatePresentation && CommittedPresentationTime.ShouldInterpolate(fps, Ff7FieldTiming.CallbacksPerSecond) && !focusPaused && !userPaused && !debugMenu && error is null;
        return interpolate ? CommittedPresentationTime.Fraction(tickRemainder, Ff7FieldTiming.CallbacksPerSecond) : 1;
    }

    private (Ff7Actor[] Actors, FieldCameraMotion Camera, Vector2 Shake, Ff7FieldPresentationFrame Frame, float SpringFraction) SampleFieldPresentation(Ff7Session session, Ff7FieldProcess state, PcFieldCamera? movieCamera)
    {
        float fraction = PresentationFraction(PresentationPreferences.FieldFps);
        var (previous, current) = fieldHistory.Sample((session.Host, state.Tick), fraction, () => PrepareFieldPresentation(session, state), frame => Ff7FieldPresentation.Matches(frame.State, state));
        FieldCameraMotion camera = new(current.Camera ?? FieldCameraOffset(state, movieCamera));
        Vector2 shake = Ff7NativeCamera.PresentationShakeOffset(state);
        if (previous is null)
        {
            return (current.Actors, camera, shake, current, 1);
        }
        if (previous.Camera is Vector2 before && Ff7FieldPresentation.CanInterpolateCamera(previous.State, current.State))
        {
            camera = new FieldCameraMotion(before, camera.Current, fraction);
            shake = Vector2.Lerp(Ff7NativeCamera.PresentationShakeOffset(previous.State), shake, fraction);
        }
        Ff7Actor[]? interpolated = null;
        for (int index = 0; index < current.Actors.Length; index++)
        {
            Ff7Actor actor = current.Actors[index];
            if (actor.Visible && previous.ActorsBySlot.TryGetValue(actor.Slot, out Ff7Actor? old))
            {
                Ff7Actor sample = Ff7ActorPresentation.Interpolate(old, actor, fraction, current.AnimationFrames[actor.Slot]);
                if (!ReferenceEquals(sample, actor))
                {
                    interpolated ??= (Ff7Actor[])current.Actors.Clone();
                    interpolated[index] = sample;
                }
            }
        }
        return (interpolated ?? current.Actors, camera, shake, current, fraction);
    }

    internal static Ff7Actor NormalizeFieldActor(Ff7Actor actor, Ff7FieldProcess state, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, out int animationFrames)
    {
        string animation = Path.ChangeExtension(descriptor.Animations[actor.Animation], ".a");
        animationFrames = original.Animations[animation].Frames.Count;
        return Ff7ActorPresentation.NormalizePlayback(actor, state, animationFrames);
    }

    private Ff7FieldPresentationFrame PrepareFieldPresentation(Ff7Session session, Ff7FieldProcess state)
    {
        Ff7Actor[] actors = state.Actors.Select(actor => actor.Visible ? session.PrepareActorPresentation(actor) : actor).ToArray();
        Dictionary<int, int> animationFrames = [];
        for (int index = 0; index < actors.Length; index++)
        {
            Ff7Actor actor = actors[index];
            if (!actor.Visible)
            {
                continue;
            }
            actors[index] = NormalizeFieldActor(actor, state, session.Field.Models.Models[actor.Model], session.Models[actor.Model], out int count);
            animationFrames.Add(actor.Slot, count);
        }
        // Video supplies its own current camera on the draw path and never interpolates with field history.
        Vector2? camera = state.Movie is { Playing: true } ? null : FieldCameraOffset(state);
        return new(state, actors, actors.ToDictionary(actor => actor.Slot), animationFrames, camera, PrepareWaterAppearanceEffects(session, state));
    }
}

internal sealed record Ff7FieldPresentationFrame(Ff7FieldProcess State, Ff7Actor[] Actors, IReadOnlyDictionary<int, Ff7Actor> ActorsBySlot, IReadOnlyDictionary<int, int> AnimationFrames, Vector2? Camera, IReadOnlyDictionary<int, Ff7ModelRenderOverrides> WaterEffects)
{
    public IReadOnlyList<Ff7FieldWaterSplashVisual> WaterSplashes { get; } = Ff7FieldRenderer.InDrawOrder(Array.ConvertAll(State.NativeWaterSplashes, splash => new Ff7FieldWaterSplashVisual(splash.TextureIndex, new(splash.X, splash.Y), splash.Depth, splash.HalfSize)), splash => splash.TextureIndex);
}

internal static class Ff7FieldPresentation
{
    public static Vector2 InterpolateCameraOffset(Ff7FieldProcess previous, Ff7FieldProcess current, float fraction, PcFieldCamera? movieCamera = null)
    {
        Vector2 endpoint = Ff7NativeCamera.PresentationOffset(current, movieCamera);
        if (!CanInterpolateCamera(previous, current))
        {
            return endpoint;
        }
        if (!float.IsFinite(fraction))
        {
            throw new ArgumentOutOfRangeException(nameof(fraction));
        }
        return new FieldCameraMotion(Ff7NativeCamera.PresentationOffset(previous), endpoint, Math.Clamp(fraction, 0, 1)).Sample;
    }

    internal static bool Matches(Ff7FieldProcess first, Ff7FieldProcess second)
    {
        return ReferenceEquals(first.Actors, second.Actors) && ReferenceEquals(first.NativeWaterSplashes, second.NativeWaterSplashes)
            && first.PlayerLocked == second.PlayerLocked && (first.Join is null) == (second.Join is null)
            && first.CameraFollowPlayer == second.CameraFollowPlayer && first.CameraTracking == second.CameraTracking && first.CameraScroll == second.CameraScroll
            && first.CameraEpoch == second.CameraEpoch && first.CameraX == second.CameraX && first.CameraY == second.CameraY && first.CameraShakeX == second.CameraShakeX && first.CameraShakeY == second.CameraShakeY && first.Movie == second.Movie;
    }

    internal static bool CanInterpolateCamera(Ff7FieldProcess previous, Ff7FieldProcess current)
    {
        if (previous.Movie is { Playing: true } || current.Movie is { Playing: true } || previous.CameraEpoch != current.CameraEpoch)
        {
            return false;
        }
        int? target = current.CameraTracking?.Slot ?? (current.CameraFollowPlayer != false ? current.Actors.SingleOrDefault(actor => actor.PlayerControlled)?.Slot : null);
        if (target is int slot && current.Actors.SingleOrDefault(actor => actor.Slot == slot) is { } actor && previous.Actors.SingleOrDefault(actor => actor.Slot == slot)?.PlacementEpoch != actor.PlacementEpoch)
        {
            return false;
        }
        return current.CameraFollowPlayer != false || current.CameraTracking is { Completed: false } || previous.CameraTracking is { Completed: false } || current.CameraScroll is { Completed: false } || previous.CameraScroll is { Completed: false } || previous.CameraX == current.CameraX && previous.CameraY == current.CameraY;
    }
}

internal static class Ff7ActorPresentation
{
    public static Ff7FieldGait ReadGait(Ff7Actor actor, Ff7FieldProcess state)
    {
        if (!actor.AnimationLoop || actor.AnimationStopped || actor.RequestedAnimation is not null || actor.Jump is not null || actor.Ladder is not null)
        {
            return Ff7FieldGait.None;
        }

        Ff7Motion? motion = actor.EntityBound ? Array.Find(state.Motions, item => item.Entity == actor.Entity) : null;
        if (actor.AnimationStatus == 1 && (motion is { Animated: true } || actor.EntityBound && state.Join?.Followers.Any(follower => follower.Entity == actor.Entity && follower.Stage == 1) == true))
        {
            return actor.Animation switch
            {
                1 => Ff7FieldGait.Walk,
                2 => Ff7FieldGait.Run,
                _ => Ff7FieldGait.None
            };
        }

        if (motion is not null || !UsesFreePlayerClock(actor, state) || actor.Animation == state.NativeIdleAnimation || state.NativeWalkAnimation == state.NativeRunAnimation)
        {
            return Ff7FieldGait.None;
        }
        if (actor.Animation == state.NativeWalkAnimation)
        {
            return Ff7FieldGait.Walk;
        }
        return actor.Animation == state.NativeRunAnimation ? Ff7FieldGait.Run : Ff7FieldGait.None;
    }

    public static Ff7FieldLoopClock ReadLoopClock(Ff7Actor actor, Ff7FieldProcess state)
    {
        if (UsesFreePlayerClock(actor, state))
        {
            return new(actor.AnimationSpeed, ResetBeforeAdvance: false);
        }
        return actor.Ladder is null && actor.Jump is null && actor.AnimationStatus is 0 or 1
            ? new(actor.AnimationSpeed, ResetBeforeAdvance: true)
            : default;
    }

    private static bool UsesFreePlayerClock(Ff7Actor actor, Ff7FieldProcess state)
    {
        return actor.PlayerControlled && !state.PlayerLocked && state.Join is null && actor.Ladder is null && actor.Jump is null;
    }

    public static Ff7Actor NormalizePlayback(Ff7Actor actor, Ff7FieldProcess state, int animationFrames)
    {
        // The native free-player clock wraps the whole clip even if a script left hold flags behind.
        if (UsesFreePlayerClock(actor, state))
        {
            return actor with { FirstAnimationFrame = 0, LastAnimationFrame = animationFrames - 1, AnimationLoop = true, HoldAnimation = false, AnimationStopped = false };
        }
        if (actor.FirstAnimationFrame != 0 && actor.AnimationLoop && !actor.HoldAnimation && !actor.AnimationStopped && (actor.LastAnimationFrame < 0 || actor.LastAnimationFrame >= animationFrames - 1))
        {
            return actor with { FirstAnimationFrame = 0 };
        }
        return actor;
    }

    public static Ff7Actor Interpolate(Ff7Actor previous, Ff7Actor current, float fraction, int animationFrames)
    {
        if (previous.Model != current.Model || previous.Visible != current.Visible || previous.Entity != current.Entity || previous.Slot != current.Slot || previous.EntityBound != current.EntityBound || previous.PartyCharacter != current.PartyCharacter || previous.PlacementEpoch != current.PlacementEpoch || previous.AppearanceEpoch != current.AppearanceEpoch)
        {
            return current;
        }
        if (Math.Abs((long)current.X4096 - previous.X4096) > 32767L * 4096 || Math.Abs((long)current.Y4096 - previous.Y4096) > 32767L * 4096 || Math.Abs((long)current.Z4096 - previous.Z4096) > 32767L * 4096)
        {
            return current;
        }
        fraction = Math.Clamp(fraction, 0, 1);
        int Lerp(int before, int after) => checked((int)Math.Round(before + ((double)after - before) * fraction));
        int phase = current.AnimationFrame16;
        if (previous.AnimationEpoch == current.AnimationEpoch && previous.Animation == current.Animation && previous.FirstAnimationFrame == current.FirstAnimationFrame && previous.LastAnimationFrame == current.LastAnimationFrame && previous.AnimationLoop == current.AnimationLoop)
        {
            int end = Math.Min(animationFrames, current.LastAnimationFrame < 0 ? animationFrames : current.LastAnimationFrame + 1) * 16;
            // A full native loop restarts at zero. The first frame can still describe a preceding scripted action.
            int first = end == animationFrames * 16 ? 0 : current.FirstAnimationFrame * 16;
            if (current.AnimationLoop && end > first && phase < previous.AnimationFrame16)
            {
                phase += end - first;
            }
            phase = Lerp(previous.AnimationFrame16, phase);
            if (current.AnimationLoop && end > first && phase >= end)
            {
                phase = first + (phase - first) % (end - first);
            }
        }
        int direction = (previous.Direction + (int)Math.Round(Math.IEEERemainder(current.Direction - previous.Direction, 256) * fraction)) & 255;
        if (phase == current.AnimationFrame16 && direction == current.Direction && previous.X4096 == current.X4096 && previous.Y4096 == current.Y4096 && previous.Z4096 == current.Z4096 && previous.OffsetX == current.OffsetX && previous.OffsetY == current.OffsetY && previous.OffsetZ == current.OffsetZ)
        {
            return current;
        }
        return current with
        {
            X4096 = Lerp(previous.X4096, current.X4096),
            Y4096 = Lerp(previous.Y4096, current.Y4096),
            Z4096 = Lerp(previous.Z4096, current.Z4096),
            OffsetX = Lerp(previous.OffsetX, current.OffsetX),
            OffsetY = Lerp(previous.OffsetY, current.OffsetY),
            OffsetZ = Lerp(previous.OffsetZ, current.OffsetZ),
            Direction = direction,
            AnimationFrame16 = phase
        };
    }
}
