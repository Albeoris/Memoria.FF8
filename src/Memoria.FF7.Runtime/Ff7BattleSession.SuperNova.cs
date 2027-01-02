using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleSuperNovaCamera(Ff7BattleSummonCameraState Track, Ff7BattleParticlePoint Orbit = default);

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartSuperNova(Ff7BattleActionState action)
    {
        SetCameraActiveAction();
        if (state.Camera is { } camera)
        {
            state = state with { Camera = camera with { SuperNovaCamera = new(new()) } };
        }
        return StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleSuperNova(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask));
    }

    private void ApplySuperNovaCamera(Ff7BattlePrimaryState primary)
    {
        if (state.Camera is not { SuperNovaCamera: { } previous } camera)
        {
            return;
        }

        if (previous.Track.ProgramCounter == 0)
        {
            bool started = false;
            for (int i = 0; i < primary.Slots.Count; i++)
            {
                if (primary.Slots[i] is Ff7BattlePrimarySuperNovaController { Age: 1 })
                {
                    started = true;
                    break;
                }
            }
            if (!started)
            {
                return;
            }
        }
        Ff7BattleSummonCameraState next = AdvanceSuperNovaTrack(previous.Track);
        if (next.Retired)
        {
            state = state with { Camera = camera with { SuperNovaCamera = null } };
            return;
        }
        Ff7BattleParticlePoint orbit = previous.Orbit;
        if (next.Position.Motion == Ff7BattleSummonCameraMotion.Orbit && previous.Track.Position.Motion != Ff7BattleSummonCameraMotion.Orbit)
        {
            // Fragment sorting uses the focus endpoint computed when the orbit begins.
            Ff7BattleSummonCameraTrack focus = previous.Track.Focus;
            int steps = focus.Motion == Ff7BattleSummonCameraMotion.Linear ? focus.Remaining : 0;
            orbit = new((short)(focus.Point.X + steps * focus.Step.X), (short)(focus.Point.Y + steps * focus.Step.Y), (short)(focus.Point.Z + steps * focus.Step.Z));
        }
        Ff7BattleCameraView output = camera.Output with { Position = next.Position.Point, Focus = next.Focus.Point };
        state = state with { Camera = camera with { SuperNovaCamera = new(next, orbit), Output = output } };
    }

    private Ff7BattleSummonCameraState AdvanceSuperNovaTrack(Ff7BattleSummonCameraState track)
    {
        IReadOnlyList<short> script = animations?.ActorResources?.SuperNovaCamera?.Value ?? throw new InvalidOperationException("FFVII Super Nova requires its original camera script.");
        return Ff7BattleSummonCamera.Advance(track, script, new(0, animations.Placement.Angles));
    }

    private (Ff7BattleParticlePoint Orbit, Ff7BattleParticlePoint Focus) ReadSuperNovaProjection()
    {
        Ff7BattleSuperNovaCamera camera = state.Camera?.SuperNovaCamera ?? throw new InvalidOperationException("FFVII Super Nova requires its active projection.");
        // The script runs before the planet slots. Its output is committed with the other receipts.
        Ff7BattleCameraPoint focus = AdvanceSuperNovaTrack(camera.Track).Focus.Point;
        return (camera.Orbit, new(focus.X, (short)(focus.X >> 15), focus.Y));
    }
}
