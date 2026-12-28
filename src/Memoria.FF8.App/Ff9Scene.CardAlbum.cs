using System.Collections.ObjectModel;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private void DrawCardAlbum(PartyMenu menu, GameProgress progress, Rectangle bounds, KeyboardInput keyboard)
    {
        HudViewport view = new(bounds);
        PartyWidget screen = resources.PartyHud("Card Container");
        DrawPartyTitle(view, screen);

        QuadMistCollection stock = progress.CardCollection;
        var (types, points, level) = PartyMenu.CardStatistics(stock.Pieces);
        PartyWidget info = screen["Info Panel"];
        DrawPartyFrame(view, info["Frame Background"]);
        PartyWidget player = info["Player Info Panel"];
        PartyWidget collector = player["Collector LV Panel"];
        HudLabel rank = collector["Label"].Label;
        DrawCardMessage(view, progress, keyboard, rank.Bounds, rank.FontSize, rank.Caption!);
        DrawPartyLabel(view, collector["Colon"], ":");
        DrawPartyLabel(view, collector["Value"], $"{points}p");
        DrawPartyLabel(view, player["Class"], resources.CardLevelNames[level]);
        DrawPartyBorder(view, player["Spliter"]);
        DrawCount("Win Panel", stock.Wins);
        DrawCount("Lose Panel", stock.Losses);
        DrawCount("Draw Panel", stock.Draws);

        PartyWidget panel = screen["Card Selection Panel"];
        DrawPartyFrame(view, panel["Caption Background"]);
        PartyWidget totals = panel["Card Count Panel"];
        DrawPartyLabel(view, totals["Stock"]);
        DrawPartyLabel(view, totals["Stock Value"], stock.Pieces.Count.ToString());
        DrawPartyLabel(view, totals["Type"]);
        DrawPartyLabel(view, totals["Type Value"], types.ToString());

        cardFrames ??= CardSheet(CardAtlas.QuadMistInterface);
        Span<int> counts = stackalloc int[100];
        counts.Clear();
        foreach (int id in progress.Cards)
        {
            counts[id]++;
        }
        IReadOnlyList<PartyWidget> cells = panel["Card Grid"].Children;
        for (int id = 0; id < counts.Length; id++)
        {
            PartyWidget cell = cells[QuadMistCollection.GridIndex(id)];
            string sprite = counts[id] == 0 ? "card_slot" : $"card_type{resources.CardRules.Category(id)}_{(counts[id] > 1 ? "select" : "normal")}";
            cardFrames.Draw(batch, sprite, view.Area(cell["Icon"].Sprite.Bounds));
            if (counts[id] > 1)
            {
                DrawPartyLabel(view, cell["Number"], counts[id].ToString(), Color.White);
            }
        }
        PartyWidget active = cells[QuadMistCollection.GridIndex(menu.Cursor)];
        Rectangle highlight = view.Area(active["Card Highlight"].Sprite.Bounds);
        cardFrames.Draw(batch, $"card_select_{progress.Ticks % 13:00}", highlight);
        if (!menu.ConfirmCardDiscard)
        {
            DrawBattleHand(highlight);
        }

        PartyWidget detail = screen["Card Info Panel"];
        DrawPartyFrame(view, detail["Frame Background"]);
        int copies = counts[menu.Cursor];
        if (copies != 0)
        {
            DrawCardStack(view, detail["Content"], stock.Pieces[menu.CardIndex(progress)], menu.CardOffsets.GetValueOrDefault(menu.Cursor), copies, keyboard, cardFrames);
        }
        PartyWidget footer = screen["Control Panel"]["Caption Background"];
        DrawPartyFrame(view, footer);
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        string controls = $"[CENT][DBTN=CROSS]  {labels["Cancel"]}";
        if (copies != 0)
        {
            string action = labels[menu.ConfirmCardDiscard ? "Confirm" : "DeleteCard"];
            controls += $"       [DBTN=CIRCLE]  {action}       {labels["HelpDesp"]}";
            if (menu.CardHelp)
            {
                string key = menu.ConfirmCardDiscard ? menu.DiscardCard ? "ConfirmDiscardHelp" : "CancelDiscardHelp" : copies > 1 ? "SelectCard2MoreHelp" : "SelectCard1Help";
                controls = labels[key].Replace("[CBTN=CROSS]", "[CBTN=CIRCLE]", StringComparison.Ordinal);
            }
        }
        DrawCardMessage(view, progress, keyboard, footer["Body"].Sprite.Bounds, screen["Control Panel"]["Help Descption"].Label.FontSize, controls);
        if (menu.ConfirmCardDiscard)
        {
            PartyWidget prompt = screen["Delete Card Notice Dialog"];
            DrawPartyFrame(view, prompt["Frame Background"]);
            PartyWidget options = prompt["Text Panel"];
            HudLabel question = options["Label"].Label;
            DrawCardMessage(view, progress, keyboard, question.Bounds, question.FontSize, question.Caption!);
            DrawPartyLabel(view, options["Confirm"]);
            DrawPartyLabel(view, options["Cancel"]);
            DrawBattleHand(view.Area(options[menu.DiscardCard ? "Confirm" : "Cancel"].Label.Bounds));
        }

        void DrawCount(string name, int count)
        {
            PartyWidget row = info["Challenge Static Panel"][name];
            DrawPartyLabel(view, row["Label"]);
            DrawPartyLabel(view, row["Colon"], ":");
            DrawPartyLabel(view, row["Value"], Math.Min(99999, count).ToString());
        }
    }

    private void DrawCardStack(HudViewport view, PartyWidget content, QuadMistPiece card, int offset, int copies, KeyboardInput keyboard, UnitySpriteSheet frames)
    {
        cardArt ??= CardSheet(CardAtlas.QuadMistCards);
        IReadOnlyList<PartyWidget> stack = content["Card Stack Panel"].Children;
        for (int index = Math.Min(copies, stack.Count) - 1; index >= 0; index--)
        {
            PartyWidget face = stack[index];
            HudSprite background = face["Card BG"].Sprite;
            HudSprite border = face["Card Frame"].Sprite;
            frames.Draw(batch, background.Sprite, view.Area(background.Bounds));
            cardArt.Draw(batch, $"card_{card.Id:00}", view.Area(face["Card Content"].Sprite.Bounds));
            frames.Draw(batch, border.Sprite, view.Area(border.Bounds));
            if (face.Find("Card Overlay") is { } overlay)
            {
                var tint = overlay.Color;
                frames.Draw(batch, overlay.Sprite.Sprite, view.Area(overlay.Sprite.Bounds), opacity: tint.W, tint: new Color(tint.X, tint.Y, tint.Z));
            }
        }
        IReadOnlyList<PartyWidget> arrows = stack[0]["Arrow"].Children;
        for (int i = 0; i < arrows.Count; i++)
        {
            if ((card.Arrows & 1 << i) != 0)
            {
                HudSprite arrow = arrows[i].Sprite;
                frames.Draw(batch, arrow.Sprite, view.Area(arrow.Bounds));
            }
        }
        string label = card.Label;
        IReadOnlyList<PartyWidget> stats = stack[0]["Parameter"].Children;
        for (int i = 0; i < label.Length; i++)
        {
            frames.Draw(batch, "card_point_" + char.ToLowerInvariant(label[i]), view.Area(stats[i].Sprite.Bounds));
        }
        PartyWidget name = content["Card Name Panel"];
        DrawPartyIcon(view, name["Card Icon"]);
        DrawPartyLabel(view, name["Name"], resources.CardNames[card.Id]);
        if (copies > 1)
        {
            PartyWidget number = content["Card Number Panel"];
            DrawPartyLabel(view, number["Current"], (offset + 1).ToString());
            DrawPartyLabel(view, number["Slash"], "/");
            DrawPartyLabel(view, number["Max"], copies.ToString());
            HudLabel control = number["Slash"].Label;
            DrawHudLabel(view, control with { Bounds = number["Previous Button"].Sprite.Bounds }, default, ButtonLabel(keyboard, "L1"), Accent);
            DrawHudLabel(view, control with { Bounds = number["Next Button"].Sprite.Bounds }, default, ButtonLabel(keyboard, "R1"), Accent);
        }
    }

    private void DrawCardMessage(HudViewport view, GameProgress progress, KeyboardInput keyboard, HudBox box, int font, string source)
    {
        Rectangle area = view.Area(box);
        if (area.Width < 1 || area.Height < 1)
        {
            return;
        }
        string message = source.Replace("\\n", "\n", StringComparison.Ordinal);
        IReadOnlyList<MessagePart> parts = progress.MessageParts(resources, null, message, ReadOnlyDictionary<int, int>.Empty, code => ButtonLabel(keyboard, code));
        float size = Math.Max(1, font * view.Scale);
        Ff9MessageLayout layout = MeasureMessage(parts, null, area.Width, size);
        if (layout.Height > area.Height)
        {
            size *= area.Height / layout.Height;
            layout = MeasureMessage(parts, null, area.Width, size);
        }
        int height = Math.Min(area.Height, (int)Math.Ceiling(layout.Height));
        PaintMessage(layout, new Rectangle(area.X, area.Center.Y - height / 2, area.Width, height), size, ticks: progress.Ticks);
    }
}
