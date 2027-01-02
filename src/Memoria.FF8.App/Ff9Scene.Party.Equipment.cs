using System.Buffers.Binary;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private void DrawPartyEquipment(HudViewport view, PartyMenu menu, Ff9Session session, KeyboardInput keyboard)
    {
        GameProgress progress = session.Progress;
        PartyMember[] members = PartyMenu.Members(progress);
        PartyMember hero = members[menu.Character];
        bool status = menu.Page == PartyPage.Status;
        PartyWidget root = resources.PartyHud(status ? "Status Container" : "Equip Container");
        DrawPartyTitle(view, root);
        PartyWidget panel = root[status ? "Status Panel" : "Character Panel"];
        DrawPartyFrame(view, panel[status ? "Frame Background" : "Caption Background"]);
        PartyWidget character = panel["Character Info Panel"];
        foreach (PartyWidget node in character.Children)
        {
            if (node.Name == "Thin Background")
            {
                DrawPartyFrame(view, node);
            }
            else if (node.Name == "Spliter")
            {
                DrawPartyBorder(view, node);
            }
        }
        DrawPartyCharacter(view, character["Content"], progress, hero);
        if (menu.StatusSheet == 0 && menu.Page != PartyPage.Equipment && members.Count(menu.CanSelect) > 1)
        {
            DrawPartyArrows(view, character);
        }
        if (status)
        {
            DrawPartyStats(view, panel["Stats Info Panel"], hero, null);
            DrawPartyStatus(view, root, hero, session, keyboard);
            for (int page = 1; page <= menu.StatusSheet && !hero.IsGuest; page++)
            {
                DrawStatusAbilities(view, root, hero, page, page == menu.StatusSheet);
            }
            DrawPartyControls(view, root, keyboard, progress, menu.HelpVisible ? resources.InterfaceText["StatusDetailHelp"] : null, showHelp: menu.HelpVisible);
            return;
        }

        PartyCatalog catalog = resources.Party;
        bool choosing = menu.Page == PartyPage.Equipment;
        bool removing = menu.Subcommand == 2;
        bool previewRemoval = removing && menu.Page == PartyPage.Gear && menu.CanRemove(progress, hero);
        int[] options = choosing ? menu.Choices(catalog, progress) : [];
        int selected = choosing ? options[menu.Cursor] : hero.Equipment[menu.Slot];
        PartyMember? preview = choosing && selected != 255 || previewRemoval ? hero.PreviewEquipment(catalog, menu.Slot, previewRemoval ? 255 : selected, BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals)) : null;
        DrawPartyStats(view, panel["Stats Info Panel"], hero, preview);
        PartyWidget gear = root["Equipment Part Panel"];
        if (choosing)
        {
            string[] captions = ["WeaponCaption", "HeadCaption", "WristCaption", "ArmorCaption", "AccessoryCaption"];
            DrawPartyCells(view, root["Equipment Selection List"], options.Length, menu.Cursor, true, (cell, index, offset) =>
            {
                int item = options[index];
                if (item == 255)
                {
                    return;
                }
                DrawItemIcon(item, view.Area(cell["Equipment Icon"].Sprite.Bounds, offset));
                DrawPartyLabel(view, cell["Value"], progress.ItemCount(item).ToString(), offset: offset);
                DrawPartyLabel(view, cell["Equipment Name"], ItemName(item), offset: offset);
            }, resources.InterfaceText[captions[menu.Slot]]);
        }
        else
        {
            DrawPartyFrame(view, gear["Frame Background"]);
            for (int i = 0; i < hero.Equipment.Length; i++)
            {
                PartyWidget row = gear["Content"].Children[i];
                if (menu.Page == PartyPage.Gear && i == menu.Slot)
                {
                    DrawPartyHighlight(view, row, true);
                }
                if (row.Find("Spliter") is { } divider)
                {
                    DrawPartyBorder(view, divider);
                }
                DrawPartyGear(view, row, hero.Equipment[i], i, removing && i == 0);
            }
        }

        PartyWidget ability = root["Ability Panel"];
        DrawPartyFrame(view, ability["Caption Background"]);
        if (menu.Page == PartyPage.EquipCommands)
        {
            string key = menu.Subcommand switch
            {
                0 => "EquipDetailHelp",
                1 => "OptimizeHelp",
                _ => "OffEquipmentHelp"
            };
            DrawPartyCommands(view, root, menu, progress, keyboard, resources.InterfaceText[key]);
            return;
        }
        DrawPartyBorder(view, ability["Spliter"]);
        DrawPartyGear(view, ability["Equipment Part Panel"], selected, menu.Slot);
        PartyLearning[] learning = PartyMenu.EquipmentAbilities(catalog, hero, selected);
        for (int i = 0; i < learning.Length; i++)
        {
            DrawPartyLearning(view, ability["Ability List Panel"].Children[i], hero, learning[i], learning[i].Required > 0);
        }
        string? help = selected != 255 ? resources.ItemHelp[selected] : choosing ? null : resources.InterfaceText["NoEquipHelp"];
        DrawPartyCommands(view, root, menu, progress, keyboard, help);
    }

    private void DrawPartyGear(HudViewport view, PartyWidget row, int item, int slot, bool disabled = false)
    {
        Color? color = disabled ? new Color(144, 144, 144) : null;
        IconSheet().DrawPadded(batch, $"icon_equip_{slot}", view.Area(row["Part Icon"].Sprite.Bounds), disabled ? 0.5f : 1f);
        DrawPartyLabel(view, row["Colon"], ":", color);
        if (item != 255)
        {
            Rectangle area = view.Area(row["Equipment Icon"].Sprite.Bounds);
            if (disabled)
            {
                IconSheet().Draw(batch, $"item{resources.Party.Items[item].Shape:D2}_15", area, opacity: 0.5f);
            }
            else
            {
                DrawItemIcon(item, area);
            }
            DrawPartyLabel(view, row["Equipment Text"], ItemName(item), color);
        }
    }

    private void DrawPartyStats(HudViewport view, PartyWidget stats, PartyMember hero, PartyMember? preview)
    {
        if (stats.Find("Thin Background") is { } frame)
        {
            DrawPartyFrame(view, frame);
        }
        int index = 0;
        foreach (PartyWidget row in stats.Children)
        {
            if (row.Name != "Stats Panel")
            {
                continue;
            }
            DrawPartyLabel(view, row["Stats"]);
            if (row.Find("Colon") is { } colon)
            {
                DrawPartyLabel(view, colon, ":");
            }
            int value = Read(hero);
            DrawPartyLabel(view, row["Value"], value.ToString());
            if (preview != null)
            {
                int next = Read(preview);
                HudSprite arrow = row["Arrow Icon"].Sprite;
                IconSheet().DrawPadded(batch, arrow.Sprite, view.Area(arrow.Bounds), next == value ? 180f / 255 : 1f);
                DrawPartyLabel(view, row["New Value"], next.ToString(), next == value ? Color.White : next < value ? new Color(208, 96, 80) : new Color(120, 200, 64));
            }
            index++;
        }

        int Read(PartyMember member) => index switch
        {
            0 => member.Dexterity,
            1 => member.Strength,
            2 => member.Magic,
            3 => member.Spirit,
            4 => member.Attack,
            5 => member.Defense,
            6 => member.Evasion,
            7 => member.MagicDefense,
            8 => member.MagicEvasion,
            _ => throw new InvalidDataException("Unknown party statistic.")
        };
    }

    private void DrawPartyStatus(HudViewport view, PartyWidget root, PartyMember hero, Ff9Session session, KeyboardInput keyboard)
    {
        PartyWidget panel = root["Status Panel"];
        PartyWidget info = panel["EXP and Trance Info Panel"];
        DrawPartyFrame(view, info["Thin Background"]);
        if (session.Machine.Globals[16] != 0 && (hero.Category & 16) == 0 && !hero.IsGuest)
        {
            PartyWidget trance = info["Trance Panel"];
            DrawPartyLabel(view, trance["Label"]);
            DrawPartyLabel(view, trance["Colon"], ":");
            PartyWidget gauge = trance["Trance Bar"];
            DrawBarLayer(view, gauge["Background"]);
            DrawBarLayer(view, gauge["Foreground"], hero.Trance / 256f);
            DrawBarLayer(view, gauge);
        }
        PartyWidget exp = info["EXP Panel"];
        DrawPartyLabel(view, exp["Label"], resources.InterfaceText["EXP"]);
        DrawPartyLabel(view, exp["Colon"], ":");
        DrawPartyLabel(view, exp["Value"], hero.Experience.ToString());
        if (!hero.IsGuest)
        {
            PartyWidget next = info["Next LV Panel"];
            HudLabel label = next["Label"].Label;
            DrawPartyMessage(view, session.Progress, keyboard, label.Bounds, label.FontSize, resources.InterfaceText["NextLevel"]);
            DrawPartyLabel(view, next["Colon"], ":");
            int[] levels = resources.Party.Experience;
            int remaining = hero.Level < levels.Length ? Math.Max(0, levels[hero.Level] - hero.Experience) : 0;
            DrawPartyLabel(view, next["Value"], remaining.ToString());
        }

        PartyWidget gear = panel["Equipment Panel"];
        DrawPartyFrame(view, gear["Thin Background"]);
        if (hero.IsGuest)
        {
            return;
        }
        for (int i = 0; i < hero.Equipment.Length; i++)
        {
            DrawPartyGear(view, gear.Children[i], hero.Equipment[i], i);
        }

        PartyWidget commands = root["Command Panel"];
        DrawPartyFrame(view, commands["Frame Background"]);
        for (int i = 0; i < hero.Commands.Length; i++)
        {
            DrawPartyLabel(view, commands.Children[i], FieldMessages.PlainText(resources.CommandNames[hero.Commands[i]]));
        }
    }

    private void DrawPartyArrows(HudViewport view, PartyWidget character)
    {
        DrawPartyIcon(view, character["Arrow"]["Back"]);
        DrawPartyIcon(view, character["Arrow"]["Forward"]);
    }

    private void DrawStatusAbilities(HudViewport view, PartyWidget root, PartyMember hero, int page, bool top)
    {
        PartyAbility[] skills = resources.Party.Learnable.ElementAtOrDefault(hero.MenuType) ?? [];
        PartyWidget sheet = root[$"Ability Detail No{page} Panel"];
        PartyWidget frame = sheet["Frame Background"];
        DrawPartyFrame(view, frame, showCaptions: top);
        if (!top)
        {
            DrawPartyLabel(view, frame["Caption"]);
        }
        IReadOnlyList<PartyWidget> rows = sheet["Content"].Children;
        int first = (page - 1) * rows.Count;
        for (int i = 0; i < rows.Count && first + i < skills.Length; i++)
        {
            int id = skills[first + i].Id;
            if (hero.Learning(resources.Party, id) is { } skill && (!hero.UsesAbilityPoints || skill.Points > 0))
            {
                DrawPartyLearning(view, rows[i], hero, skill);
            }
        }
    }

    private void DrawPartyLearning(HudViewport view, PartyWidget cell, PartyMember hero, PartyLearning skill, bool available = true)
    {
        int firstSupport = resources.Party.Abilities.Length;
        bool support = skill.Ability >= firstSupport;
        int id = support ? skill.Ability - firstSupport : skill.Ability;
        string name = support ? resources.SupportNames[id] : resources.AbilityNames[id];
        if (!available)
        {
            DrawPartyIcon(view, cell["Icon"], support ? "skill_stone_null" : "ability_stone_null");
            DrawPartyLabel(view, cell["Name"], FieldMessages.PlainText(name), new Color(144, 144, 144));
            return;
        }
        string icon = support ? hero.HasSupport((SupportAbility)id) ? "skill_stone_on" : "skill_stone_off" : "ability_stone";
        DrawPartyIcon(view, cell["Icon"], icon);
        DrawPartyLabel(view, cell["Name"], FieldMessages.PlainText(name));
        DrawPartyAp(view, cell["AP Bar"], skill, support || (resources.Party.Abilities[id].Type & 2) == 0);
    }

    private void DrawPartyAp(HudViewport view, PartyWidget bar, PartyLearning skill, bool showText = true)
    {
        bool complete = skill.Required == 0 || skill.Mastered;
        DrawBarLayer(view, bar["Background"]);
        DrawBarLayer(view, bar["Foreground"], complete ? 1f : (float)skill.Points / skill.Required, complete ? "ap_bar_complete" : "ap_bar_progress");
        DrawBarLayer(view, bar);
        if (complete)
        {
            DrawBarLayer(view, bar["AP Master Icon Panel"]);
            return;
        }
        if (!showText)
        {
            return;
        }
        PartyWidget values = bar["AP Text Panel"];
        DrawPartyLabel(view, values["AP Text"], skill.Points.ToString());
        DrawPartyLabel(view, values["Slash"], "/");
        DrawPartyLabel(view, values["AP Max Text"], skill.Required.ToString());
    }

    private void DrawBarLayer(HudViewport view, PartyWidget layer, float fill = 1, string? name = null)
    {
        HudSprite sprite = layer.Sprite;
        general.Draw(batch, name ?? sprite.Sprite, view.Area(sprite.Bounds), fill);
    }
}
