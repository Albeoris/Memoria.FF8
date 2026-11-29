using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private WorldState StepFootType2Cactuar(WorldState state, ref NativeWorldSalaryState salary)
    {
        NativeFootWorldRuntimeState foot = state.NativeFootRuntime!;
        NativeNormalFootObjectProcess objects = foot.NormalObjects!;
        NativeCactuarWorldState? cactuar = objects.Cactuar;
        if (cactuar is null || NativeWorldEntryControl.DelayAfterCallback(state.Frame, 0) > 0)
        {
            return state;
        }
        NativeGardenWorldObject body = objects.CactuarBody!;
        NativeWorldForestState forest = foot.Forest!;
        NativeWorldPathProjectionCertificate projection = NativeWorldPathProjectionCertificate.CreateFoot(objects.Camera);
        if (cactuar.CanContact && TryPrepareCactuarContact(state, projection, body.Position, ref salary))
        {
            return state;
        }
        (cactuar, forest, NativeWorldPathPosition? spawn) = AdvanceCactuar(cactuar, forest, body.Position, objects.CactuarLoadPosition, foot.GroundCache);
        if (spawn is { } placement)
        {
            body = body with { Position = placement, RotationX = 0, RotationY = 0, RotationZ = 0 };
        }
        return state with { NativeFootRuntime = foot with { Forest = forest, NormalObjects = objects with { Cactuar = cactuar, CactuarBody = body } } };
    }

    private NativeWorldFootAnimationResult StepFootAnimationDraw(WorldState before, NativeFootWorldRuntimeState foot, int bodyYaw, int cameraYaw, int targetX, int targetZ, int targetHeight, bool moving, int? forcedAnimation)
    {
        NativeWorldForestState forest = foot.Forest!;
        if (before.GroundType <= 5)
        {
            return new(before.AnimationId, checked((ushort)before.AnimationCounter), before.AnimationCounter, forest);
        }
        WorldState cameraState = before with { BodyYaw = bodyYaw, CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot };
        NativeWorldPathProjectionCertificate projection = NativeWorldPathProjectionCertificate.CreateFoot(NativeWorldFootCameraState.Create(cameraState));
        NativeWorldPathNodeProjection draw = projection.ProjectNode(new(before.X, before.NativeHeight, -before.Z)) ?? throw new NotSupportedException(projection.UnsupportedReason);
        if (!draw.Visible)
        {
            return new(before.AnimationId, checked((ushort)before.AnimationCounter), before.AnimationCounter, forest);
        }
        int loadedLength = assets.GetFootModel(foot.EntityType).Animations[before.AnimationId].Frames.Count * 16;
        return NativeWorldFootAnimation.Step(foot.EntityType, before.AnimationId, checked((ushort)before.AnimationCounter), loadedLength, moving, foot.EntityType == 2 ? foot.NormalObjects!.ForcedAnimationC76628 : forcedAnimation, forest, assets.ForestTables.Random);
    }
}
