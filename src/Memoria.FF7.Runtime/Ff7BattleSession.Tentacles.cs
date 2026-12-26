using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartRisingTentacles(Ff7BattleActionState action)
    {
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleRisingTentacles(EnsurePrimaryEffects(), PrimaryContext());
        SetCameraActiveAction();
        if (state.Camera is { } camera)
        {
            state = state with { Camera = camera with { TentacleCamera = new() } };
        }
        return StartTargetEffect(action, primary);
    }

    private void ApplyTentacleCamera()
    {
        if (state.Camera is not { TentacleCamera: { } previous } camera)
        {
            return;
        }
        IReadOnlyList<short> script = animations?.ActorResources?.TentacleCamera?.Value ?? throw new InvalidOperationException("FFVII rising tentacles require the original camera script.");
        Ff7BattleSummonCameraState next = Ff7BattleSummonCamera.Advance(previous, script, new(0, animations.Placement.Angles));
        Ff7BattleCameraView output = camera.Output with { Position = next.Position.Point, Focus = next.Focus.Point };
        state = state with { Camera = camera with { Output = output, TentacleCamera = next.Retired ? null : next } };
    }

    private void ReadTentaclePose(int slot, Span<Matrix4x4> joints)
    {
        (int clip, int frame) = VisualPose(slot);
        Ff7BattlePlacement placement = PosedActorPlacement(slot);
        BattleActorPoseTransform? transform = LiveActorModelOutput(slot).PoseTransform;
        Matrix4x4 world = BattleRigidPose.WorldTransform(placement.Position, placement.Yaw * MathF.Tau / 4096, transform);
        animations!.WriteJointTransforms(ActorModel(slot), clip, frame, ReadLiveLimit(slot), world, joints, transform);
    }
}
