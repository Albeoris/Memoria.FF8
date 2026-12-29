using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Point2 = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private void DrawPartyMain(HudViewport view, PartyMenu menu, Ff9Session session, KeyboardInput keyboard)
    {
        PartyWidget main = resources.PartyHud("Main Menu Container");
        if (commandExpansion == 1)
        {
            DrawPartyCommandColumn(view, menu);
        }
        GameProgress progress = session.Progress;
        IReadOnlyList<PartyWidget> cards = main["Characters Panel"].Children;
        int selected = menu.SelectedSlot(progress);
        HudViewport stationary = view;
        for (int i = 0; i < cards.Count; i++)
        {
            Rectangle bounds = stationary.Bounds;
            bounds.Offset((int)MathF.Round(resources.PartyTransitions.CharacterOffset(i, partyOpeningSeconds) * stationary.Scale), 0);
            view = new HudViewport(bounds);
            PartyWidget card = cards[i];
            int slot = progress.Party.Slots[i];
            foreach (PartyWidget child in card.Children)
            {
                if (child.Name == "Thin Background")
                {
                    DrawPartyFrame(view, child);
                }
            }
            DrawPartyBorder(view, card["Avatar Background"]);
            bool source = i == selected && menu.Page is PartyPage.Character or PartyPage.Order;
            bool target = menu.Page == PartyPage.Order && menu.Target == i;
            if (source || target)
            {
                DrawPartyHighlight(view, card, false);
            }
            if (slot < 0)
            {
                if (source && menu.Page == PartyPage.Character || target)
                {
                    DrawPartyPointer(view, view.Area(card["Highlight"].Sprite.Bounds));
                }
                continue;
            }

            PartyMember hero = progress.Party.FieldMember(slot);
            PartyWidget avatar = cards[hero.Row == 1 ? 0 : 1]["Content"]["Avatar"];
            float portraitX = avatar.Origin.X;
            DrawPartyCharacter(view, card["Content"], progress, hero, menu.Page == PartyPage.Main || menu.CanSelect(hero), portraitX);
            if (source && menu.Page == PartyPage.Character || target)
            {
                DrawPartyPointer(view, view.Area(card["Highlight"].Sprite.Bounds));
            }
        }

        view = stationary;
        PartyWidget location = main["Location Panel"];
        DrawPartyFrame(view, location["Frame Background"]);
        DrawPartyLabel(view, location["Location Text"], session.MapName);
        PartyWidget info = main["Time & Gil Panel"];
        DrawPartyFrame(view, info["Frame Background"]);
        PartyWidget time = info["Time Panel"];
        DrawPartyIcon(view, time["Time Icon"]);
        (string value, Color color) = PartyClock(progress.PlayTicks);
        DrawPartyLabel(view, time["Hour"], value[..2], color);
        DrawPartyLabel(view, time["Minute"], value[3..5], color);
        DrawPartyLabel(view, time["Second"], value[6..], color);
        foreach (PartyWidget part in time.Children)
        {
            if (part.Name == "Colon")
            {
                DrawPartyLabel(view, part, ":", color);
            }
        }
        PartyWidget gil = info["Gil Panel"];
        DrawPartyIcon(view, gil["Icon"]);
        DrawPartyLabel(view, gil["Text"], $"{progress.Gil} G");

        PartyWidget controls = main["Control Panel"];
        DrawPartyFrame(view, controls["Caption Background"]);
        HudBox area = controls["Caption Background"]["Body"].Sprite.Bounds;
        int size = controls["Help Descption"].Label.FontSize;
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        string hint;
        if (menu.HelpVisible)
        {
            string key = menu.Page == PartyPage.Main ? menu.Action switch
            {
                PartyAction.Item => "ItemHelp",
                PartyAction.Equipment => "EquipHelp",
                PartyAction.Status => "StatusHelp",
                PartyAction.Row => "OrderHelp",
                PartyAction.Card => "CardHelp",
                PartyAction.Config => "ConfigHelp",
                _ => "AbilityHelp"
            } : menu.Action == PartyAction.Row ? "OrderTargetHelp" : "TargetHelp";
            hint = FieldMessages.PlainText(labels[key]).Replace("\\n", " ", StringComparison.Ordinal);
            if (menu.Page == PartyPage.Character && menu.Action is PartyAction.Equipment or PartyAction.Status)
            {
                DrawCharacterHelp(view, progress.Party.FieldMember(progress.Party.Slots[selected]), menu.Action, progress, keyboard);
            }
        }
        else
        {
            hint = $"[DBTN=CIRCLE]  {labels["Select"]}       [DBTN=CROSS]  {labels["Cancel"]}       {labels["HelpDesp"]}";
            if (menu.Page != PartyPage.Main && menu.Action == PartyAction.Row)
            {
                int slot = progress.Party.Slots[selected];
                bool same = menu.Page != PartyPage.Order || menu.Target == selected;
                string action = slot >= 0 && same ? PartyRowLabel(resources.Language, progress.Party.FieldMember(slot).Row) : labels["Order"];
                hint += $"       {action}";
            }
        }
        DrawPartyMessage(view, progress, keyboard, area, size, $"[CENT]{hint}");
    }

    private void DrawCharacterHelp(HudViewport view, PartyMember hero, PartyAction action, GameProgress progress, KeyboardInput keyboard)
    {
        if (hero.IsGuest)
        {
            return;
        }
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        List<string> lines = [];
        if (action == PartyAction.Equipment)
        {
            for (int i = 0; i < hero.Equipment.Length; i++)
            {
                int item = hero.Equipment[i];
                lines.Add($"[ICON={625 + i}]   {(item == 255 ? "" : ItemName(item))}");
            }
        }
        else
        {
            int[] levels = resources.Party.Experience;
            int remaining = hero.Level < levels.Length ? Math.Max(0, levels[hero.Level] - hero.Experience) : 0;
            lines.Add($"{labels["EXP"]}   {hero.Experience}");
            lines.Add($"{labels["NextLevel"]}   {remaining}");
        }
        DrawPartyHelp(view, progress, keyboard, string.Join('\n', lines), new Point2(470, -136), 536);
    }

    private void DrawPartyAvatar(PartyMember member, Rectangle area, float opacity = 1f)
    {
        if (GuestPortrait(member) is { } guest)
        {
            int width = Math.Min(area.Width, (int)MathF.Round(area.Height * (float)guest.Width / guest.Height));
            int height = Math.Min(area.Height, (int)MathF.Round(area.Width * (float)guest.Height / guest.Width));
            batch.Draw(guest, new Rectangle(area.Center.X - width / 2, area.Center.Y - height / 2, width, height), Color.White * opacity);
        }
        else
        {
            faces ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("Face Atlas"));
            faces.Draw(batch, resources.Catalog.Portraits[member.SerialId], area, opacity: opacity);
        }
    }

    private void DrawPartyCharacter(HudViewport view, PartyWidget content, GameProgress progress, PartyMember hero, bool available = true, float? portraitX = null, bool? targetStatuses = null, bool showStones = true, float? avatarOpacity = null)
    {
        HudBox portrait = content["Avatar"].Sprite.Bounds;
        Point2 shift = new((portraitX ?? portrait.Center.X) - portrait.Center.X, 0);
        DrawPartyAvatar(hero, view.Area(portrait, shift), avatarOpacity ?? (hero.Hp == 0 ? 0.5f : 1));
        PartyWidget name = content["Name and LV Panel"];
        DrawPartyLabel(view, name["Name Text"], GuestName?.Invoke(hero) ?? progress.CharacterName(resources, hero), available ? null : Color.Gray);
        DrawPartyIcon(view, name["LV Icon"]);
        DrawPartyLabel(view, name["LV Text"], hero.Level.ToString());
        if (targetStatuses != true)
        {
            DrawValue("HP", hero.Hp, hero.MaxHp, hero.Hp == 0 ? new Color(208, 96, 80) : hero.Hp <= hero.MaxHp / 6 ? new Color(200, 176, 64) : null);
            if (!hero.IsGuest || hero.MaxMp > 0)
            {
                DrawValue("MP", hero.Mp, hero.MaxMp, hero.Mp <= hero.MaxMp / 6 ? new Color(200, 176, 64) : null);
            }
        }
        if (showStones && targetStatuses == null && !hero.IsGuest && content.Find("Magic Stone Panel") != null)
        {
            DrawValue("Magic Stone", hero.Capacity, hero.MaxCapacity, hero.Capacity == 0 ? new Color(200, 176, 64) : null);
        }
        if (targetStatuses != false && content.Find("Statuses Panel") is { } statuses)
        {
            if (statuses.Find("Thin Background") is { } frame)
            {
                DrawPartyFrame(view, frame);
            }
            IReadOnlyList<PartyWidget> slots = statuses["Table"].Children;
            IReadOnlyList<int> icons = resources.Catalog.PartyStatusIcons;
            for (int bit = 0; bit < Math.Min(slots.Count, icons.Count); bit++)
            {
                if ((hero.Status & (1 << bit)) != 0)
                {
                    var (sheet, sprite) = InlineSprite(icons[bit]);
                    sheet.DrawPadded(batch, sprite, view.Area(slots[bit].Sprite.Bounds));
                }
            }
        }

        void DrawValue(string key, int current, int maximum, Color? color)
        {
            PartyWidget panel = content[$"{key} Panel"];
            DrawPartyIcon(view, panel[$"{key} Icon"]);
            DrawPartyLabel(view, panel[$"{key} Text"], current.ToString(), color);
            DrawPartyLabel(view, panel["Slash"], "/");
            DrawPartyLabel(view, panel[$"{key} Max Text"], maximum.ToString());
        }
    }
}
