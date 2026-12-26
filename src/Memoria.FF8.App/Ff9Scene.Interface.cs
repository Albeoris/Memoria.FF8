using Memoria.FF9.Formats;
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
        if (battleEntry != null)
        {
            DrawStatus(session, keyboard, bounds, paused, false, margin, size);
            return;
        }
        if (session.GameOver)
        {
            DrawPanel("Game Over", bounds, bounds.Center.Y + margin * 2, margin, size * 1.5f, Color.White);
            return;
        }
        int bottom = bounds.Bottom - margin;
        if (result != null)
        {
            DrawResult(result, keyboard, bounds, margin, size);
        }
        else if (session.Battle is { } battle)
        {
            DrawBattle(session, battle, keyboard, bounds, size, margin, confirm, cancel);
        }
        else if (session.State.QuadMist is { } cards)
        {
            DrawQuadMist(cards, session.Progress, keyboard, bounds, confirm, cancel);
        }
        else if (session.State.Selection is { } selection)
        {
            DrawSelection(selection, session.Progress, bounds, size, margin, confirm, cancel);
        }
        else if (session.State.SavePrompt)
        {
            DrawPanel($"Save progress?\n{confirm}  Save    {cancel}  Back", bounds, bounds.Center.Y + margin * 2, margin, size, Color.White);
        }
        else if (session.State.Naming.HasValue && namingMenu?.IsOpen == true)
        {
            DrawNaming(bounds);
        }
        else if (session.State.Shop is { } shop)
        {
            DrawShop(shop, session.Progress, bounds, size, margin, confirm, cancel);
        }
        else if (session.State.Menu is { } menu)
        {
            DrawParty(menu, session.Progress, bounds, size, margin, confirm, cancel);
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

            foreach (DialogState dialog in session.State.DialogsInDrawOrder())
            {
                DialogPage page = session.Field.Page(dialog.TextId, dialog.Page);
                string source = dialog.Step is int step ? page.Source[..page.Steps[step].VisibleLength] : page.Source;
                IReadOnlyList<MessagePart> message = session.Progress.MessageParts(resources, session.Field, source, session.State.MessageValues, code => ButtonLabel(keyboard, code));
                if (message.Count != 0)
                {
                    bottom = DrawDialog(session, dialog, page, message, bounds, bottom, margin, size);
                }
            }

            if (movieError != null)
            {
                DrawPanel($"Movie unavailable. {movieError}\n{confirm}  Skip movie", bounds, bottom, margin, size, Accent);
            }
        }

        DrawStatus(session, keyboard, bounds, paused, automatic, margin, size);
    }

    private void DrawStatus(Ff9Session session, KeyboardInput keyboard, Rectangle bounds, bool paused, bool automatic, int margin, float size)
    {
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
            DrawDialogFrame(panel, margin, true);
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

    private void DrawBattle(Ff9Session session, Ff9Battle battle, KeyboardInput keyboard, Rectangle bounds, float size, int margin, string confirm, string cancel)
    {
        if (combat.Opening || bounds.Width <= margin * 4)
        {
            return;
        }

        int gap = margin;
        DrawCountdown(bounds, size);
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
            string name = battle.CharacterName(unit.Member);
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
            IReadOnlyList<MessagePart> parts = session.Progress.MessageParts(resources, session.Field, message, battle.MessageValues, code => ButtonLabel(keyboard, code));
            Ff9MessageLayout layout = MeasureMessage(parts, null, Math.Max(1, bounds.Width - 4 * gap), size);
            if (layout.Width > 0)
            {
                int textWidth = Math.Min((int)MathF.Ceiling(layout.Width), bounds.Width - 4 * gap);
                Rectangle content = new(bounds.Center.X - textWidth / 2, bounds.Top + 2 * gap, textWidth, (int)MathF.Ceiling(layout.Height));
                Rectangle window = content;
                window.Inflate(gap, gap);
                Panel(window, gap);
                PaintMessage(layout, content, size);
            }
        }
        if (battle.Message == null && battle.ReadySlot.HasValue)
        {
            Rectangle commands = new(bounds.Left, bounds.Top, width + gap * 2, bounds.Height);
            if (battle.Choices.Count > 0 && !battle.ChoosingTarget)
            {
                DrawCommandMenu(battle, session.Progress, keyboard, commands, gap, size * 0.9f);
                return;
            }
            string target = "";
            if (battle.SelectedTarget >= 4)
            {
                int index = battle.Resources.Scene.Patterns[battle.PatternIndex].Spawns[battle.SelectedTarget - 4].MonsterIndex;
                if (battle.Resources.Messages.TryGetValue(index, out string? title))
                {
                    target = FieldMessages.PlainText(title);
                }
            }
            else if (battle.Units.FirstOrDefault(unit => unit.Slot == battle.SelectedTarget)?.Member is { } member)
            {
                target = battle.CharacterName(member);
            }
            int mask = battle.SelectedMask;
            foreach (BattleUnit unit in battle.Units)
            {
                if ((mask & (1 << unit.Slot)) != 0 && !unit.Hidden)
                {
                    var anchor = combat.ActorCenter(unit.Slot);
                    general.Draw(batch, "cursor_hand_choice", new Rectangle(bounds.Left + (int)anchor.X - 4 * gap, bounds.Top + (int)anchor.Y - gap, 4 * gap, 2 * gap));
                }
            }
            string action = ActionName(session.Progress, battle.SelectedAction, battle.SelectedAbility);
            string back = battle.ChoosingTarget ? "Back" : ActionName(session.Progress, BattleActionKind.Defend, 0);
            string prompt = $"←  {target}  →\n{confirm}  {action}     {cancel}  {back}";
            if (!battle.ChoosingTarget)
            {
                prompt += $"\n↑  Spell   ↓  Item   {keyboard.BindingHint(ControlAction.Menu)}  Commands";
            }
            if (battle.CanGroup)
            {
                prompt += $"\n{keyboard.BindingHint(ControlAction.Card)}  Group";
            }
            DrawPanel(prompt, commands, bottom, gap, size * 0.83f, Color.White);
        }
    }

    private void DrawCommandMenu(Ff9Battle battle, GameProgress progress, KeyboardInput keyboard, Rectangle bounds, int gap, float size)
    {
        int row = Math.Max(1, (int)Math.Ceiling(size * 1.35f));
        int rows = Math.Clamp((bounds.Height - gap * 4) / row - 2, 1, 6);
        int start = Math.Clamp(battle.ChoiceIndex - rows / 2, 0, Math.Max(0, battle.Choices.Count - rows));
        int count = Math.Min(rows, battle.Choices.Count);
        int height = row * (count + 2) + gap;
        Rectangle panel = new(bounds.Left + gap, bounds.Bottom - gap - height, bounds.Width - 2 * gap, height);
        Panel(panel, gap);
        float x = panel.Left + gap * 2;
        float y = panel.Top + gap * 0.5f;
        BattleChoice selected = battle.Choices[battle.ChoiceIndex];
        string title = FieldMessages.PlainText(resources.CommandNames[selected.CommandId]);
        string page = $"{battle.ChoiceIndex + 1}/{battle.Choices.Count}";
        if (battle.SecondCast)
        {
            title += "  2/2";
        }
        text.DrawLineClipped(batch, title, size, new Vector2(x, y), Accent, panel);
        text.DrawLineClipped(batch, page, size, new Vector2(panel.Right - gap * 5, y), Color.White, panel);
        for (int i = start; i < start + count; i++)
        {
            y += row;
            BattleChoice choice = battle.Choices[i];
            string name = ActionName(progress, choice.Kind, choice.Ability);
            string cost = choice.Kind switch
            {
                BattleActionKind.Spell => $"{choice.Cost} MP",
                BattleActionKind.Item or BattleActionKind.Throw => $"× {choice.Count}",
                _ => ""
            };
            bool cursor = i == battle.ChoiceIndex;
            if (cursor)
            {
                general.Draw(batch, "cursor_hand_choice", new Rectangle(panel.Left - gap / 2, (int)y, gap * 5 / 2, row));
            }
            Color color = cursor ? Accent : Color.White;
            Rectangle nameClip = panel;
            nameClip.Width -= 6 * gap;
            text.DrawLineClipped(batch, name, size, new Vector2(x, y), color, nameClip);
            text.DrawLineClipped(batch, cost, size, new Vector2(nameClip.Right, y), color, panel);
        }
        string controls = $"{keyboard.BindingHint(ControlAction.Confirm)}  Select    {keyboard.BindingHint(ControlAction.Cancel)}  Back";
        text.DrawLineClipped(batch, controls, size * 0.86f, new Vector2(x, y + row), Color.LightBlue, panel);
    }

    private string ActionName(GameProgress progress, BattleActionKind kind, int ability)
    {
        return kind switch
        {
            BattleActionKind.Item or BattleActionKind.Throw when ability >= 0 => progress.ItemName(resources, ability),
            BattleActionKind.Spell or BattleActionKind.Steal or BattleActionKind.Jump or BattleActionKind.Spear when (uint)ability < resources.AbilityNames.Count => FieldMessages.PlainText(resources.AbilityNames[ability]),
            BattleActionKind.Attack => FieldMessages.PlainText(resources.CommandNames[1]),
            BattleActionKind.Defend => FieldMessages.PlainText(resources.CommandNames[4]),
            _ => "—"
        };
    }

    private void DrawImpacts(Ff9Battle battle, Rectangle bounds, float size)
    {
        foreach (BattleUnit unit in battle.Units)
        {
            if (unit.Hidden || unit.LastImpact is not { } impact)
            {
                continue;
            }
            int age = battle.Frame - impact.Frame - 1;
            if (age < 0 || age >= Ff9Session.FieldTicksPerSecond)
            {
                continue;
            }
            float phase = age / (float)Ff9Session.FieldTicksPerSecond;
            float font = size * (impact.Critical ? 1.6f : 1.25f);
            var anchor = combat.ActorCenter(unit.Slot);
            float y = bounds.Top + anchor.Y - font * (1.8f + 1.2f * MathF.Sin(phase * MathF.PI));
            if (impact.Damage != 0)
            {
                DrawValue(impact.Damage, "");
                y -= font * 1.2f;
            }
            if (impact.MpDamage.HasValue)
            {
                DrawValue(impact.MpDamage, " MP");
            }

            void DrawValue(int? damage, string suffix)
            {
                string value = damage.HasValue ? Math.Abs(damage.Value).ToString(System.Globalization.CultureInfo.InvariantCulture) + suffix : "Miss";
                Vector2 dimensions = text.MeasureWrapped(value, font, bounds.Width);
                Vector2 top = new(bounds.Left + anchor.X - dimensions.X / 2, y);
                Color color = damage < 0 ? Color.LightGreen : impact.Critical ? Accent : Color.White;
                text.DrawLine(batch, value, font, top + new Vector2(2), Color.Black);
                text.DrawLine(batch, value, font, top, color);
            }
        }
    }

    private void Gauge(Rectangle bounds, string sprite, float fill)
    {
        general.Draw(batch, "battle_bar_bg", bounds);
        bounds.Inflate(-bounds.Width / 26, -bounds.Height / 4);
        general.Draw(batch, sprite, bounds, fill);
    }
}
