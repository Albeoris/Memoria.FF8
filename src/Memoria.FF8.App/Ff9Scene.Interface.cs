using System.Globalization;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private static readonly Color Accent = new(255, 215, 136);
    internal Ff9MovieSkip MovieSkip { get; } = new();

    private void DrawInterface(Ff9Session session, KeyboardInput keyboard, Rectangle bounds, bool paused, bool automatic)
    {
        interfaceScale = new HudViewport(bounds).Scale;
        float scale = Math.Min(bounds.Width / 320f, bounds.Height / 224f);
        float size = Math.Max(9, scale * 8);
        int margin = Math.Max(4, (int)(6 * scale));
        string confirm = keyboard.BindingHint(ControlAction.Confirm);
        string cancel = keyboard.BindingHint(ControlAction.Cancel);
        if (battleEntry != null)
        {
            DrawStatus(session, bounds, paused, false, margin, size);
            return;
        }
        if (session.GameOver && !ShowingResult)
        {
            DrawGameOver(bounds);
            DrawStatus(session, bounds, paused, false, margin, size);
            return;
        }
        int bottom = bounds.Bottom - margin;
        if (result != null)
        {
            DrawResult(result, keyboard, bounds, margin, size);
        }
        else if (session.GameCompleted && Blackjack.Table is { } table)
        {
            DrawBlackjack(table, bounds);
        }
        else if (session.State.Ending is { } ending)
        {
            DrawEnding(ending, session.State.Movie, bounds);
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
            DrawBackdrop(bounds, "Party Setting Container");
            DrawSelection(selection, session.Progress, bounds, size, margin, confirm, cancel);
        }
        else if (session.State.SavePrompt)
        {
            DrawPanel($"{confirm}  {resources.InterfaceText["Save"]}    {cancel}  {resources.InterfaceText["Cancel"]}", bounds, bounds.Center.Y + margin * 2, margin, size, Color.White, dialog: true);
        }
        else if (session.State.Naming.HasValue && namingMenu?.IsOpen == true)
        {
            DrawNaming(bounds);
        }
        else if (session.State.Shop is { } shop)
        {
            DrawBackdrop(bounds, "Shop Container");
            DrawShop(shop, session.Progress, bounds, confirm, cancel);
        }
        else if (session.State.Menu is { } menu)
        {
            DrawBackdrop(bounds, menu.Page switch
            {
                PartyPage.Gear or PartyPage.Equipment => "Equip Container",
                PartyPage.Inventory or PartyPage.Target or PartyPage.KeyItems => "Item Container",
                PartyPage.Ability or PartyPage.Support or PartyPage.Magic or PartyPage.MagicTarget => "Ability Container",
                PartyPage.Status => "Status Container",
                PartyPage.Card => "Card Container",
                _ => "Main Menu Container"
            });
            DrawParty(menu, session, bounds, keyboard);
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

            dialoguePanels.Clear();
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
        }

        if (session.Progress.TimerVisible && result == null && session.State.Ending == null)
        {
            DrawTimer(session.Progress, bounds);
        }
        if (movieError != null)
        {
            DrawPanel($"Movie unavailable. {movieError}", bounds, bottom, margin, size, Accent);
        }
        DrawStatus(session, bounds, paused, automatic, margin, size);
        if (session.CanSkipMovie && MovieSkip.Gesture.Visible)
        {
            MovieSkipHint.Draw(MenuCanvas, new UiRect(bounds.X, bounds.Y, bounds.Width, bounds.Height), SceneKind.Movie, MovieSkip.Gesture, keyboard.BindingPrompt(ControlAction.Cancel), preferences.UiFontFamily, (key, original) => SystemTextCatalog.TranslateCatalogKey(null, key, original, resources.Language));
        }
    }

    private void DrawStatus(Ff9Session session, Rectangle bounds, bool paused, bool automatic, int margin, float size)
    {
        if (paused)
        {
            DrawPause(bounds);
            return;
        }
        string? status = notice;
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
            DrawDialogFrame(panel, true);
        }
        else
        {
            Panel(panel);
        }
        Rectangle content = panel;
        content.Inflate(-margin, -margin);
        text.DrawWrappedClipped(batch, message, size, new Vector2(content.X, content.Y), maximumWidth, foreground, content);
        return atTop ? panel.Bottom + margin : panel.Top - margin;
    }

    private void DrawBattle(Ff9Session session, Ff9Battle battle, KeyboardInput keyboard, Rectangle bounds, float size, int margin, string confirm, string cancel)
    {
        if (combat.Opening || bounds.Width <= margin * 4)
        {
            return;
        }

        int gap = margin;
        DrawCountdown(bounds, size);
        DrawImpacts(battle, bounds);
        DrawPartyHud(battle, bounds);
        if ((battle.Interaction ?? battle.ActiveSeries) is { } interaction)
        {
            DrawBattleInteraction(interaction, keyboard, bounds);
            return;
        }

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

    private void DrawImpacts(Ff9Battle battle, Rectangle bounds)
    {
        HudViewport viewport = new(bounds);
        foreach (BattleFigure figure in battle.Figures)
        {
            int age = battle.Frame - figure.Frame - 1;
            if (age < 0)
            {
                continue;
            }

            BattleFigureHud hud = resources.BattleFigures;
            float seconds = age / (float)Ff9Session.BattleTicksPerSecond;
            float opacity = hud.Opacity(seconds);
            if (opacity <= 0 || combat.FigureAnchor(figure.Slot, figure.Periodic) is not { } anchor)
            {
                continue;
            }

            bool critical = figure.Kind == BattleFigureKind.Critical;
            BattleFigureHud.Style style = critical ? hud.Critical : figure.Amount < 0 ? hud.Restore : hud.Damage;
            string value = figure.Kind switch
            {
                BattleFigureKind.Miss => resources.InterfaceText["Miss"],
                BattleFigureKind.Guard => resources.InterfaceText["Guard"],
                BattleFigureKind.Death => resources.InterfaceText["Death"],
                BattleFigureKind.Critical => resources.InterfaceText["Critical"],
                BattleFigureKind.Mp => Math.Abs(figure.Amount).ToString(CultureInfo.InvariantCulture) + " " + resources.InterfaceText["MPCaption"],
                _ => Math.Abs(figure.Amount).ToString(CultureInfo.InvariantCulture)
            };
            System.Numerics.Vector2 origin = new((anchor.X + bounds.Left - bounds.Center.X) / viewport.Scale, (bounds.Center.Y - bounds.Top - anchor.Y) / viewport.Scale);
            origin.Y += hud.Rise(style, seconds);
            if (critical)
            {
                origin.Y += hud.Label.FontSize / 2f;
            }
            Color color = critical ? Color.Yellow : new Color(style.Color.X, style.Color.Y, style.Color.Z, style.Color.W);
            DrawHudLabel(viewport, hud.Label, origin, value, color, opacity);
        }
    }
}
