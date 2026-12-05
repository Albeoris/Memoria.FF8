using System.Collections.Immutable;
using Memoria.FF7.Formats;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Samples two completed native render endpoints owned by one live guest summon.</summary>
internal sealed class CrossoverGuardianMotionTimeline
{
    private Endpoint? earlier;
    private Endpoint? latest;

    internal bool HasInterval => earlier is not null;

    internal void Reset()
    {
        latest?.Renderer.ClearGuardianMotion();
        earlier = null;
        latest = null;
    }

    internal (CrossoverNativeEffectVisual Visual, SceneCameraPlacement Camera, long Callback, float Alpha)? Sample(CrossoverGuestFireHostState summon, CrossoverNativeEffectVisual visual, IReadOnlySet<NativeBattleArenaPrimitiveId> suppressedArena, double hostRemainder)
    {
        if (summon.Presentation is not { InitialHostCamera: not null, Effect: { Invoked: true } owner, RenderCamera: { } camera, RenderProjection: { View: not null, FocalLength: > 0, OffsetX: not null, OffsetY: not null } projection, Action: { } action })
        {
            Reset();
            return null;
        }
        long callback = owner.Graphics.Callback;
        if (latest is null || !ReferenceEquals(latest.Owner, owner) || latest.Callback != callback)
        {
            var prepared = visual.Renderer.PrepareGuardianMotion(visual, callback, action.MagicId, camera, projection);
            Endpoint current = new(owner, callback, visual.Renderer, prepared, summon.RenderCameraBanks, summon.RenderCameraTrack, summon.Placement, visual.HideArena, visual.StageColor, suppressedArena, summon.Presentation.SuppressedForeignSlots);
            earlier = latest is { } preceding && CanFollow(preceding, current) ? preceding : null;
            if (earlier is null)
            {
                latest?.Renderer.ClearGuardianMotion();
            }
            latest = current;
        }
        if (earlier?.Prepared is not { } before || latest?.Prepared is not { } after)
        {
            return null;
        }
        float alpha = Fraction(summon.Subticks, summon.HalfSubtick, hostRemainder);
        if (alpha >= 1)
        {
            return null;
        }
        bool fixedCamera = before.PilotCamera == after.PilotCamera;
        NativeBattleCameraPose sampledCamera = fixedCamera ? after.PilotCamera! : NativeBattlePilotVisualGeometry.SampleCamera(before.PilotCamera!, after.PilotCamera!, alpha);
        NativeBattleCameraProjection sampledProjection = fixedCamera ? after.PilotProjection! : NativeBattlePilotVisualGeometry.SampleProjection(before.PilotProjection!, after.PilotProjection!, before.PilotCamera!, after.PilotCamera!, alpha);
        if (!NativeBattlePilotVisualGeometry.CanCaptureWorld(sampledProjection) || CrossoverBattleCamera.ForHost(sampledCamera, sampledProjection, summon.Placement) is not { } hostCamera)
        {
            return null;
        }
        CrossoverNativeEffectVisual? sampled = visual.Renderer.BindGuardianMotion(visual, before, after, sampledProjection, alpha);
        return sampled is null ? null : (sampled, hostCamera, callback, alpha);
    }

    internal static float Fraction(long subticks, bool halfSubtick, double hostRemainder)
    {
        double nativeFraction = (subticks + (halfSubtick ? 0.5 : 0)) / TimeSpan.TicksPerSecond;
        return (float)Math.Clamp(nativeFraction + hostRemainder * BattlePresentationTiming.CallbacksPerSecond, 0, 1);
    }

    private static bool CanFollow(Endpoint earlier, Endpoint later)
    {
        return ReferenceEquals(earlier.Owner, later.Owner) && ReferenceEquals(earlier.Renderer, later.Renderer) && later.Callback == earlier.Callback + 1
            && earlier.Placement == later.Placement && earlier.HideArena == later.HideArena && earlier.StageColor == later.StageColor
            && earlier.SuppressedArena.SetEquals(later.SuppressedArena) && earlier.SuppressedActors.AsSpan().SequenceEqual(later.SuppressedActors.AsSpan())
            && earlier.Prepared is { PilotCamera: { } before, PilotProjection: { } beforeProjection } first && later.Prepared is { PilotCamera: { } after, PilotProjection: { } afterProjection } second
            && first.PilotEffect == second.PilotEffect
            && CanSampleCamera(before, beforeProjection, earlier.CameraBanks, after, afterProjection, later.CameraBanks, earlier.CameraTrack, later.CameraTrack)
            && later.Renderer.CanSampleGuardianMotion(first, second);
    }

