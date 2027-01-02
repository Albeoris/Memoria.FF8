using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartCatastrophe(Ff7BattleActionState action)
    {
        int source = action.Command.ActorSlot;
        ushort targets = action.Command.TargetMask;
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleCatastrophe(EnsurePrimaryEffects(), source, targets, OrderedReactionTargets(action), TargetMaskCenter(targets), VisualPlacement(source).Position);
        SetCameraActiveAction();
        if (state.Camera is { } camera)
        {
            state = state with { Camera = camera with { CatastropheCamera = new() } };
        }
        return StartTargetEffect(action, primary);
    }

    private bool IsCatastrophePosePaused(int source)
    {
        return state.PrimaryEffects is { } primary && CatastropheController(primary) is { Age: >= 132 and <= 196 } controller && controller.Source == source;
    }

    private static Ff7BattlePrimaryCatastropheController? CatastropheController(Ff7BattlePrimaryState primary)
    {
        for (int i = 0; i < primary.Slots.Count; i++)
        {
            if (primary.Slots[i] is Ff7BattlePrimaryCatastropheController controller)
            {
                return controller;
            }
        }
        return null;
    }

    private void ApplyCatastropheCamera(Ff7BattlePrimaryState primary)
    {
        if (state.Camera is not { CatastropheCamera: { } previous } camera)
        {
            return;
        }
        if (previous.Retired)
        {
            if (!primary.HasCallbacks)
            {
                state = state with { Camera = camera with { CatastropheCamera = null, Scripts = camera.Scripts with { ActiveAction = 0 } } };
            }
            return;
        }
        Ff7BattlePrimaryCatastropheController controller = CatastropheController(primary) ?? throw new InvalidDataException("FFVII Catastrophe lost its camera anchor.");
        IReadOnlyList<short> script = animations?.ActorResources?.CatastropheCamera?.Value ?? throw new InvalidOperationException("FFVII Catastrophe requires its original camera script.");
        Ff7BattleSummonCameraState next = Ff7BattleSummonCamera.Advance(previous, script, new(0x8D, animations.Placement.Angles));
        if (next.Retired != (controller.Age == 218))
        {
            throw new InvalidDataException("FFVII Catastrophe camera diverged from its primary callback.");
        }
        Ff7BattleCameraPoint root = CameraPoint(VisualPlacement(controller.Source).Position);
        Ff7BattleCameraView output = camera.Output with { Position = Translate(next.Position), Focus = Translate(next.Focus) };
        state = state with { Camera = camera with { Output = output, CatastropheCamera = next } };

        Ff7BattleCameraPoint Translate(Ff7BattleSummonCameraTrack track)
        {
            Ff7BattleCameraPoint origin = track.Actor < 0 ? new(0, 0, controller.CenterZ) : root;
            int sign = controller.Reverse ? -1 : 1;
            return new((short)(origin.X + sign * track.Point.X), (short)(origin.Y + track.Point.Y), (short)(origin.Z + sign * track.Point.Z));
        }
    }
}
