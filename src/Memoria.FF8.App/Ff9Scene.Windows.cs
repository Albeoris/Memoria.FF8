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

    private void DrawBoosters(Ff9Session session, KeyboardInput keyboard, Rectangle bounds, bool paused)
    {
        HudViewport view = new(bounds);
        PartyConfiguration settings = session.Configuration;
        int visible = 0;
        float center = paused && session.Progress.MasterAbilities ? 2f : 1.5f;
        Draw("icon_ff", "R1", FastForward);
        Draw("icon_battle", "L1", settings.BattleAssistance);
        Draw("icon_9999", "L2", settings.Attack9999);
        Draw("icon_encounter", "R2", settings.NoRandomEncounters);
        Draw("icon_masterskill", null, session.Progress.MasterAbilities);

        void Draw(string sprite, string? binding, bool active)
        {
            if (!active && (!paused || binding == null))
            {
                return;
            }
            int height = Math.Max(1, (int)MathF.Round((paused ? 86 : 56) * view.Scale));
            int width = IconSheet().WidthForHeight(sprite, height);
            int x = paused ? bounds.Center.X + (int)MathF.Round((visible - center) * 208 * view.Scale) : bounds.Right - height * (visible + 1);
            int y = paused ? bounds.Center.Y + height : bounds.Top + height / 2;
            IconSheet().Draw(batch, sprite, new Rectangle(x - width / 2, y, width, height), tint: active ? Color.White : Color.White * 0.4f);
            if (paused && binding != null)
            {
                HudBox label = new(new System.Numerics.Vector2((visible - center) * 208, -224), new System.Numerics.Vector2(204, 74));
                DrawPartyMessage(view, session.Progress, keyboard, label, 36, $"[CENT][DBTN={binding}]");
            }
            visible++;
        }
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
