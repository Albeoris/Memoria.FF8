using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartStigma(Ff7BattleActionState action)
    {
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleStigma(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask, PrimaryContext());
        SetCameraActiveAction();
        state = state with { PrimaryEffects = primary };
        if (state.Camera is { } camera)
        {
            state = state with { Camera = camera with { StigmaCamera = new() } };
        }
        return action with { PrimaryEffectStarted = true, PrimaryCallbacksRunning = true };
    }

    private void ApplyStigmaCamera(Ff7BattlePrimaryState primary)
    {
        if (state.Camera is not { StigmaCamera: { } previous } camera)
        {
            return;
        }
        IReadOnlyList<short> script = animations?.ActorResources?.StigmaCamera?.Value ?? throw new InvalidOperationException("FFVII Stigma requires its original camera script.");
        Ff7BattleSummonCameraState next = Ff7BattleSummonCamera.Advance(previous, script, new(0, animations.Placement.Angles));
        int shake = 0;
        bool controllerRunning = false;
        bool trackRunning = false;
        for (int i = 0; i < primary.Slots.Count; i++)
        {
            switch (primary.Slots[i])
            {
                case Ff7BattlePrimaryStigmaController:
                    controllerRunning = true;
                    break;
                case Ff7BattlePrimaryStigmaCamera track:
                    trackRunning = true;
                    int age = track.Age - 1;
                    if (age < 70)
                    {
                        shake = -(age + 1) / 2 + (age & 1) * (age + 1);
                    }
                    break;
            }
        }
        if (trackRunning == next.Retired)
        {
            throw new InvalidDataException("FFVII Stigma camera diverged from its primary callback.");
        }
        Ff7BattleCameraPoint eye = next.Position.Point;
        Ff7BattleCameraPoint focus = next.Focus.Point;
        Ff7BattleCameraView output = camera.Output with
        {
            Position = eye with { Y = (short)(eye.Y + shake) },
            Focus = focus with { Y = (short)(focus.Y + shake) }
        };
        state = state with
        {
            Camera = camera with
            {
                Output = output,
                StigmaCamera = next.Retired ? null : next,
                Scripts = controllerRunning || camera.Scripts.ActiveAction == 0 ? camera.Scripts : camera.Scripts with { ActiveAction = 0 }
            }
        };
    }
}
