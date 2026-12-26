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
            DrawAutoIndicator(bounds, session.Battle);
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
        DrawPartyHud(battle, bounds);

        if ((battle.Message ?? battle.BattleMessage) is { } message)
        {
            IReadOnlyList<MessagePart> parts = session.Progress.MessageParts(resources, session.Field, message, battle.MessageValues, code => ButtonLabel(keyboard, code));
            DrawBattleMessage(bounds, parts, battle.Message == null && battle.BattleTitle, message.Contains('\n'), battle.Dialog, battle.VisibleCharacters);
        }
        if (battle.Message == null && battle.ReadySlot.HasValue)
        {
            DrawBattleCommands(battle, session.Progress, keyboard, bounds, gap, confirm, cancel);
        }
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

}
