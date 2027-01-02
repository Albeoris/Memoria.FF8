using Memoria.FF7.Runtime;
using Memoria.FF7.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private Ff7ChocoboRuntime? chocoboOwner;
    private Ff7ChocoboPresentation? chocoboPresentation;
    private Ff7ChocoboHud? chocoboHud;
    private Ff7ChocoboPresentationResources? chocoboVisualSource;
    private readonly CommittedPresentationHistory<(Ff7ChocoboRuntime Owner, long Tick), Ff7ChocoboFrame> chocoboHistory = new(
        (first, second) => ReferenceEquals(first.Owner, second.Owner) && first.Tick == second.Tick,
        (first, second) => ReferenceEquals(first.Owner, second.Owner) && second.Tick == first.Tick + 1,
        (first, second) => first.Phase == Ff7ChocoboPhase.Racing && second.Phase == Ff7ChocoboPhase.Racing && first.Countdown > 1 && first.Camera.TargetRacer == second.Camera.TargetRacer && first.Camera.FinishOrbit == second.Camera.FinishOrbit);

    private void UpdateChocobo(GameTime time)
    {
        Ff7Session session = Session!;
        Ff7ChocoboRuntime race = session.ChocoboRace!;
        if (!ReferenceEquals(chocoboOwner, race))
        {
            chocoboOwner = race;
            tickRemainder = 0;
        }
        ushort input = ReadMinigameHeldInput();
        AdvanceMinigameCallbacks(time, session, race, static current => current.ChocoboRace, () => session.SetChocoboInput(input));
    }

    private void RenderChocobo(Ff7ChocoboRuntime race, Rectangle bounds)
    {
        Ff7ChocoboPresentationResources resources = Session?.ActiveChocoboResources ?? throw new InvalidOperationException("FFVII Chocobo presentation requires the active race resources.");
        if (!ReferenceEquals(chocoboVisualSource, resources))
        {
            ReleaseChocoboVisuals();
            chocoboPresentation = new(resources);
            chocoboHud = new(resources);
            chocoboVisualSource = resources;
        }
        float fraction = PresentationFraction(PresentationPreferences.FieldFps);
        var (previous, _) = chocoboHistory.Sample((race, race.Tick), fraction, () => race.Frame, frame => frame.Tick == race.Tick);
        chocoboPresentation!.Render(triangles, race, bounds.Width, bounds.Height, FieldAppearance, chocoboHud, previous, fraction);
    }

    private void ReleaseChocoboVisuals()
    {
        chocoboPresentation?.ReleaseCourse();
        chocoboPresentation = null;
        chocoboHud = null;
        chocoboVisualSource = null;
    }
}
