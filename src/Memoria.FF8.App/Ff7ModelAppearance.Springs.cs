using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed partial class Ff7ModelAppearance
{
    private readonly int[] springParents;
    private readonly Dictionary<(int Slot, int Entity, int Model), SpringTrack> fieldSprings = [];
    private FieldSpringBoneSimulation? springConstraint;

    internal void AdvanceFieldSprings(Ff7ActorVisual actor, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, float deltaSeconds)
    {
        if (springParents.Length > 0)
        {
            _ = TryCreateCore(actor, descriptor, original, false, out _, out _, springDeltaSeconds: deltaSeconds);
        }
    }

    internal void ResetFieldSprings()
    {
        fieldSprings.Clear();
        if (springParents.Length > 0)
        {
            compatiblePoses.Clear();
        }
    }

    private Vector3[]? PoseFieldSprings(Ff7ActorVisual actor, FieldModel target, Matrix4x4[] pose, Matrix4x4 modelToWorld, float deltaSeconds)
    {
        // Keep spring force in FFVIII model units while retaining FFVII world motion and its up axis.
        float scale = new Vector3(modelToWorld.M11, modelToWorld.M12, modelToWorld.M13).Length();
        Matrix4x4 springSpace = modelToWorld * Matrix4x4.CreateScale(1 / scale);
        var key = (actor.PhysicalSlot, actor.EntityId, actor.ModelIndex);
        if (actor.SpringSample is { } sample)
        {
            fieldSprings.TryGetValue(key, out SpringTrack? track);
            bool sameActor = track is not null && track.Sample.PlacementEpoch == sample.PlacementEpoch && track.Sample.AppearanceEpoch == sample.AppearanceEpoch;
            if (deltaSeconds > 0)
            {
                if (sameActor && track!.Sample.Tick == sample.Tick)
                {
                    return null;
                }
                if (!sameActor || track!.Sample.Tick != sample.Tick - 1)
                {
                    track = new(new(springParents, geometry.SpringBones));
                    fieldSprings[key] = track;
                }
                track.Previous = track.Current;
                track.Sample = sample;
                _ = track.Simulation.Step(pose, springSpace, deltaSeconds);
                track.Current = track.Simulation.Capture();
                track.PreviousSurface = track.CurrentSurface;
                track.CurrentSurface = null;
                if (target.SpringSurface is { } surface)
                {
                    Matrix4x4[] sampled = track.Simulation.Pose(pose, springSpace, track.Current, track.Current, 1);
                    track.CurrentSurface = surface.Capture(target.PosePresentationBones(sampled, null), track.PreviousSurface);
                }
                return null;
            }
            if (sameActor && track!.Sample.Tick == sample.Tick && track.Current is { } current)
            {
                Matrix4x4[] sampled = track.Simulation.Pose(pose, springSpace, track.Previous ?? current, current, sample.Fraction);
                Vector3[] positions = target.PosePresentationBones(sampled, null);
                if (target.SpringSurface is { } surface)
                {
                    if (track.CurrentSurface is { } offsets)
                    {
                        surface.Sample(positions, track.PreviousSurface ?? offsets, offsets, sample.Fraction);
                    }
                    else
                    {
                        surface.Constrain(positions);
                    }
                }
                return positions;
            }
        }
        springConstraint ??= new(springParents, geometry.SpringBones);
        return target.PoseSpringPresentationBones(springConstraint.Constrain(pose, springSpace), null);
    }

    private sealed class SpringTrack(FieldSpringBoneSimulation simulation)
    {
        internal FieldSpringBoneSimulation Simulation { get; } = simulation;
        internal Ff7ActorSpringSample Sample { get; set; }
        internal FieldSpringBoneSimulation.FieldSpringBonePose? Previous { get; set; }
        internal FieldSpringBoneSimulation.FieldSpringBonePose? Current { get; set; }
        internal Vector3[]? PreviousSurface { get; set; }
        internal Vector3[]? CurrentSurface { get; set; }
    }
}
