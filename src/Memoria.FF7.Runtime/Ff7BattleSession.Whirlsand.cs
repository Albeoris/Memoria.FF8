using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartWhirlsand(Ff7BattleActionState action)
    {
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleWhirlsand(EnsurePrimaryEffects(), action.Command.TargetMask, PrimaryContext());
        SetCameraActiveAction();
        if (state.Camera is { } camera)
        {
            state = state with { Camera = camera with { WhirlsandCamera = new() } };
        }
        return StartTargetEffect(action, primary);
    }

    private void ApplyWhirlsandCamera(Ff7BattlePrimaryState primary)
    {
        if (state.Camera is not { WhirlsandCamera: { } previous } camera)
        {
            return;
        }
        IReadOnlyList<short> script = animations?.ActorResources?.WhirlsandCamera?.Value ?? throw new InvalidOperationException("FFVII Whirlsand requires its original camera script.");
        Ff7BattleSummonCameraState next = Ff7BattleSummonCamera.Advance(previous, script, new(0, animations.Placement.Angles));
        if (primary.Slots.Any(slot => slot is Ff7BattlePrimaryWhirlsandCamera) == next.Retired)
        {
            throw new InvalidDataException("FFVII Whirlsand camera diverged from its primary callback.");
        }
        Ff7BattleCameraView output = camera.Output with
        {
            Position = Translate(next.Position, camera.Output.Position),
            Focus = Translate(next.Focus, camera.Output.Focus)
        };
        state = state with { Camera = camera with { Output = output, WhirlsandCamera = next.Retired ? null : next } };

        static Ff7BattleCameraPoint Translate(Ff7BattleSummonCameraTrack track, Ff7BattleCameraPoint previous)
        {
            return track.Motion == Ff7BattleSummonCameraMotion.Preserve ? previous : track.Point with { Z = (short)(track.Point.Z + Ff7BattleWhirlsandSurface.CenterZ) };
        }
    }
}
