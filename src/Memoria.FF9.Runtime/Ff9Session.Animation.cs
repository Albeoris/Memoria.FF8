using System.Numerics;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    private readonly Dictionary<int, int> animationLengths = [];

    private int AnimationLength(int clip)
    {
        if (!animationLengths.TryGetValue(clip, out int frames))
        {
            frames = (Field.Motions?.Read(clip) ?? resources.ReadAnimation(clip)).FrameCount;
            animationLengths.Add(clip, frames);
        }
        return frames;
    }

    private void StartScriptAnimation(FieldActor actor, int clip)
    {
        actor.Animation.Start(clip, AnimationLength(clip));
        if (IsPlayer(actor))
        {
            State.HereIconAnimations++;
        }
    }

    private void AdvanceActorAnimation(FieldActor actor)
    {
        bool moved = actor.PreviousPosition is Vector3 position && position != actor.Position;
        actor.PreviousPosition = actor.Position;
        FieldAnimationState animation = actor.Animation;
        if (animation.Executing && actor.AnimationLeader is int id && State.Actors.TryGetValue(id, out FieldActor? leader))
        {
            // Link logical motions, not clip identifiers. The two actors can
            // use different skeletons and animation sets.
            int motion = leader.Animation.Clip;
            int selected = motion == leader.Idle ? actor.Idle : motion == leader.Walk ? actor.Walk : motion == leader.Run ? actor.Run : animation.Clip;
            if (World == null && selected > 0 && selected != animation.Clip && resources.FieldActors.RefreshLinkedClip(State.Map))
            {
                animation.Frame = 0;
                animation.Fraction = 0;
                animation.FrameCount = AnimationLength(selected);
                animation.Speed = animation.DefaultSpeed;
            }
            animation.Clip = selected;
            if (actor.RiderOffset.HasValue && selected > 0)
            {
                int frames = AnimationLength(selected);
                animation.FrameCount = frames;
                animation.Frame = (byte)(animation.Frame + 1) % frames;
            }
            else
            {
                animation.Frame = leader.Animation.Frame;
                animation.Fraction = leader.Animation.Fraction;
            }
            return;
        }

        animation.Advance(actor);
        if (animation.Executing || (!animation.Automatic && animation.Clip >= 0 && (animation.Mode & 1) != 0))
        {
            return;
        }

        // Wait-for-animation concerns explicit playback only. Event expressions
        // also read the current frame of ordinary idle and locomotion cycles.
        int clip = actor.AutomaticMotion(moved);
        if (clip <= 0 || actor.Model < 0)
        {
            animation.Clip = -1;
            animation.Automatic = false;
            animation.Frame = 0;
            return;
        }

        if (clip != animation.Clip)
        {
            animation.Automatic = true;
            animation.Clip = clip;
            animation.Frame = 0;
            animation.Fraction = 0;
            animation.FrameCount = AnimationLength(clip);
        }
        else
        {
            int elapsed = animation.Fraction + animation.Speed;
            animation.Fraction = elapsed & 15;
            animation.Frame += elapsed >> 4;
            if (animation.Frame < animation.FrameCount)
            {
                return;
            }
            animation.Frame = 0;
        }
        animation.Speed = clip == actor.Idle && actor.IdleSpeeds.Length == 4 ? actor.IdleSpeeds[Progress.Random.Byte() & 3] : animation.DefaultSpeed;
    }
}
