using Memoria.FF7.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private Ff7SnowboardRuntime? snowboardOwner;
    private Ff7SnowboardPresentation? snowboardPresentation;
    private ushort snowboardHeld;
    private ushort snowboardPressed;

    internal object? SnowboardStatus => Session?.Snowboard is { } snowboard ? new { snowboard.Frame.Tick, Phase = snowboard.Frame.Phase.ToString(), snowboard.Frame.Course, snowboard.Frame.Segment, snowboard.Frame.Speed } : null;

    private void UpdateSnowboard(GameTime time)
    {
        Ff7Session session = Session!;
        Ff7SnowboardRuntime snowboard = session.Snowboard!;
        if (!ReferenceEquals(snowboardOwner, snowboard))
        {
            snowboardOwner = snowboard;
            snowboardHeld = 0;
            snowboardPressed = 0;
            tickRemainder = 0;
        }
        ushort input = ReadMinigameHeldInput();
        snowboardPressed |= (ushort)(input & ~snowboardHeld);
        snowboardHeld = input;
        AdvanceMinigameCallbacks(time, session, snowboard, static current => current.Snowboard, () => session.SetSnowboardInput(snowboardHeld, snowboardPressed), () => snowboardPressed = 0);
        if (session.Snowboard is null)
        {
            ReleaseSnowboardPresentation();
        }
    }

    private void RenderSnowboard(Ff7SnowboardRuntime snowboard, Rectangle bounds)
    {
        snowboardPresentation = Ff7SnowboardPresentation.ForAssets(snowboardPresentation, installation, snowboard.Resources, FieldAppearance);
        Memoria.FF8.Runtime.PixelBounds fit = Memoria.FF8.Runtime.ViewportLayout.Fit(4, 3, bounds.Width, bounds.Height);
        snowboardPresentation.Render(triangles, snowboard.Frame, fit.Width, fit.Height);
    }

    private void ReleaseSnowboardPresentation()
    {
        snowboardPresentation = null;
        snowboardOwner = null;
    }
}
