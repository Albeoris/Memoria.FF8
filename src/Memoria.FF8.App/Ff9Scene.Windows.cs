using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private float interfaceScale;

    private static Color SurfaceColor(HudSurface surface)
    {
        var color = surface.Color;
        return new Color(color.X, color.Y, color.Z) * color.W;
    }

    private void DrawBackdrop(Rectangle bounds, string container)
    {
        MenuBackdrop backdrop = resources.ReadMenuBackdrop(container);
        general.DrawTiled(batch, backdrop.Pattern.Image.Sprite, bounds, interfaceScale, SurfaceColor(backdrop.Pattern));
        windows.Draw(batch, backdrop.Gradient.Image.Sprite, bounds, tint: SurfaceColor(backdrop.Gradient));
    }

    private void Panel(Rectangle panel)
    {
        WindowHud skin = resources.Windows;
        Rectangle shadow = panel;
        var offset = skin.Shadow.Image.Bounds.Center * interfaceScale;
        shadow.Offset((int)MathF.Round(offset.X), -(int)MathF.Round(offset.Y));
        windows.DrawTiled(batch, skin.Shadow.Image.Sprite, shadow, interfaceScale, SurfaceColor(skin.Shadow));
        windows.DrawTiled(batch, skin.Body, panel, interfaceScale);
        windows.DrawSliced(batch, skin.Border, panel, interfaceScale);
    }

    private void Highlight(Rectangle row)
    {
        windows.Draw(batch, resources.Windows.Highlight, row);
    }

    private void DrawPause(Rectangle bounds)
    {
        PauseHud pause = resources.Pause;
        general.Draw(batch, pause.Dim.Image.Sprite, bounds, tint: SurfaceColor(pause.Dim));
        general.DrawPadded(batch, pause.Label.Sprite, new HudViewport(bounds).Area(pause.Label.Bounds));
    }

    private void DrawTimer(GameProgress progress, Rectangle bounds)
    {
        TimerHud timer = resources.Timer;
        HudViewport viewport = new(bounds);
        windows.Draw(batch, timer.Background.Sprite, viewport.Area(timer.Background.Bounds));
        if (!progress.TimerRunning && progress.PlayTicks % Ff9Session.FieldTicksPerSecond <= Ff9Session.FieldTicksPerSecond / 2)
        {
            return;
        }
        float opacity = progress.TimerRunning ? 1 : 0.5f;
        int seconds = progress.DisplayedTimerSeconds;
        int value = seconds / 60 % 100 * 100 + seconds % 60;
        general.DrawPadded(batch, timer.Colon.Sprite, viewport.Area(timer.Colon.Bounds), opacity);
        for (int index = 0; index < timer.Digits.Length; index++)
        {
            if (index != 3 || value > 0)
            {
                general.DrawPadded(batch, $"counter_{value % 10}", viewport.Area(timer.Digits[index].Bounds), opacity);
            }
            value /= 10;
        }
    }
}
