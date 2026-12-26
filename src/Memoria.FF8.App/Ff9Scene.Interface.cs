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
        if (combat.Opening || bounds.Width <= margin * 4)
        {
            return;
        }

        int gap = margin;
        int row = (int)Math.Ceiling(size * 1.45f);
        int width = (bounds.Width - 3 * margin) / 2;
        int bottom = bounds.Bottom - gap;
        int panelHeight = row * battle.Units.Count(unit => unit.IsPlayer) + margin;
        Rectangle panel = new(bounds.Right - gap - width, bottom - panelHeight, width, panelHeight);
        Panel(panel, margin);
        int x = panel.Left + gap;
        int y = panel.Top + gap / 2;
        foreach (BattleUnit unit in battle.Units)
        {
            if (unit.Member == null || !unit.Active || unit.Hidden)
            {
                continue;
            }
            bool selected = battle.ReadySlot == unit.Slot;
            string prefix = selected ? "▶ " : "";
            string name = resources.Catalog.CharacterNames[unit.Member.MenuType];
            Color color = !unit.Alive ? Color.Gray : selected ? Accent : Color.White;
            text.DrawLineClipped(batch, $"{prefix}{name}", size * 0.83f, new Vector2(x, y), color, panel);
            text.DrawLineClipped(batch, $"{unit.Hp}/{unit.MaxHp} HP", size * 0.83f, new Vector2(x + width * 0.36f, y), color, panel);
            text.DrawLineClipped(batch, $"{unit.Mp} MP", size * 0.83f, new Vector2(x + width * 0.73f, y), color, panel);
            int bar = width - 2 * gap;
            int fill = (int)(bar * Math.Clamp(unit.Atb / (float)unit.MaxAtb, 0, 1));
            Rectangle gauge = new(x, y + row - gap / 2, bar, Math.Max(1, gap / 4));
            batch.Draw(pixel, gauge, Color.Black);
            if (fill > 0)
            {
                gauge.Width = fill;
                batch.Draw(pixel, gauge, unit.CanAct ? Accent : Color.Gray);
            }
            y += row;
        }

        if ((battle.Message ?? battle.BattleMessage) is { } message)
        {
            DrawPanel(Memoria.FF9.Formats.FieldMessages.PlainText(message), bounds, bounds.Top + gap, gap, size, Color.White, atTop: true);
        }
        else if (battle.ReadySlot.HasValue)
        {
            string target = "";
            if (battle.SelectedTarget >= 4)
            {
                int index = battle.Resources.Scene.Patterns[battle.PatternIndex].Spawns[battle.SelectedTarget - 4].MonsterIndex;
                if (battle.Resources.Messages.TryGetValue(index, out string? title))
                {
                    target = Memoria.FF9.Formats.FieldMessages.PlainText(title);
                }
            }
            string prompt = $"←  {target}  →\n{confirm}  {battle.SelectedAction}     {cancel}  Defend\n↑  Spell     ↓  Item";
            DrawPanel(prompt, new Rectangle(bounds.Left, bounds.Top, width + gap * 2, bounds.Height), bottom, gap, size * 0.83f, Color.White);
        }
    }
}
