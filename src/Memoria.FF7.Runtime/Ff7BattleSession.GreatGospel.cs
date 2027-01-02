using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartGreatGospel(Ff7BattleActionState action)
    {
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleGreatGospel(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask, PrimaryContext());
        SetCameraActiveAction();
        if (state.Camera is { } camera)
        {
            state = state with { Camera = camera with { GreatGospelCamera = new() } };
        }
        return StartTargetEffect(action, primary);
    }

    private void ApplyGreatGospelCamera(Ff7BattlePrimaryState primary)
    {
        if (state.Camera is not { GreatGospelCamera: { } previous } camera)
        {
            return;
        }
        Ff7BattlePrimaryGreatGospelController? controller = null;
        for (int i = 0; i < primary.Slots.Count; i++)
        {
            if (primary.Slots[i] is Ff7BattlePrimaryGreatGospelController active)
            {
                controller = active;
                break;
            }
        }
        if (controller is null || animations is null)
        {
            throw new InvalidOperationException("FFVII Great Gospel requires an active primary controller and actor resources.");
        }
        IReadOnlyList<short> script = (controller.Alternate ? animations.ActorResources?.GreatGospelAlternateCamera : animations.ActorResources?.GreatGospelCamera)?.Value ?? throw new InvalidOperationException("FFVII Great Gospel requires the original camera track.");
        Ff7BattleSummonCameraState next = Ff7BattleSummonCamera.Advance(previous, script, new(0, animations.Placement.Angles));
        Ff7BattleCameraView output = camera.Output with { Position = Transform(next.Position.Point), Focus = Transform(next.Focus.Point) };
        state = state with { Camera = camera with { Output = output, GreatGospelCamera = next.Retired ? null : next } };

        Ff7BattleCameraPoint Transform(Ff7BattleCameraPoint point)
        {
            Ff7BattleParticlePoint world = controller.Space.Transform(point.X, point.Y, point.Z);
            return new(world.X, world.Y, world.Z);
        }
    }
}
