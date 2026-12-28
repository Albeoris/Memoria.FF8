using Memoria.FF8.GameUi;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Point2 = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private UnitySpriteSheet? faces;
    private CrossoverAppearance? guestArtwork;
    private readonly Dictionary<int, Texture2D> guestPortraits = [];

    private Texture2D? GuestPortrait(PartyMember member)
    {
        if (guestPortraits.TryGetValue(member.Slot, out Texture2D? portrait))
        {
            return portrait;
        }
        if (guestArtwork?.Portrait(member.Slot) is not { } pixels)
        {
            return null;
        }
        portrait = MonoGameUiCanvas.CreateTexture(device, pixels);
        guestPortraits.Add(member.Slot, portrait);
        return portrait;
    }

    private void ReleaseGuestPortraits()
    {
        menuCanvas?.SetBorrowedHostImage(0, null);
        foreach (Texture2D portrait in guestPortraits.Values)
        {
            portrait.Dispose();
        }
        guestPortraits.Clear();
    }

    private Rectangle DrawPortrait(PartyMember member, int x, int y, int height)
    {
        if (GuestPortrait(member) is { } guest)
        {
            Rectangle bounds = new(x, y, (int)MathF.Round(height * (float)guest.Width / guest.Height), height);
            windows.DrawSliced(batch, resources.Windows.Portrait, bounds, interfaceScale);
            batch.Draw(guest, bounds, Color.White);
            return bounds;
        }
        faces ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("Face Atlas"));
        string sprite = resources.Catalog.Portraits[member.SerialId];
        Rectangle portrait = new(x, y, faces.WidthForHeight(sprite, height), height);
        windows.DrawSliced(batch, resources.Windows.Portrait, portrait, interfaceScale);
        faces.Draw(batch, sprite, portrait);
        return portrait;
    }

    private void DrawSelection(PartySelection selection, GameProgress progress, Rectangle bounds, float size, int margin, string confirm, string cancel)
    {
        bounds.Inflate(-margin, -margin);
        int width = bounds.Width / 3;
        int row = bounds.Height / 5;
        if (width <= 4 * margin || row <= 3 * margin)
        {
            return;
        }
        for (int i = 0; i < selection.Slots.Length; i++)
        {
            int column = i / PartySelection.PartySize;
            Rectangle box = new(bounds.Left + column * width, bounds.Top + i % PartySelection.PartySize * row, width, row);
            Panel(box);
            if (selection.Cursor == i || selection.Picked == i)
            {
                Highlight(box);
            }
            int slot = selection.Slots[i];
            if (slot >= 0)
            {
                PartyMember hero = progress.Party.FieldMember(slot);
                int height = Math.Min(row - 2 * margin, width / 3);
                Rectangle portrait = DrawPortrait(hero, box.Left + margin, box.Top + margin, height);
                string name = GuestName?.Invoke(hero) ?? progress.CharacterName(resources, hero);
                Color color = selection.Fixed(slot) ? Color.Gray : i == selection.Cursor || i == selection.Picked ? Accent : Color.White;
                DrawPartyLine(name, size, portrait.Right + margin, portrait.Top, box.Right - margin, color, box);
                DrawStat(resources.InterfaceText["HpIcon"], $"{hero.Hp}/{hero.MaxHp}", size * 0.8f, portrait.Right + margin, box.Center.Y, box.Right - margin, color, box);
            }
            if (selection.Cursor == i || selection.Picked == i)
            {
                general.Draw(batch, "cursor_hand_choice", new Rectangle(box.Left - margin, box.Center.Y - margin, margin * 3, margin * 2));
            }
        }

        Rectangle footer = new(bounds.Left, bounds.Top + row * 4, width * 3, row);
        Panel(footer);
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        string instruction = labels[selection.Picked.HasValue ? "PartyMoveCharHelp" : "PartySelectCharHelp"];
        string finish = selection.Picked.HasValue ? labels["Cancel"] : selection.CanAccept(progress.Party) ? labels["Confirm"] : labels[$"PartyHelp{selection.Required}Desp"];
        DrawPartyLine(labels["PartyCaption"], size, footer.Left + margin, footer.Top + margin, footer.Left + width, Accent, footer);
        DrawPartyLine(labels[$"PartyHelp{selection.Required}Desp"], size, footer.Left + width + margin, footer.Top + margin, footer.Right - margin, Accent, footer);
        DrawPartyLine($"{confirm}  {instruction}     {cancel}  {finish}", size * 0.9f, footer.Left + margin, footer.Center.Y, footer.Right - margin, Color.White, footer);
    }

    internal static (string Text, Color Color) PartyClock(long ticks)
    {
        const int cycle = 100 * 60 * 60;
        long seconds = Math.Min(ticks / Ff9Session.FieldTicksPerSecond, cycle * 6 - 1);
        Color color = (seconds / cycle) switch
        {
            0 => new Color(200, 200, 200),
            1 => new Color(208, 96, 80),
            2 => new Color(200, 176, 64),
            3 => new Color(104, 192, 216),
            4 => new Color(184, 128, 224),
            _ => new Color(120, 200, 64)
        };
        seconds %= cycle;
        return ($"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}", color);
    }

    private void DrawStat(string icon, string value, float size, int x, int y, int end, Color color, Rectangle box)
    {
        int side = (int)MathF.Ceiling(size * 1.4f);
        IconSheet().DrawPadded(batch, icon, new Rectangle(x, y - (int)(0.1f * size), side, side));
        DrawPartyLine(value, size, x + side + side / 5, y, end, color, box);
    }

    private void DrawParty(PartyMenu menu, Ff9Session session, Rectangle bounds, KeyboardInput keyboard)
    {
        HudViewport view = new(bounds);
        switch (menu.Page)
        {
            case PartyPage.Card:
                DrawCardAlbum(menu, session.Progress, bounds, keyboard);
                break;
            case PartyPage.Status:
            case PartyPage.Gear:
            case PartyPage.Equipment:
                DrawPartyEquipment(view, menu, session, keyboard);
                break;
            case PartyPage.Inventory:
            case PartyPage.KeyItems:
            case PartyPage.Target:
            case PartyPage.Ability:
            case PartyPage.Magic:
            case PartyPage.MagicTarget:
            case PartyPage.Support:
                DrawPartyList(view, menu, session, keyboard);
                break;
            default:
                DrawPartyMain(view, menu, session, keyboard);
                break;
        }
    }

    private void DrawPartyFrame(HudViewport view, PartyWidget frame, string? firstCaption = null)
    {
        if (frame.Find("Shadow") is { } shadow)
        {
            HudSprite sprite = shadow.Sprite;
            if (sprite.Sprite == "dialog_frame_info_shadow")
            {
                general.DrawSliced(batch, sprite.Sprite, view.Area(sprite.Bounds), view.Scale);
            }
            else
            {
                windows.DrawTiled(batch, sprite.Sprite, view.Area(sprite.Bounds), view.Scale, SurfaceColor(new HudSurface(sprite, shadow.Color)));
            }
        }
        if (frame.Find("Body")?.Sprite is { } body)
        {
            windows.DrawTiled(batch, body.Sprite, view.Area(body.Bounds), view.Scale);
        }
        DrawPartyBorder(view, frame["Border"]);
        if (frame.Find("Top Border")?.Sprite is { } header)
        {
            general.DrawSliced(batch, header.Sprite, view.Area(header.Bounds), view.Scale);
        }
        PartyWidget captions = frame.Find("Panel") ?? frame.Find("Caption Panel") ?? frame;
        foreach (PartyWidget caption in captions.Children)
        {
            if (caption.Name == "Caption")
            {
                DrawPartyLabel(view, caption, firstCaption);
                firstCaption = null;
            }
        }
    }

    private void DrawPartyBorder(HudViewport view, PartyWidget node, Point2 offset = default)
    {
        HudSprite border = node.Sprite;
        windows.DrawSliced(batch, border.Sprite, view.Area(border.Bounds, offset), view.Scale);
    }

    private void DrawPartyIcon(HudViewport view, PartyWidget node, string? name = null, Point2 offset = default)
    {
        HudSprite sprite = node.Sprite;
        IconSheet().DrawPadded(batch, name ?? sprite.Sprite, view.Area(sprite.Bounds, offset));
    }

    private void DrawPartyLabel(HudViewport view, PartyWidget node, string? value = null, Color? color = null, Point2 offset = default)
    {
        HudLabel label = node.Label;
        DrawHudLabel(view, label, offset, value ?? label.Caption ?? string.Empty, color);
    }

    private void DrawPartyHighlight(HudViewport view, PartyWidget node, bool cursor, Point2 offset = default)
    {
        HudSprite sprite = node["Highlight"].Sprite;
        Rectangle area = view.Area(sprite.Bounds, offset);
        windows.Draw(batch, sprite.Sprite, area);
        if (cursor)
        {
            int height = Math.Min(area.Height, (int)MathF.Round(78 * view.Scale));
            DrawBattleHand(new Rectangle(area.Left + (int)MathF.Round(14 * view.Scale), area.Center.Y - height / 2, 0, height));
        }
    }

    private void DrawPartyTitle(HudViewport view, PartyWidget root)
    {
        PartyWidget title = root["SubMenu Panel"];
        DrawPartyFrame(view, title["Frame Background"]);
        DrawPartyLabel(view, title["Label"]);
    }

    private void DrawPartyControls(HudViewport view, PartyWidget root, KeyboardInput keyboard, string? help = null)
    {
        PartyWidget controls = root["Control Panel"];
        DrawPartyFrame(view, controls["Caption Background"]);
        HudLabel line = controls["Help Descption"].Label;
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        string actions = $"{ButtonLabel(keyboard, "CIRCLE")}  {labels["Select"]}     {ButtonLabel(keyboard, "CROSS")}  {labels["Cancel"]}";
        HudBox area = controls["Caption Background"]["Body"].Sprite.Bounds;
        if (string.IsNullOrEmpty(help))
        {
            DrawHudLabel(view, line with { Bounds = area, Alignment = 0 }, default, actions, Color.White);
            return;
        }
        float width = area.Size.X / 3;
        HudBox buttons = new(area.Center - new Point2(width, 0), new Point2(width - 32, area.Size.Y));
        HudBox instructions = new(area.Center + new Point2(width / 2, 0), new Point2(2 * width - 32, area.Size.Y));
        DrawHudLabel(view, line with { Bounds = buttons, Alignment = 0, FontSize = 32 }, default, actions, Color.White);
        DrawHudLabel(view, line with { Bounds = instructions, Alignment = 0, FontSize = 32 }, default, help.Replace('\n', ' ').Replace('\r', ' '), Color.White);
    }

    internal static string PartyRowLabel(string language, int row)
    {
        bool front = row == 1;
        return language switch
        {
            "FR" => front ? "Rang avant" : "Rang arrière",
            "GR" => front ? "Vordere Reihe" : "Hintere Reihe",
            "IT" => front ? "Prima fila" : "Seconda fila",
            "ES" => front ? "Fila delantera" : "Fila trasera",
            "JP" => front ? "前列" : "後列",
            _ => front ? "Front row" : "Back row"
        };
    }

    private void DrawPartyLine(string value, float font, int x, int y, int end, Color color, Rectangle box)
    {
        if (x >= end)
        {
            return;
        }
        float width = text.MeasureWrapped(value, font, float.PositiveInfinity).X;
        if (width > end - x)
        {
            font *= (end - x) / width;
        }
        box.Width = end - box.Left;
        Vector2 origin = new(x, y);
        text.DrawLineClipped(batch, value, font, origin + new Vector2(Math.Max(1, font / 20)), Color.Black, box);
        text.DrawLineClipped(batch, value, font, origin, color, box);
    }
}
