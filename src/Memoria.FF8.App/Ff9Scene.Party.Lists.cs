using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Point2 = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private void DrawPartyCells(HudViewport view, PartyWidget list, int count, int cursor, bool cursorVisible, Action<PartyWidget, int, Point2> draw, string? firstCaption = null, int? visibleColumn = null, bool stones = false, int? source = null)
    {
        PartyWidget frame = list["Caption Background"];
        DrawPartyFrame(view, frame, false);
        IReadOnlyList<PartyWidget> headers = frame["Panel"].Children;
        for (int i = 0; i < headers.Count; i++)
        {
            if (visibleColumn == null || i / 2 == visibleColumn)
            {
                string? caption = i == 0 ? firstCaption : stones && i % 2 == 1 ? StoneCaption() : null;
                DrawPartyLabel(view, headers[i], caption);
            }
        }
        HudBox area = frame["Body"].Sprite.Bounds;
        PartyWidget items = list["SubPanel"];
        PartyWidget cell = items.Cell;
        float height = items.RowHeight;
        float width = cell.Bounds.Size.X;
        if (!float.IsFinite(height) || height < 1 || height > area.Size.Y || width > area.Size.X)
        {
            throw new InvalidDataException($"Invalid party menu cell in '{list.Name}'.");
        }
        int columns = (int)MathF.Round(area.Size.X / width);
        int rows = (int)MathF.Round(area.Size.Y / height);
        int first = Math.Clamp(cursor / columns - rows / 2, 0, Math.Max(0, (count + columns - 1) / columns - rows));
        Point2 start = area.Center + new Point2((1 - columns) * width, (rows - 1) * height) / 2;
        for (int i = 0; i < columns * rows; i++)
        {
            int index = first * columns + i;
            Point2 offset = start + new Point2(i % columns * width, -(i / columns) * height);
            DrawPartyBorder(view, cell["Thin Background"]["Border"], offset);
            if (visibleColumn.HasValue && i % columns != visibleColumn.Value)
            {
                continue;
            }
            if ((index == cursor || index == source) && index < count)
            {
                PartyWidget highlight = cell.Find("Highlight") == null ? cell["Content"] : cell;
                DrawPartyHighlight(view, highlight, index == cursor && cursorVisible, offset);
            }
            if (index < count)
            {
                draw(cell, index, offset);
            }
        }
        if (first > 0)
        {
            DrawBarLayer(view, list["Scroll Button"]["Up"]);
        }
        if ((first + rows) * columns < count)
        {
            DrawBarLayer(view, list["Scroll Button"]["Down"]);
        }
    }

    private string StoneCaption()
    {
        return resources.InterfaceText.GetValueOrDefault("MagicStoneCaption") ?? resources.Language switch
        {
            "JP" => "魔石力",
            "ES" => "PIEDRAS",
            "FR" => "MAGIK",
            "IT" => "PIETRE",
            _ => "MG ST"
        };
    }

    private void DrawPartyList(HudViewport view, PartyMenu menu, Ff9Session session, KeyboardInput keyboard)
    {
        GameProgress progress = session.Progress;
        PartyCatalog catalog = resources.Party;
        bool keys = menu.Page is PartyPage.KeyItems or PartyPage.KeyItemDetails || menu.Page == PartyPage.ItemCommands && menu.Subcommand == 2;
        bool items = menu.Action == PartyAction.Item;
        bool magic = menu.Action == PartyAction.Magic;
        bool targeting = menu.Page is PartyPage.Target or PartyPage.MagicTarget;
        bool tab = menu.Page is PartyPage.Ability or PartyPage.ItemCommands or PartyPage.Arrange;
        PartyWidget root = resources.PartyHud(items ? "Item Container" : "Ability Container");
        DrawPartyTitle(view, root);
        PartyMember[] members = PartyMenu.Members(progress);
        PartyMember hero = members[menu.Character];
        int[] options = menu.Choices(catalog, progress);
        int cursor = menu.Page == PartyPage.ArrangeTarget ? menu.Target : tab ? -1 : menu.Cursor;
        int selected = cursor < 0 || options.Length == 0 ? -1 : options[cursor];
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        string help;
        PartyWidget list;
        if (items)
        {
            list = root[keys ? "Key Item List" : "Item List"];
            if (tab)
            {
                string key = menu.Page == PartyPage.Arrange ? menu.Cursor == 0 ? "AutoHelp" : "ManualHelp" : menu.Subcommand switch
                {
                    0 => "UseHelp",
                    1 => "ArrangeHelp",
                    _ => "KeyItemHelp"
                };
                help = labels[key];
            }
            else if (selected < 0)
            {
                help = string.Empty;
            }
            else
            {
                help = keys ? progress.MessageText(resources, session.Field, resources.ImportantItemHelp[selected], session.State.MessageValues) : resources.ItemHelp[selected];
            }
            if (menu.Page is PartyPage.Inventory or PartyPage.KeyItems && PartyMenu.HasKeyItems(progress) && progress.Inventory.Values.Any(count => count > 0))
            {
                string toggle = labels[keys ? "Item" : "KeyItem"];
                help = $"{ButtonLabel(keyboard, "SQUARE")}  {toggle}     {help}";
            }
        }
        else
        {
            list = root[magic ? "Active Ability List" : "Support Ability List"];
            DrawPartyAbilityInfo(view, root, hero, progress, magic, selected, targeting ? menu.Cursor % 2 : null);
            if (tab && members.Count(menu.CanSelect) > 1)
            {
                DrawPartyArrows(view, root["Character Panel"]);
            }
            if (tab)
            {
                string detail = magic
                    ? session.FieldMagicSealed ? "UseAbilityNoMagic" : options.Length == 0 ? "UseAbilityHelpForever" : "UseAbilityHelpStatus"
                    : hero.UsesAbilityPoints ? "EquipAbilityPlayer" : (hero.Category & 16) != 0 ? "EquipAbilityHelpNow" : "EquipAbilityForever";
                help = labels[magic ? "UseAbilityHelp" : "EquipAbilityHelp"].Replace("[ENDN]", string.Empty, StringComparison.Ordinal) + labels[detail];
            }
            else
            {
                help = selected < 0 ? string.Empty : magic ? resources.AbilityHelp[selected] : resources.SupportHelp.ElementAtOrDefault(selected) ?? resources.SupportNames[selected];
            }
        }
        DrawPartyCells(view, list, options.Length, cursor, !targeting && !tab, (cell, index, offset) =>
        {
            int id = options[index];
            if (id < 0)
            {
                return;
            }
            if (keys)
            {
                HudLabel name = cell["Name"].Label;
                HudBox box = name.Bounds;
                float width = cell.Bounds.Size.X - 168;
                if (!progress.ViewedImportantItems.Contains(id))
                {
                    PartyWidget badge = cell["New Icon"];
                    HudBox marker = badge.Children[0].Sprite.Bounds;
                    HudBox text = badge.Children[1].Sprite.Bounds;
                    float right = cell.Bounds.Size.X / 2 - 20;
                    Point2 shift = new(right - text.Center.X - text.Size.X / 2, 0);
                    width = shift.X + marker.Center.X - marker.Size.X / 2 - (box.Center.X - box.Size.X / 2);
                    foreach (PartyWidget sprite in badge.Children)
                    {
                        DrawPartyIcon(view, sprite, offset: offset + shift);
                    }
                }
                box = new(box.Center + new Point2((width - box.Size.X) / 2, 0), new Point2(width, box.Size.Y));
                DrawHudLabel(view, name with { Bounds = box }, offset, FieldMessages.PlainText(resources.ImportantItemNames[id]));
                return;
            }

            PartyWidget content = cell["Content"];
            string label;
            int amount;
            bool available;
            if (items)
            {
                label = ItemName(id);
                amount = progress.ItemCount(id);
                available = amount > 0 && PartyMenu.IsFieldItem(id, catalog);
                DrawItemIcon(id, view.Area(content["Icon"].Sprite.Bounds, offset));
            }
            else if (magic)
            {
                label = FieldMessages.PlainText(resources.AbilityNames[id]);
                BattleAttack spell = catalog.Abilities[id];
                amount = FieldMagic.Cost(spell, session.HighSpellCost);
                available = !session.FieldMagicSealed && FieldMagic.CanCast(hero, spell, session.HighSpellCost);
            }
            else
            {
                label = FieldMessages.PlainText(resources.SupportNames[id]);
                amount = catalog.Support[id].Cost;
                bool equipped = hero.HasSupport((SupportAbility)id);
                available = equipped || amount <= hero.Capacity;
                PartyWidget icon = content["Icon"];
                if (equipped)
                {
                    long frame = progress.Ticks * 8 / Ff9Session.FieldTicksPerSecond % 7;
                    DrawPartyIcon(view, icon, $"skill_stone_gem_{frame:D2}", offset);
                }
                else
                {
                    windows.DrawPadded(batch, available ? "skill_stone_gem_slot" : "skill_stone_gem_null", view.Area(icon.Sprite.Bounds, offset));
                }
            }
            Color? color = available ? null : Color.Gray;
            DrawPartyLabel(view, content["Name"], label, color, offset);
            DrawPartyLabel(view, content["Amount"], magic && amount == 0 ? string.Empty : amount.ToString(), color, offset);
        }, visibleColumn: targeting ? menu.Cursor % 2 : null, stones: !magic && !items, source: menu.Page == PartyPage.ArrangeTarget ? menu.Cursor : null);
        if (targeting)
        {
            DrawPartyTargets(view, root, menu, session, keyboard, selected, members);
        }
        if (menu.Page == PartyPage.KeyItemDetails)
        {
            PartyWidget dialog = root["Key Item Detail Panel"];
            HudSprite paper = dialog["Background"].Sprite;
            worldButtons ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("Screen Button Atlas"));
            worldButtons.Draw(batch, paper.Sprite, view.Area(paper.Bounds));
            DrawPartyLabel(view, dialog["Title"], FieldMessages.PlainText(resources.ImportantItemNames[selected]), Color.White);
            HudLabel body = dialog["Description"].Label;
            DrawPartyMessage(view, progress, keyboard, body.Bounds, body.FontSize, resources.ImportantItemDescriptions[selected]);
            help = labels["KeyItem"];
        }
        if (menu.Page == PartyPage.Arrange)
        {
            PartyWidget dialog = root["Arrange Dialog"];
            DrawPartyFrame(view, dialog["Frame Background"]);
            IReadOnlyList<PartyWidget> choices = dialog["Text Panel"].Children;
            foreach (PartyWidget choice in choices)
            {
                DrawPartyLabel(view, choice);
            }
            DrawPartyPointer(view, view.Area(choices[menu.Cursor].Label.Bounds, new Point2(-20, 10)));
        }
        bool modal = menu.Page == PartyPage.KeyItemDetails || menu.ChocoboCallTicks > 0;
        DrawPartyCommands(view, root, menu, progress, keyboard, modal ? null : help, session.FieldMagicSealed);
        if (menu.ChocoboCallTicks > 0)
        {
            DrawPartyHelp(view, progress, keyboard, labels["UseChocoboItem"], Point2.Zero, 800);
        }
    }

    private void DrawPartyAbilityInfo(HudViewport view, PartyWidget root, PartyMember hero, GameProgress progress, bool magic, int selected, int? visibleColumn)
    {
        PartyWidget character = root["Character Panel"];
        DrawPartyFrame(view, character["Caption Background"]);
        DrawPartyFrame(view, character["Thin Background"]);
        if (visibleColumn != 1)
        {
            DrawPartyCharacter(view, character["Content"], progress, hero, targetStatuses: visibleColumn == 0 ? false : null, showStones: !magic);
            if (magic)
            {
                PartyWidget command = character["Command Panel"];
                DrawPartyFrame(view, command["Frame Background"]);
                if (selected >= 0)
                {
                    int id = hero.Commands.Skip(1).Take(2).FirstOrDefault(index => resources.Party.Commands[index] is { Type: 1 } action && action.Abilities.Contains(selected));
                    DrawPartyLabel(view, command["Name Text"], FieldMessages.PlainText(resources.CommandNames[id]));
                }
            }
        }
        PartyWidget info = root["Info Panel"];
        DrawPartyFrame(view, info["Frame Background"]);
        if (selected < 0 || visibleColumn == 0)
        {
            return;
        }
        int ability = magic ? selected : selected + resources.Party.Abilities.Length;
        if (hero.Learning(resources.Party, ability) is { Required: > 0 } skill)
        {
            PartyWidget ap = info["AP Panel"];
            DrawPartyLabel(view, ap["Label"]);
            DrawPartyLabel(view, ap["Colon"], ":");
            DrawPartyAp(view, ap["AP Bar"], skill, showText: !magic || (resources.Party.Abilities[selected].Type & 2) == 0);
        }
        PartyWidget equipment = info["Equipment Panel"];
        DrawPartyLabel(view, equipment["Label"]);
        DrawPartyLabel(view, equipment["Colon"], ":");
        int index = 0;
        foreach (int item in hero.Equipment)
        {
            if (item != 255 && resources.Party.Items[item].Abilities.Contains(ability))
            {
                DrawItemIcon(item, view.Area(equipment["Equipment List Panel"].Children[index++].Sprite.Bounds));
            }
        }
    }

    private void DrawPartyTargets(HudViewport view, PartyWidget root, PartyMenu menu, Ff9Session session, KeyboardInput keyboard, int selected, PartyMember[] members)
    {
        PartyWidget panel = root["Character Select Panel"];
        if (menu.Cursor % 2 == 1)
        {
            panel = panel.OppositeColumn;
        }
        DrawPartyFrame(view, panel["Frame Background"]);
        PartyCatalog catalog = resources.Party;
        BattleAttack? spell = menu.Page == PartyPage.MagicTarget ? catalog.Abilities[selected] : null;
        int effect = selected - (catalog.Items.Length - catalog.ItemEffects.Length);
        int display = spell?.SubWindow ?? ((uint)effect < catalog.ItemEffects.Length ? (int)(catalog.ItemEffects[effect].Command >> 5 & 7) : 0);
        GameProgress progress = session.Progress;
        int current = members[spell == null ? menu.Character : menu.Target].Slot;
        IReadOnlyList<PartyWidget> rows = panel["Content"].Children;
        for (int i = 0; i < progress.Party.Slots.Length; i++)
        {
            PartyWidget row = rows[i];
            if (row.Find("Spliter") is { } divider)
            {
                DrawPartyBorder(view, divider);
            }
            int slot = progress.Party.Slots[i];
            if (slot < 0)
            {
                continue;
            }
            PartyMember target = progress.Party.FieldMember(slot);
            bool active = slot == current || spell != null && menu.AllTargets;
            if (active)
            {
                DrawPartyHighlight(view, row, false);
            }
            bool available = spell == null ? PartyMenu.CanUseItem(selected, catalog, target) : FieldMagic.CanTarget(catalog, spell, target);
            DrawPartyCharacter(view, row["Content"], progress, target, available, targetStatuses: display is 3 or 4);
            if (active)
            {
                DrawPartyPointer(view, view.Area(row["Highlight"].Sprite.Bounds));
            }
        }
        if (spell != null && members.Length > 1 && FieldMagic.CanSplit(spell))
        {
            PartyWidget all = panel["All Target Button"];
            if (menu.AllTargets)
            {
                DrawPartyHighlight(view, all, false);
            }
            DrawPartyLabel(view, all["Name"], $"{ButtonLabel(keyboard, "SQUARE")}  {resources.InterfaceText["AllTarget"]}");
        }
    }
}
