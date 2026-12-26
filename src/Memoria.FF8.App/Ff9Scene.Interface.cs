using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private static readonly Color Accent = new(255, 215, 136);

    private void DrawInterface(Ff9Session session, KeyboardInput keyboard, Rectangle bounds, bool paused, bool automatic)
    {
        float scale = Math.Min(bounds.Width / 320f, bounds.Height / 224f);
        float size = Math.Max(9, scale * 8);
        int margin = Math.Max(4, (int)(6 * scale));
        string confirm = keyboard.BindingHint(ControlAction.Confirm);
        string cancel = keyboard.BindingHint(ControlAction.Cancel);
        if (session.GameOver)
        {
            DrawPanel("Game Over", bounds, bounds.Center.Y + margin * 2, margin, size * 1.5f, Color.White);
            return;
        }
        int bottom = bounds.Bottom - margin;
        if (session.Battle is { } battle)
        {
            DrawBattle(battle, bounds, size, margin, confirm, cancel);
        }
        else if (session.State.Shop is { } shop)
        {
            DrawShop(shop, session.Progress, bounds, size, margin, confirm, cancel);
        }
        else
        {
            if (session.State.Movie is not { Playing: true, Ended: false })
            {
                DrawPrompts(session, keyboard, bounds, margin, size);
            }
            if (session.State.Naming.HasValue)
            {
                bottom = DrawPanel($"Keep the default name    {confirm}", bounds, bottom, margin, size, Color.White);
            }

            foreach (DialogState dialog in session.State.Dialogs.Values)
            {
                string message = FormatMessage(session.Field.Messages[dialog.TextId], dialog, session.State.MessageValues);
                if (message.Length != 0)
                {
                    bottom = DrawPanel(message, bounds, bottom, margin, size, Color.White, dialog: true);
                }
            }

            if (movieError != null)
            {
                DrawPanel($"Movie unavailable. {movieError}\n{confirm}  Skip movie", bounds, bottom, margin, size, Accent);
            }
        }

        string? status = paused ? $"Paused    {keyboard.BindingHint(ControlAction.Pause)}  Resume" : notice;
        if (automatic && session.Battle != null && !combat.Opening && status == null)
        {
            general.Draw(batch, "battle_auto_01", new Rectangle(bounds.Right - margin * 6, bounds.Top + margin, margin * 5, margin * 3 / 2));
        }
        if (!string.IsNullOrEmpty(status))
        {
            DrawPanel(status, bounds, bounds.Top + margin, margin, size * 0.84f, Accent, atTop: true);
        }
    }

    private int DrawPanel(string message, Rectangle bounds, int edge, int margin, float size, Color foreground, bool atTop = false, bool dialog = false)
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
        if (dialog)
        {
            Rectangle background = panel;
            background.Inflate(-margin / 3, -margin / 3);
            windows.Draw(batch, "dialog_bg", background);
            windows.DrawSliced(batch, "dialog_frame_chat", panel, margin / 32f);
        }
        else
        {
            Panel(panel, margin);
        }
        Rectangle content = panel;
        content.Inflate(-margin, -margin);
        text.DrawWrappedClipped(batch, message, size, new Vector2(content.X, content.Y), maximumWidth, foreground, content);
        return atTop ? panel.Bottom + margin : panel.Top - margin;
    }

    private void Panel(Rectangle panel, int margin)
    {
        windows.DrawSliced(batch, "panel_face", panel, margin / 20f);
    }

    private void DrawBattle(Ff9Battle battle, Rectangle bounds, float size, int margin, string confirm, string cancel)
    {
        if (combat.Opening || bounds.Width <= margin * 4)
        {
            return;
        }

        int gap = margin;
        DrawImpacts(battle, bounds, size);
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
            int bar = (width - 3 * gap) / 2;
            int barHeight = Math.Max(3, gap / 2);
            Gauge(new Rectangle(x, y + row - barHeight, bar, barHeight), "battle_bar_trance", unit.Trance / 255f);
            string gauge = (unit.Status & (1u << 19)) != 0 ? "battle_bar_haste" : (unit.Status & (1u << 20)) != 0 ? "battle_bar_slow" : "battle_bar_atb";
            Gauge(new Rectangle(x + bar + gap, y + row - barHeight, bar, barHeight), gauge, unit.Atb / (float)unit.MaxAtb);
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

    private void DrawImpacts(Ff9Battle battle, Rectangle bounds, float size)
    {
        foreach (BattleUnit unit in battle.Units)
        {
            if (unit.Hidden || unit.LastImpact is not { } impact || impact.Damage == 0)
            {
                continue;
            }
            int age = battle.Frame - impact.Frame - 1;
            if (age < 0 || age >= Ff9Session.FieldTicksPerSecond)
            {
                continue;
            }
            string value = impact.Damage is int damage ? Math.Abs(damage).ToString(System.Globalization.CultureInfo.InvariantCulture) : "Miss";
            float phase = age / (float)Ff9Session.FieldTicksPerSecond;
            float font = size * (impact.Critical ? 1.6f : 1.25f);
            var anchor = combat.ActorCenter(unit.Slot);
            Vector2 dimensions = text.MeasureWrapped(value, font, bounds.Width);
            Vector2 top = new(bounds.Left + anchor.X - dimensions.X / 2, bounds.Top + anchor.Y - font * (1.8f + 1.2f * MathF.Sin(phase * MathF.PI)));
            Color color = impact.Damage < 0 ? Color.LightGreen : impact.Critical ? Accent : Color.White;
            text.DrawLine(batch, value, font, top + new Vector2(2), Color.Black);
            text.DrawLine(batch, value, font, top, color);
        }
    }

    private void Gauge(Rectangle bounds, string sprite, float fill)
    {
        general.Draw(batch, "battle_bar_bg", bounds);
        bounds.Inflate(-bounds.Width / 26, -bounds.Height / 4);
        general.Draw(batch, sprite, bounds, fill);
    }
}
