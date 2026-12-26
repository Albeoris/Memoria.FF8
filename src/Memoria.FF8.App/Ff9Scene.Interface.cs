using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private static readonly Color PanelColor = new(25, 32, 54);
    private static readonly Color EdgeColor = new(157, 175, 195);
    private static readonly Color Accent = new(255, 215, 136);

    private void DrawInterface(Ff9Session session, KeyboardInput keyboard, Rectangle bounds, bool paused, bool automatic)
    {
        float scale = Math.Min(bounds.Width / 320f, bounds.Height / 224f);
        float size = Math.Max(9, scale * 8);
        int margin = Math.Max(4, (int)(6 * scale));
        string confirm = keyboard.BindingHint(ControlAction.Confirm);
        string cancel = keyboard.BindingHint(ControlAction.Cancel);
        int bottom = bounds.Bottom - margin;
        if (session.Battle is { } battle)
        {
            DrawBattle(battle, bounds, size, margin, confirm, cancel);
        }
        else
        {
            if (session.State.Naming.HasValue)
            {
                bottom = DrawPanel($"Keep the default name    {confirm}", bounds, bottom, margin, size, Color.White);
            }

            foreach (DialogState dialog in session.State.Dialogs.Values)
            {
                string message = FormatMessage(session.Field.Messages[dialog.TextId], dialog, session.State.MessageValues);
                if (message.Length != 0)
                {
                    bottom = DrawPanel(message, bounds, bottom, margin, size, Color.White);
                }
            }

            if (movieError != null)
            {
                DrawPanel($"Movie unavailable. {movieError}\n{confirm}  Skip movie", bounds, bottom, margin, size, Accent);
            }
        }

        string? status = paused ? $"Paused    {keyboard.BindingHint(ControlAction.Pause)}  Resume" : notice ?? (automatic ? "AutoPlay" : null);
        if (!string.IsNullOrEmpty(status))
        {
            DrawPanel(status, bounds, bounds.Top + margin, margin, size * 0.84f, Accent, atTop: true);
        }
    }

    private int DrawPanel(string message, Rectangle bounds, int edge, int margin, float size, Color foreground, bool atTop = false)
    {
        int maximumWidth = Math.Max(1, bounds.Width - margin * 4);
        Vector2 measured = text.MeasureWrapped(message, size, maximumWidth);
        int width = Math.Min(bounds.Width, (int)MathF.Ceiling(measured.X) + 2 * margin);
        int available = atTop ? bounds.Bottom - edge : edge - bounds.Top;
        int height = Math.Min(available, (int)MathF.Ceiling(measured.Y) + 2 * margin);
        if (height <= 2 * margin || width <= 2 * margin)
        {
            return edge;
        }

        Rectangle panel = new(bounds.Center.X - width / 2, atTop ? edge : edge - height, width, height);
        Panel(panel, margin);
        Rectangle content = panel;
        content.Inflate(-margin, -margin);
        text.DrawWrappedClipped(batch, message, size, new Vector2(content.X, content.Y), maximumWidth, foreground, content);
        return atTop ? panel.Bottom + margin : panel.Top - margin;
    }

    private void Panel(Rectangle panel, int margin)
    {
        int border = Math.Max(1, margin / 8);
        Rectangle shadow = panel;
        shadow.Offset(border, border * 2);
        batch.Draw(pixel, shadow, Color.Black * 0.6f);
        batch.Draw(pixel, panel, EdgeColor);
        panel.Inflate(-border, -border);
        batch.Draw(pixel, panel, PanelColor);
    }

    private void DrawBattle(Ff9Battle battle, Rectangle bounds, float size, int margin, string confirm, string cancel)
    {
        batch.Draw(pixel, bounds, new Color(11, 16, 30));
        int gap = margin;
        int width = (bounds.Width - 3 * gap) / 2;
        int row = (int)Math.Ceiling(size * 2.5);
        if (width <= 2 * gap)
        {
            return;
        }

        for (int team = 0; team < 2; team++)
        {
            int left = gap + team * (width + gap);
            Rectangle panel = new(left, bounds.Center.Y - row * 3, width, row * 5 + gap);
            Panel(panel, margin);
            int x = left + gap;
            int y = panel.Top + gap;
            text.DrawLine(batch, team == 0 ? "Party" : "Opponents", size, new Vector2(x, y), EdgeColor);
            foreach (BattleUnit unit in battle.Units)
            {
                if (unit.IsPlayer != (team == 0) || unit.Hidden)
                {
                    continue;
                }

                y += row;
                bool selected = unit.IsPlayer ? battle.ReadySlot == unit.Slot : battle.SelectedTarget == unit.Slot;
                string prefix = selected ? "▶ " : "";
                string name = unit.IsPlayer ? $"Member {unit.Slot + 1}" : $"Enemy {unit.Slot - 3}";
                Color color = !unit.Alive ? Color.Gray : selected ? Accent : Color.White;
                text.DrawLineClipped(batch, $"{prefix}{name}   {unit.Hp}/{unit.MaxHp} HP", size * 0.85f, new Vector2(x, y), color, panel);
                int bar = width - 2 * gap;
                int fill = (int)(bar * Math.Clamp(unit.Atb / (float)unit.MaxAtb, 0, 1));
                Rectangle gauge = new(x, y + (int)(size * 1.4f), bar, Math.Max(1, gap / 3));
                batch.Draw(pixel, gauge, Color.Black);
                if (fill > 0)
                {
                    gauge.Width = fill;
                    batch.Draw(pixel, gauge, unit.CanAct ? Accent : Color.Gray);
                }
            }
        }

        if (battle.Message is { } message)
        {
            DrawPanel(Memoria.FF9.Formats.FieldMessages.PlainText(message), bounds, bounds.Bottom - gap, gap, size, Color.White);
        }
        else if (battle.ReadySlot.HasValue)
        {
            DrawPanel($"← →  Target      {confirm}  Attack      {cancel}  Defend", bounds, bounds.Bottom - gap, gap, size, Color.White);
        }
    }
}
