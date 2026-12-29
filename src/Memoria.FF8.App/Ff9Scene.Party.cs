using System.Collections.ObjectModel;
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
            case PartyPage.Config:
                DrawPartyConfiguration(view, menu, session, keyboard);
                break;
            case PartyPage.Card:
                DrawCardAlbum(menu, session.Progress, bounds, keyboard);
                break;
            case PartyPage.Status:
            case PartyPage.EquipCommands:
            case PartyPage.Gear:
            case PartyPage.Equipment:
                DrawPartyEquipment(view, menu, session, keyboard);
                break;
            case PartyPage.ItemCommands:
            case PartyPage.Arrange:
            case PartyPage.ArrangeSource:
            case PartyPage.ArrangeTarget:
            case PartyPage.Inventory:
            case PartyPage.KeyItems:
            case PartyPage.KeyItemDetails:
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
        DrawPartyTransition(view, menu);
    }

    private void DrawPartyFrame(HudViewport view, PartyWidget frame, bool showCaptions = true)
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
        if (!showCaptions)
        {
            return;
        }
        PartyWidget captions = frame.Find("Panel") ?? frame.Find("Caption Panel") ?? frame;
        foreach (PartyWidget caption in captions.Children)
        {
            if (caption.Name == "Caption")
            {
                DrawPartyLabel(view, caption);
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
            DrawPartyPointer(view, area);
        }
    }

    private void DrawPartyPointer(HudViewport view, Rectangle area)
    {
        int height = Math.Max(1, (int)MathF.Round(36 * view.Scale));
        int width = general.WidthForHeight("cursor_hand_choice", height);
        int left = Math.Max(view.Bounds.Left, area.Left - width + (int)MathF.Round(18 * view.Scale));
        general.Draw(batch, "cursor_hand_choice", new Rectangle(left, area.Center.Y - height / 2, width, height));
    }

    private void DrawPartyTitle(HudViewport view, PartyWidget root)
    {
        PartyWidget title = root["SubMenu Panel"];
        DrawPartyFrame(view, title["Frame Background"]);
        DrawPartyLabel(view, title["Label"]);
    }

    private void DrawPartyCommands(HudViewport view, PartyWidget root, PartyMenu menu, GameProgress progress, KeyboardInput keyboard, string help)
    {
        PartyWidget controls = root["Control Panel"];
        DrawPartyFrame(view, controls["Caption Background"]);
        int active = menu.Subcommand;
        if (menu.Page == PartyPage.Ability)
        {
            active = menu.Action == PartyAction.Magic ? 0 : 1;
        }
        bool items = menu.Page is PartyPage.ItemCommands or PartyPage.Arrange;
        if (!items)
        {
            DrawPartyArrows(view, root["SubMenu Panel"]);
        }
        int index = 0;
        foreach (PartyWidget button in controls.Children)
        {
            if (button.Name is "Back Button" or "Help Button" || !button.Name.EndsWith(" Button", StringComparison.Ordinal))
            {
                continue;
            }
            DrawPartyFrame(view, button["Thin Background"]);
            if (index == active)
            {
                DrawPartyHighlight(view, button, menu.Page != PartyPage.Arrange);
            }
            bool enabled = button.Name switch
            {
                "Key Button" => progress.ImportantItems.Count > 0,
                _ when items => progress.Inventory.Values.Any(count => count > 0),
                _ when menu.Page == PartyPage.Ability && index == active => menu.Choices(resources.Party, progress).Length > 0,
                _ => true
            };
            DrawPartyLabel(view, button.Find("Name") ?? button["Label"], color: enabled ? null : Color.Gray);
            index++;
        }
        var labels = resources.InterfaceText;
        string actions = $"[CENT][DBTN=CIRCLE]  {labels["Select"]}    [DBTN=CROSS]  {labels["Cancel"]}";
        DrawPartyMessage(view, progress, keyboard, controls["Back Button"].Bounds, 30, actions);
        HudLabel hint = controls["Help Descption"].Label;
        DrawPartyMessage(view, progress, keyboard, hint.Bounds, 32, $"[CENT]{hint.Caption}");
        if (menu.HelpVisible)
        {
            HudBox title = root["SubMenu Panel"]["Frame Background"]["Border"].Sprite.Bounds;
            Point2 center = new(-title.Size.X / 2, title.Center.Y);
            Point2 size = new(2 * title.Center.X - 30, title.Size.Y);
            Panel(view.Area(new HudBox(center, size)));
            string message = help.Replace("\\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ');
            DrawPartyMessage(view, progress, keyboard, new HudBox(center, size - new Point2(48, 24)), 32, $"[CENT]{message}", reflow: true);
        }
    }

    private void DrawPartyControls(HudViewport view, PartyWidget root, KeyboardInput keyboard, GameProgress progress, string? help = null)
    {
        PartyWidget controls = root["Control Panel"];
        DrawPartyFrame(view, controls["Caption Background"]);
        HudLabel line = controls["Help Descption"].Label;
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        string actions = $"[CENT][DBTN=CIRCLE]  {labels["Select"]}     [DBTN=CROSS]  {labels["Cancel"]}";
        HudBox area = controls["Caption Background"]["Body"].Sprite.Bounds;
        if (string.IsNullOrEmpty(help))
        {
            DrawPartyMessage(view, progress, keyboard, area, line.FontSize, actions);
            return;
        }
        float width = area.Size.X / 3;
        HudBox buttons = new(area.Center - new Point2(width, 0), new Point2(width - 32, area.Size.Y));
        HudBox instructions = new(area.Center + new Point2(width / 2, 0), new Point2(2 * width - 32, area.Size.Y));
        DrawPartyMessage(view, progress, keyboard, buttons, 32, actions);
        string message = help.Replace("\\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ');
        DrawHudLabel(view, line with { Bounds = instructions, Alignment = 0, FontSize = 32 }, default, message, Color.White);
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

    private void DrawPartyMessage(HudViewport view, GameProgress progress, KeyboardInput keyboard, HudBox box, int font, string source, bool reflow = false)
    {
        Rectangle area = view.Area(box);
        if (area.Width < 1 || area.Height < 1)
        {
            return;
        }
        string message = source.Replace("\\n", "\n", StringComparison.Ordinal);
        IReadOnlyList<MessagePart> parts = progress.MessageParts(resources, null, message, ReadOnlyDictionary<int, int>.Empty, code => ButtonLabel(keyboard, code));
        if (reflow)
        {
            // The localized help uses fixed offsets and dark colors for its original narrow dialog.
            parts = parts.Where(part => part.Kind is not (MessagePartKind.Vertical or MessagePartKind.Color))
                .Select(part => part.Kind is MessagePartKind.Feed or MessagePartKind.Tab ? new MessagePart(MessagePartKind.Text, " ") : part).ToArray();
        }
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
