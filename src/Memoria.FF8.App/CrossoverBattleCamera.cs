using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class CrossoverBattleCamera
{
    internal static SceneCameraPlacement? ForHost(NativeBattleCameraPose? pose, NativeBattleCameraProjection? projection, CrossoverGunbladeHostPlacement placement, bool nativeDrawArea = true)
    {
        if (pose is null || projection is not { View: { } view, FocalLength: ushort focal })
        {
            return null;
        }
        Matrix4x4 matrix = placement.Matrix;
        // The published view includes the native view-translation impulse after the eye/target track.
        var rotation = view.Rotation;
        Matrix4x4 viewMatrix = new(
            rotation[0] / 4096f, rotation[3] / 4096f, rotation[6] / 4096f, 0,
            rotation[1] / 4096f, rotation[4] / 4096f, rotation[7] / 4096f, 0,
            rotation[2] / 4096f, rotation[5] / 4096f, rotation[8] / 4096f, 0,
            view.X, view.Y, view.Z, 1);
        if (!Matrix4x4.Invert(viewMatrix, out Matrix4x4 inverseView))
        {
            throw new InvalidDataException("A native camera lease requires an invertible published view.");
        }
        Vector3 eye = Vector3.Transform(inverseView.Translation, matrix);
        Vector3 focus = eye + Vector3.TransformNormal(new Vector3(pose.Target.X - pose.Eye.X, pose.Target.Y - pose.Eye.Y, pose.Target.Z - pose.Eye.Z), matrix);
        Vector3 right = Direction(0);
        Vector3 up = -Direction(3);
        Vector3 forward = Direction(6);
        short centerY = nativeDrawArea ? (short)(CrossoverNativeSpriteRenderer.NativeDrawHeight / 2) : (short)120;
        return new(eye, focus) { Basis = new(eye, right, up, forward), FocalLength = focal, ScreenOffset = new(projection.OffsetX.GetValueOrDefault(160) - 160, projection.OffsetY.GetValueOrDefault(centerY) - centerY), NativeDrawArea = nativeDrawArea };

        // Keep the published fixed-point row lengths. Host camera-space units are uniformly scaled
        // from the native units, including depth, so the arena and native packets share this view.
        Vector3 Direction(int row) => Vector3.TransformNormal(new(rotation[row], rotation[row + 1], rotation[row + 2]), matrix) / (4096 * CrossoverGunbladeHostPlacement.OriginToHostScale);
    }

    internal static NativeBattleCameraPose? CaptureSummonPose(BattleNativeAction action, SceneCameraPlacement host, CrossoverGunbladeHostPlacement placement)
    {
        return IsSummon(action) ? CaptureHostPose(host, placement) : null;
    }

    internal static bool IsSummon(BattleNativeAction action)
    {
        // An Item keeps the host camera while its independent summon supplies contact and effect execution.
        return action.Command != 4 && action.ReadPresentationInvocation().Command is 38 or 244 or 245 or 254;
    }

    internal static NativeBattleCameraPose CaptureHostPose(SceneCameraPlacement host, CrossoverGunbladeHostPlacement placement)
    {
        if (!Matrix4x4.Invert(placement.Matrix, out Matrix4x4 inverse))
        {
            throw new InvalidDataException("A native camera lease requires an invertible caster placement.");
        }
        return new(Point(Vector3.Transform(host.Position, inverse)), Point(Vector3.Transform(host.Focus, inverse)), checked((short)(host.FocalLength ?? 512)), 0);
    }

    private static NativeBattleCameraPoint Point(Vector3 point) => new(Word(point.X), Word(point.Y), Word(point.Z));
    private static short Word(float value) => checked((short)NativePrecision53.RoundInteger(value));
}
