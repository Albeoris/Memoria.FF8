using Memoria.FF8.GameUi;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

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
        namingCanvas?.SetBorrowedHostImage(0, null);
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

    private void DrawParty(PartyMenu menu, Ff9Session session, Rectangle bounds, float size, int margin, string confirm, string cancel, string toggle)
    {
        GameProgress progress = session.Progress;
        Rectangle panel = bounds;
        panel.Inflate(-margin * 2, -margin * 2);
        int row = Math.Min((int)Math.Ceiling(size * 1.5f), (panel.Height - margin * 2) / 16);
        size = Math.Min(size, row / 1.45f);
        if (panel.Width < 8 * margin || row < margin)
        {
            return;
        }
        PartyMember[] members = PartyMenu.Members(progress);
        PartyMember member = members[menu.Character];
        Rectangle footer = new(panel.Left, panel.Bottom - 3 * row, panel.Width, 3 * row);
        int height = footer.Top - panel.Top;
        int split = panel.Left + panel.Width * 2 / 3;
        Rectangle left = new(panel.Left, panel.Top, split - panel.Left, height);
        Rectangle right = new(split, panel.Top, panel.Right - split, height);
        Panel(footer);
        Panel(right);
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        string hint = $"{confirm}  {labels["Select"]}     {cancel}  {labels["Cancel"]}";
        (string time, Color timeColor) = PartyClock(progress.PlayTicks);
        DrawStat("icon_time", time, size, right.Left + margin * 2, footer.Top + margin, footer.Right - margin, timeColor, footer);
        DrawStat("icon_gil", $"{progress.Gil:N0}", size, right.Left + margin * 2, footer.Top + margin + row, footer.Right - margin, Accent, footer);

        bool magic = menu.Page is PartyPage.Magic or PartyPage.MagicTarget;
        bool targeting = magic || menu.Page is PartyPage.Inventory or PartyPage.Target;
        bool browsing = targeting || menu.Page == PartyPage.Equipment;
        int[] options = browsing || menu.Page == PartyPage.Support ? menu.Choices(resources.Party, progress) : [];
        int selected = options.Length == 0 ? 255 : options[menu.Cursor];
        if (menu.Page is PartyPage.Gear or PartyPage.Equipment)
        {
            int gear = menu.Page == PartyPage.Gear ? member.Equipment[menu.Slot] : selected;
            PartyLearning[] abilities = PartyMenu.EquipmentAbilities(resources.Party, member, gear);
            right = DrawLearning(right, abilities, member.UsesAbilityPoints, row, margin, size);
        }
        else if (magic || menu.Page == PartyPage.Support)
        {
            int ability = magic ? selected : selected + resources.Party.Abilities.Length;
            if (member.Learning(resources.Party, ability) is { Required: > 0 } learning)
            {
                right = DrawLearning(right, [learning], true, row, margin, size);
            }
        }

        if (menu.Page == PartyPage.Support)
        {
            hint = FieldMessages.PlainText(resources.SupportHelp.ElementAtOrDefault(selected) ?? resources.SupportNames[selected]);
            Panel(left);
            Portrait(left, member, false);
            int top = left.Top + row * 4;
            int count = Math.Max(1, (left.Bottom - top - margin) / row);
            int first = Math.Clamp(menu.Cursor - count / 2, 0, Math.Max(0, options.Length - count));
            for (int i = first; i < Math.Min(options.Length, first + count); i++)
            {
                int id = options[i];
                int cost = resources.Party.Support[id].Cost;
                bool enabled = member.HasSupport((SupportAbility)id);
                bool active = menu.Cursor == i;
                int y = top + row * (i - first);
                Color color = !enabled && cost > member.Capacity ? Color.Gray : active ? Accent : Color.White;
                if (active)
                {
                    Highlight(new Rectangle(left.Left, y, left.Width, row));
                    general.Draw(batch, "cursor_hand_choice", new Rectangle(left.Left - margin, y, 3 * margin, 2 * margin));
                }
                IconSheet().Draw(batch, enabled ? "skill_stone_on" : "skill_stone_off", new Rectangle(left.Left + 2 * margin, y, row, row));
                string label = FieldMessages.PlainText(resources.SupportNames[id]);
                DrawPartyLine(label, size, left.Left + 3 * margin + row, y, left.Right - row * 2 - margin, color, left);
                text.DrawLineClipped(batch, cost.ToString(), size, new Vector2(left.Right - row * 2, y), color, left);
            }
            Row(right, 0, labels["Ability"], true);
            IconSheet().Draw(batch, "ability_stone", new Rectangle(right.Left + margin * 2, right.Top + margin + 2 * row, row, row));
            DrawPartyLine($"{member.Capacity}/{member.MaxCapacity}", size * 0.9f, right.Left + 3 * margin + row, right.Top + margin + 2 * row, right.Right - margin, Accent, right);
            string actionLabel = labels[member.HasSupport((SupportAbility)selected) ? "OffEquipment" : "EquipAbility"];
            Row(right, 4, $"{confirm}  {actionLabel}", false, 0.8f);
            Row(right, 5, $"{cancel}  {labels["Cancel"]}", false, 0.8f);
        }
        else if (browsing)
        {
            int count = Math.Max(1, (right.Height - margin * 2) / row);
            int first = Math.Clamp(menu.Cursor - count / 2, 0, Math.Max(0, options.Length - count));
            for (int i = first; i < Math.Min(options.Length, first + count); i++)
            {
                int item = options[i];
                bool canUse = !targeting || members.Any(hero => CanTarget(item, hero));
                if (magic)
                {
                    BattleAttack spell = resources.Party.Abilities[item];
                    string label = FieldMessages.PlainText(resources.AbilityNames[item]);
                    int cost = FieldMagic.Cost(spell, session.HighSpellCost);
                    Row(right, i - first, label, menu.Cursor == i, 0.81f, canUse, $"{cost} {labels["MPCaption"]}");
                }
                else
                {
                    string description = item == 255 ? labels["OffEquipment"] : ItemName(item);
                    string? countText = item == 255 ? null : $"×{progress.ItemCount(item)}";
                    Row(right, i - first, description, menu.Cursor == i, 0.81f, canUse, countText, item);
                }
            }
            if (magic)
            {
                hint = FieldMessages.PlainText(resources.AbilityHelp[selected]);
                if (menu.Page == PartyPage.MagicTarget && FieldMagic.CanSplit(resources.Party.Abilities[selected]))
                {
                    hint = $"{toggle}  {resources.InterfaceText["BattleTargetHelpAll"]}    {hint}";
                }
            }
            else if (selected != 255)
            {
                hint = FieldMessages.PlainText(resources.ItemHelp[selected]);
            }
        }
        else
        {
            foreach (PartyAction action in Enum.GetValues<PartyAction>())
            {
                string key = action switch
                {
                    PartyAction.Equipment => "Equip",
                    PartyAction.Row => "Order",
                    PartyAction.Support => "Ability",
                    _ => action.ToString()
                };
                Row(right, (int)action, resources.InterfaceText[key], menu.Action == action);
            }
        }
        Rectangle help = new(footer.Left + margin, footer.Top + margin / 2, left.Width - 2 * margin, footer.Height - margin);
        text.DrawWrappedClipped(batch, hint, size * 0.8f, new Vector2(help.Left, help.Top), help.Width, Color.White, help);

        if (menu.Page == PartyPage.Support)
        {
            return;
        }
        if (menu.Page is PartyPage.Gear or PartyPage.Equipment or PartyPage.Status)
        {
            Panel(left);
            Portrait(left, member, false);
            int top = left.Top + row * 4;
            Rectangle list = new(left.Left, top, left.Width, left.Bottom - top);
            string[] equipment = ["WeaponCaption", "HeadCaption", "WristCaption", "ArmorCaption", "AccessoryCaption"];
            for (int i = 0; i < member.Equipment.Length; i++)
            {
                bool active = menu.Page != PartyPage.Status && menu.Slot == i;
                Row(list, i, labels[equipment[i]], active, 0.78f);
                int item = member.Equipment[i];
                string name = item == 255 ? "—" : ItemName(item);
                int x = list.Left + (int)(list.Width * 0.42f);
                int y = list.Top + margin + row * i;
                DrawItemIcon(item, new Rectangle(x, y, row, row));
                DrawPartyLine(name, size * 0.87f, x + row, y, list.Right - margin, active ? Accent : Color.White, list);
            }
            Row(list, 6, $"{labels["AttackStats"]}  {member.Attack}     {labels["DefenseStats"]}  {member.Defense}     {labels["Evade"]}  {member.Evasion}", false, 0.86f);
            Row(list, 7, $"{labels["Magic"]}  {member.Magic}     {labels["MagicDef"]}  {member.MagicDefense}     {labels["MagicEva"]}  {member.MagicEvasion}", false, 0.86f);
            Row(list, 8, $"{labels["Speed"]}  {member.Dexterity}     {labels["Strength"]}  {member.Strength}     {labels["Spirit"]}  {member.Spirit}", false, 0.86f);
        }
        else
        {
            int card = left.Height / 4;
            for (int i = 0; i < members.Length; i++)
            {
                Rectangle box = new(left.Left, left.Top + card * i, left.Width, card);
                Panel(box);
                bool active = menu.Page == PartyPage.MagicTarget ? menu.AllTargets || menu.Target == i : menu.Character == i && menu.Page is PartyPage.Character or PartyPage.Target or PartyPage.Magic;
                Portrait(box, members[i], active);
            }
        }

        void Portrait(Rectangle box, PartyMember hero, bool active)
        {
            if (active)
            {
                Highlight(box);
            }
            int faceHeight = Math.Min(4 * row, box.Height) - margin * 2;
            Rectangle portrait = DrawPortrait(hero, box.Left + 2 * margin, box.Top + margin, faceHeight);
            int x = portrait.Right + margin;
            int y = box.Top + margin;
            string name = GuestName?.Invoke(hero) ?? progress.CharacterName(resources, hero);
            if (active)
            {
                general.Draw(batch, "cursor_hand_choice", new Rectangle(box.Left - margin, box.Top + row, 4 * margin, 2 * margin));
            }
            bool eligible = targeting ? CanTarget(selected, hero) : menu.Page != PartyPage.Character || menu.CanSelect(hero);
            Color color = !eligible || !targeting && hero.Hp == 0 ? Color.Gray : active ? Accent : Color.White;
            int edge = box.Right - margin;
            int statusY = targeting ? y + 2 * row : y;
            int iconHeight = Math.Min(row - margin / 2, box.Bottom - statusY - margin / 3);
            if (hero.Hp == 0)
            {
                AddStatus(general, "text_ko");
            }
            IReadOnlyList<int> icons = resources.Catalog.PartyStatusIcons;
            for (int bit = icons.Count - 1; bit >= 0; bit--)
            {
                if ((hero.Status & (1 << bit)) != 0)
                {
                    var (sheet, sprite) = InlineSprite(icons[bit]);
                    AddStatus(sheet, sprite);
                }
            }

            string formation = targeting ? "" : PartyRowLabel(resources.Language, hero.Row);
            int level = x + (box.Right - margin - x) / 3;
            DrawPartyLine(name, size, x, y, level - margin / 2, color, box);
            DrawStat(labels["LvIcon"], $"{hero.Level}    {formation}", size, level, y, targeting ? box.Right - margin : edge, color, box);
            int mp = x + (box.Right - margin - x) / 2;
            DrawStat(labels["HpIcon"], $"{hero.Hp}/{hero.MaxHp}", size * 0.94f, x, y + row, mp - margin / 2, color, box);
            if (!hero.IsGuest || hero.MaxMp > 0)
            {
                DrawStat(labels["MpIcon"], $"{hero.Mp}/{hero.MaxMp}", size * 0.94f, mp, y + row, box.Right - margin, color, box);
            }
            if (targeting)
            {
                string answer = labels[eligible ? "Yes" : "No"];
                DrawPartyLine($"{labels["UseAbility"]}   {answer}", size * 0.83f, x, statusY, edge, eligible ? Accent : Color.LightGray, box);
            }
            else
            {
                int position = x + (box.Right - margin - x) / 2;
                int iconSize = row * 2 / 3;
                DrawPartyLine($"{labels["EXP"]}   {hero.Experience}", size * 0.8f, x, y + 2 * row, position - margin, Accent, box);
                if (!hero.IsGuest)
                {
                    IconSheet().Draw(batch, "ability_stone", new Rectangle(position, y + 2 * row, iconSize, iconSize));
                    DrawPartyLine($"{hero.Capacity}/{hero.MaxCapacity}", size * 0.8f, position + iconSize + margin / 2, y + 2 * row, box.Right - margin, Accent, box);
                }
            }

            void AddStatus(UnitySpriteSheet sheet, string sprite)
            {
                int iconWidth = sheet.WidthForHeight(sprite, iconHeight);
                sheet.Draw(batch, sprite, new Rectangle(edge - iconWidth, statusY, iconWidth, iconHeight));
                edge -= iconWidth + margin / 3;
            }
        }

        bool CanTarget(int action, PartyMember hero)
        {
            if (!magic)
            {
                return PartyMenu.CanUseItem(action, resources.Party, hero);
            }

            BattleAttack spell = resources.Party.Abilities[action];
            return FieldMagic.CanCast(member, spell, session.HighSpellCost) && FieldMagic.CanTarget(resources.Party, spell, hero);
        }

        void Row(Rectangle box, int index, string label, bool active, float scale = 1, bool enabled = true, string? value = null, int item = 255)
        {
            int y = box.Top + margin + row * index;
            int x = box.Left + (box == right ? margin : 0);
            if (active)
            {
                Highlight(new Rectangle(box.Left, y, box.Width, row));
                general.Draw(batch, "cursor_hand_choice", new Rectangle(x - margin, y, 3 * margin, 2 * margin));
            }
            if (item != 255)
            {
                DrawItemIcon(item, new Rectangle(x + margin * 2, y, row, row));
                x += row;
            }
            Color color = !enabled ? Color.Gray : active ? Accent : Color.White;
            if (value != null)
            {
                int width = (int)Math.Ceiling(text.MeasureWrapped(value, size * scale, box.Width).X);
                text.DrawLineClipped(batch, value, size * scale, new Vector2(box.Right - margin - width, y), color, box);
                box.Width -= width + 2 * margin;
            }
            DrawPartyLine(label, size * scale, x + margin * 2, y, box.Right - margin, color, box);
        }
    }

    private Rectangle DrawLearning(Rectangle right, PartyLearning[] abilities, bool showPoints, int row, int margin, float size)
    {
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        int rows = Math.Max(1, abilities.Length);
        int top = right.Bottom - margin - (rows + 1) * row;
        int x = right.Left + margin;
        int edge = right.Right - margin;
        if (top < right.Top + 6 * row + 2 * margin)
        {
            return right;
        }

        Rectangle area = new(x, top, edge - x, (rows + 1) * row);
        right.Height = top - right.Top;
        string heading = labels["AbilityCaption"];
        if (showPoints)
        {
            string points = labels["AP"];
            int start = edge - (int)Math.Ceiling(text.MeasureWrapped(points, size * 0.8f, area.Width).X);
            text.DrawLineClipped(batch, points, size * 0.8f, new Vector2(start, top), Accent, area);
            DrawPartyLine(heading, size * 0.8f, x, top, start - margin, Accent, area);
        }
        else
        {
            DrawPartyLine(heading, size * 0.8f, x, top, edge, Accent, area);
        }
        if (abilities.Length == 0)
        {
            DrawPartyLine("—", size, x, top + row, edge, Color.LightGray, area);
        }
        int firstSupport = resources.Party.Abilities.Length;
        foreach (PartyLearning skill in abilities)
        {
            top += row;
            int boundary = edge;
            Color color = skill.Mastered ? Accent : Color.White;
            string name = skill.Ability < firstSupport ? resources.AbilityNames[skill.Ability] : resources.SupportNames[skill.Ability - firstSupport];
            if (skill.Required > 0)
            {
                int width = Math.Min(row * 3, area.Width * 2 / 5);
                boundary -= width;
                string progressText = $"{skill.Points}/{skill.Required}";
                int measured = (int)Math.Ceiling(text.MeasureWrapped(progressText, size * 0.75f, float.PositiveInfinity).X);
                DrawPartyLine(progressText, size * 0.75f, Math.Max(boundary, edge - measured), top, edge, color, area);
                int height = Math.Max(2, row / 5);
                Rectangle gauge = new(boundary, top + row - height - 1, width, height);
                general.Draw(batch, "ap_bar_bg", gauge);
                general.Draw(batch, skill.Mastered ? "ap_bar_complete" : "ap_bar_progress", gauge, (float)skill.Points / skill.Required);
                general.Draw(batch, "ap_bar_frame", gauge);
                boundary -= margin / 2;
            }
            DrawPartyLine(FieldMessages.PlainText(name), size * 0.8f, x, top, boundary, color, area);
        }
        return right;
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
