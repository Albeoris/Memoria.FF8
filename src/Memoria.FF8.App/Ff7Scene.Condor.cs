using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private Ff7CondorRuntime? condorOwner;
    private Ff7CondorPresentation? condorPresentation;
    private ushort condorHeld;
    private ushort condorPressed;

    internal static bool CondorHandlesPause(Ff7CondorFrame? frame) => frame is { Phase: Ff7CondorPhase.Combat, Menu: Ff7CondorMenu.None or Ff7CondorMenu.Pause };

    internal static ushort CondorInput(KeyboardInput input, InputFrame actions)
    {
        // Field movement adds a walk bit for a partial stick tilt. In Condor that bit would cancel an order.
        ushort held = Ff7ControlButtons.FromShared(input.HeldControlButtons);
        held |= actions.Horizontal < 0 ? (ushort)0x8000 : actions.Horizontal > 0 ? (ushort)0x2000 : (ushort)0;
        held |= actions.Vertical < 0 ? (ushort)0x1000 : actions.Vertical > 0 ? (ushort)0x4000 : (ushort)0;
        if (actions.Confirm)
        {
            held |= 0x20;
        }
        if (actions.Cancel)
        {
            held |= 0x40;
        }
        return held;
    }

    private void UpdateCondor(GameTime time)
    {
        Ff7Session session = Session!;
        Ff7CondorRuntime condor = session.Condor!;
        if (!ReferenceEquals(condorOwner, condor))
        {
            condorOwner = condor;
            condorHeld = 0;
            condorPressed = 0;
            tickRemainder = 0;
        }
        ushort input = CondorInput(sharedInput, semanticInput);
        condorPressed |= (ushort)(input & ~condorHeld);
        condorHeld = input;
        AdvanceMinigameCallbacks(time, session, condor, static current => current.Condor, () => session.SetCondorInput(condorHeld, condorPressed), () => condorPressed = 0, ensureMixedBattle: true);
        if (session.Condor is null)
        {
            ReleaseCondorPresentation();
        }
    }

    private void RenderCondor(Rectangle bounds)
    {
        Ff7CondorRuntime condor = Session!.Condor!;
        if (!ReferenceEquals(condorPresentation?.Resources, condor.Resources))
        {
            condorPresentation = new(MenuResources, condor.Resources);
        }
        PixelBounds fit = ViewportLayout.Fit(4, 3, bounds.Width, bounds.Height);
        condorPresentation.Render(triangles, condor.Frame, fit.Width, fit.Height);
    }

    private void ReleaseCondorPresentation()
    {
        condorOwner = null;
        condorPresentation = null;
    }
}