    internal static bool CanSampleCamera(NativeBattleCameraPose before, NativeBattleCameraProjection beforeProjection, NativeBattleGuardianCameraProcess? beforeBanks, NativeBattleCameraPose after, NativeBattleCameraProjection afterProjection, NativeBattleGuardianCameraProcess? afterBanks, NativeBattleCameraState? beforeTrack = null, NativeBattleCameraState? afterTrack = null)
    {
        if (beforeProjection.OffsetX != afterProjection.OffsetX || beforeProjection.OffsetY != afterProjection.OffsetY)
        {
            return false;
        }
        if (before == after)
        {
            NativeBattleActionMatrix first = beforeProjection.View!;
            NativeBattleActionMatrix second = afterProjection.View!;
            return beforeProjection.FocalLength == afterProjection.FocalLength && first.X == second.X && first.Y == second.Y && first.Z == second.Z && first.Scale == second.Scale && first.Rotation.AsSpan().SequenceEqual(second.Rotation.AsSpan());
        }
        if (ContinuesCameraTrack(beforeTrack, afterTrack, before, after) && beforeProjection.FocalLength == before.FocalLength && afterProjection.FocalLength == after.FocalLength)
        {
            return true;
        }
        // A 63E9C0 segment loads arbitrary discontinuous coordinates when its countdown expires. A camera
        // move is continuous only while both banks are updating the same timed command with their prior pose.
        return beforeProjection.FocalLength == afterProjection.FocalLength && beforeBanks is not null && afterBanks is { PreviousPose: { } previous } && previous == before && beforeBanks.Sign == afterBanks.Sign
            && Continues(beforeBanks.Eye, afterBanks.Eye) && Continues(beforeBanks.Target, afterBanks.Target);

        static bool Continues(NativeBattleGuardianCameraBank first, NativeBattleGuardianCameraBank second)
        {
            if (first.Opcode != second.Opcode || first.Remaining == 0 || second.Remaining != first.Remaining - 1 || first.Step != second.Step || first.Curve != second.Curve || first.Delta != second.Delta || first.ControlPoints != second.ControlPoints)
            {
                return false;
            }
            return first.Opcode switch
            {
                0 or 9 => first.Current == second.Current && first.Origin == second.Origin && first.Accumulator == second.Accumulator,
                2 => Add(first.Current, first.Delta) == second.Current && first.Origin == second.Origin,
                3 or 4 => first.Origin == second.Origin && unchecked(first.Accumulator + first.Step) == second.Accumulator,
                5 => Add(first.Origin, first.Delta) == second.Origin && unchecked(first.Accumulator + first.Step) == second.Accumulator,
                _ => false
            };

            static NativeBattleVector Add(NativeBattleVector first, NativeBattleVector second)
            {
                return new(unchecked((short)(first.X + second.X)), unchecked((short)(first.Y + second.Y)), unchecked((short)(first.Z + second.Z)));
            }
        }
    }

    private static bool ContinuesCameraTrack(NativeBattleCameraState? earlier, NativeBattleCameraState? later, NativeBattleCameraPose before, NativeBattleCameraPose after)
    {
        // 5035E0 publishes one sixteen-subtick step within the same parsed segment. A segment load or a
        // change to the selected, captured or blended camera owner can publish an instantaneous cut.
        if (earlier is not { SelectedSlot: int slot, BlendProgress: 0, Order.Length: 1 } || later is not { SelectedSlot: int nextSlot, BlendProgress: 0, Order.Length: 1 }
            || slot != nextSlot || earlier.Order[0] != slot || later.Order[0] != slot || earlier.Mask != later.Mask || earlier.Mode != later.Mode
            || earlier.ForceCamera != later.ForceCamera || earlier.PoseCaptureCount != later.PoseCaptureCount || earlier.CapturedPose != later.CapturedPose
            || earlier.Tasks[slot] is not { Pose: { } firstPose } first || later.Tasks[slot] is not { Pose: { } nextPose } second)
        {
            return false;
        }
        return ReferenceEquals(first.Bank, second.Bank) && first.Channel == second.Channel && first.ProgramOffset == second.ProgramOffset && first.Duration == second.Duration
            && first.Elapsed < first.Duration && second.Elapsed == first.Elapsed + 16 && firstPose.Knots == nextPose.Knots && firstPose.Knots.Length >= 2
            && firstPose.Knots.All(knot => knot.EyeReference is 0xF1 or 0xFB && knot.TargetReference is 0xF1 or 0xFB)
            && before.Eye == firstPose.Eye && before.Target == firstPose.Target && after.Eye == nextPose.Eye && after.Target == nextPose.Target;
    }

    private sealed record Endpoint(NativeBattleEffectPresentation Owner, long Callback, CrossoverNativeSpriteRenderer Renderer, NativeBattlePreparedPresentation? Prepared, NativeBattleGuardianCameraProcess? CameraBanks, NativeBattleCameraState? CameraTrack, CrossoverGunbladeHostPlacement Placement, bool HideArena, CrossoverNativeStageColor? StageColor, IReadOnlySet<NativeBattleArenaPrimitiveId> SuppressedArena, ImmutableArray<int> SuppressedActors);
}
