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

    private Matrix4x4[] ApplyFieldSprings(Ff7ActorVisual actor, Matrix4x4[] pose, Matrix4x4 modelToWorld, float deltaSeconds)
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
                    return pose;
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
                return pose;
            }
            if (sameActor && track!.Sample.Tick == sample.Tick && track.Current is { } current)
            {
                return track.Simulation.Pose(pose, springSpace, track.Previous ?? current, current, sample.Fraction);
            }
        }
        springConstraint ??= new(springParents, geometry.SpringBones);
        return springConstraint.Constrain(pose, springSpace);
    }

    private sealed class SpringTrack(FieldSpringBoneSimulation simulation)
    {
        internal FieldSpringBoneSimulation Simulation { get; } = simulation;
        internal Ff7ActorSpringSample Sample { get; set; }
        internal FieldSpringBoneSimulation.FieldSpringBonePose? Previous { get; set; }
        internal FieldSpringBoneSimulation.FieldSpringBonePose? Current { get; set; }
    }
}
