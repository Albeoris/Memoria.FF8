using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleFinalDissolveCamera(Ff7BattleSummonCameraState Script, Ff7BattleBraverPoint Origin);

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartFinalDissolve(Ff7BattleActionState action)
    {
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleFinalDissolve(EnsurePrimaryEffects(), PrimaryContext());
        SetCameraActiveAction();
        if (state.Camera is { } camera)
        {
            Ff7BattleBraverPoint origin = primary.Slots.OfType<Ff7BattlePrimaryFinalDissolveController>().Single().Origin;
            state = state with { Camera = camera with { FinalDissolveCamera = new(new(), origin) } };
        }
        return StartTargetEffect(action, primary);
    }

    private void ApplyFinalDissolveCamera()
    {
        if (state.Camera is not { FinalDissolveCamera: { } previous } camera)
        {
            return;
        }
        IReadOnlyList<short> script = animations?.ActorResources?.FinalDissolveCamera?.Value ?? throw new InvalidOperationException("FFVII final dissolve requires the original camera script.");
        Ff7BattleSummonCameraState next = Ff7BattleSummonCamera.Advance(previous.Script, script, new(0, animations.Placement.Angles));
        Ff7BattleCameraView output = camera.Output with { Position = Translate(next.Position.Point), Focus = Translate(next.Focus.Point) };
        state = state with { Camera = camera with { Output = output, FinalDissolveCamera = next.Retired ? null : previous with { Script = next } } };

        Ff7BattleCameraPoint Translate(Ff7BattleCameraPoint point)
        {
            return new((short)(point.X + previous.Origin.X), (short)(point.Y + previous.Origin.Y), (short)(point.Z + previous.Origin.Z));
        }
    }
}
