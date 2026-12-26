using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private UnitySpriteSheet? faces;

    private void DrawSelection(PartySelection selection, GameProgress progress, Rectangle bounds, float size, int margin, string confirm, string cancel)
    {
        bounds.Inflate(-margin, -margin);
        int width = bounds.Width / 3;
        int row = bounds.Height / 5;
        if (width <= 4 * margin || row <= 3 * margin)
        {
            return;
        }
        faces ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("Face Atlas"));
        for (int i = 0; i < selection.Slots.Length; i++)
        {
            int column = i / PartySelection.PartySize;
            Rectangle box = new(bounds.Left + column * width, bounds.Top + i % PartySelection.PartySize * row, width, row);
            Panel(box, margin);
            int slot = selection.Slots[i];
            if (slot >= 0)
            {
                PartyMember hero = progress.Party.Members[slot];
                string sprite = resources.Catalog.Portraits[hero.SerialId];
                int height = Math.Min(row - 2 * margin, width / 3);
                Rectangle portrait = new(box.Left + margin, box.Top + margin, faces.WidthForHeight(sprite, height), height);
                faces.Draw(batch, sprite, portrait);
                string name = progress.CharacterName(resources, hero);
                Color color = selection.Fixed(slot) ? Color.Gray : i == selection.Cursor || i == selection.Picked ? Accent : Color.White;
                text.DrawLineClipped(batch, name, size, new Vector2(portrait.Right + margin, portrait.Top), color, box);
                text.DrawLineClipped(batch, $"HP {hero.Hp}/{hero.MaxHp}", size * 0.8f, new Vector2(portrait.Right + margin, box.Center.Y), color, box);
            }
            if (selection.Cursor == i || selection.Picked == i)
            {
                general.Draw(batch, "cursor_hand_choice", new Rectangle(box.Left - margin, box.Center.Y - margin, margin * 3, margin * 2));
            }
        }

        Rectangle footer = new(bounds.Left, bounds.Top + row * 4, width * 3, row);
        Panel(footer, margin);
        string finish = selection.Picked.HasValue ? "Cancel" : selection.CanAccept(progress.Party) ? "Finish" : "Choose a party able to fight";
        text.DrawLineClipped(batch, $"Party  ·  {selection.Required} required", size, new Vector2(footer.Left + margin, footer.Top + margin), Accent, footer);
        text.DrawLineClipped(batch, "Reserves", size, new Vector2(footer.Left + width + margin, footer.Top + margin), Accent, footer);
        text.DrawLineClipped(batch, $"{confirm}  Select or swap     {cancel}  {finish}", size * 0.9f, new Vector2(footer.Left + margin, footer.Center.Y), Color.White, footer);
    }

    private void DrawParty(PartyMenu menu, Ff9Session session, Rectangle bounds, float size, int margin, string confirm, string cancel, string toggle)
    {
        GameProgress progress = session.Progress;
        int row = (int)Math.Ceiling(size * 1.5f);
        Rectangle panel = bounds;
        panel.Inflate(-margin * 2, -margin * 2);
        if (panel.Width < 8 * margin || panel.Height < 8 * row)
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
        Panel(footer, margin);
        Panel(right, margin);
        string hint = $"{confirm}  Select     {cancel}  Back";
        string funds = $"{progress.Gil:N0} Gil";
        text.DrawLineClipped(batch, funds, size, new Vector2(right.Left + margin * 2, footer.Top + margin), Accent, footer);

        bool magic = menu.Page is PartyPage.Magic or PartyPage.MagicTarget;
        bool browsing = magic || menu.Page is PartyPage.Inventory or PartyPage.Target or PartyPage.Equipment;
        if (menu.Page == PartyPage.Support)
        {
            int[] skills = menu.Choices(resources.Party, progress);
            int selected = skills[menu.Cursor];
            hint = FieldMessages.PlainText(resources.SupportHelp.ElementAtOrDefault(selected) ?? resources.SupportNames[selected]);
            Panel(left, margin);
            Portrait(left, member, false);
            int top = left.Top + row * 4;
            int count = Math.Max(1, (left.Bottom - top - margin) / row);
            int first = Math.Clamp(menu.Cursor - count / 2, 0, Math.Max(0, skills.Length - count));
            for (int i = first; i < Math.Min(skills.Length, first + count); i++)
            {
                int id = skills[i];
                int cost = resources.Party.Support[id].Cost;
                bool enabled = member.HasSupport((SupportAbility)id);
                bool active = menu.Cursor == i;
                int y = top + row * (i - first);
                Color color = !enabled && cost > member.Capacity ? Color.Gray : active ? Accent : Color.White;
                if (active)
                {
                    general.Draw(batch, "cursor_hand_choice", new Rectangle(left.Left - margin, y, 3 * margin, 2 * margin));
                }
                IconSheet().Draw(batch, enabled ? "skill_stone_on" : "skill_stone_off", new Rectangle(left.Left + 2 * margin, y, row, row));
                string label = FieldMessages.PlainText(resources.SupportNames[id]);
                text.DrawLineClipped(batch, label, size, new Vector2(left.Left + 3 * margin + row, y), color, left);
                text.DrawLineClipped(batch, cost.ToString(), size, new Vector2(left.Right - row * 2, y), color, left);
            }
            Row(right, 0, "Support", true);
            Row(right, 2, $"Stones   {member.Capacity}/{member.MaxCapacity}", false, 0.9f);
            Row(right, 4, member.HasSupport((SupportAbility)selected) ? $"{confirm}  Disable" : $"{confirm}  Enable", false, 0.8f);
            Row(right, 5, $"{cancel}  Back", false, 0.8f);
        }
        else if (browsing)
        {
            int[] options = menu.Choices(resources.Party, progress);
            int count = Math.Max(1, (right.Height - margin * 2) / row);
            int first = Math.Clamp(menu.Cursor - count / 2, 0, Math.Max(0, options.Length - count));
            for (int i = first; i < Math.Min(options.Length, first + count); i++)
            {
                int item = options[i];
                if (magic)
                {
                    BattleAttack spell = resources.Party.Abilities[item];
                    string label = FieldMessages.PlainText(resources.AbilityNames[item]);
                    int cost = FieldMagic.Cost(spell, session.HighSpellCost);
                    Row(right, i - first, label, menu.Cursor == i, 0.81f, FieldMagic.CanCast(member, spell, session.HighSpellCost), $"{cost} MP");
                }
                else
                {
                    string description = item == 255 ? "Remove" : $"{ItemName(item)}  ×{progress.ItemCount(item)}";
                    Row(right, i - first, description, menu.Cursor == i, 0.81f);
                }
            }
            int selected = options[menu.Cursor];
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
            Panel(left, margin);
            Portrait(left, member, false);
            int top = left.Top + row * 4;
            Rectangle list = new(left.Left, top, left.Width, left.Bottom - top);
            string[] labels = ["Weapon", "Head", "Wrist", "Armor", "Accessory"];
            for (int i = 0; i < member.Equipment.Length; i++)
            {
                bool active = menu.Page != PartyPage.Status && menu.Slot == i;
                Row(list, i, labels[i], active, 0.87f);
                int item = member.Equipment[i];
                string name = item == 255 ? "—" : ItemName(item);
                text.DrawLineClipped(batch, name, size * 0.87f, new Vector2(list.Left + list.Width * 0.42f, list.Top + margin + row * i), active ? Accent : Color.White, list);
            }
            Row(list, 6, $"Attack  {member.Attack}     Defense  {member.Defense}     Evade  {member.Evasion}", false, 0.86f);
            Row(list, 7, $"Magic  {member.Magic}     M.Def  {member.MagicDefense}     M.Evade  {member.MagicEvasion}", false, 0.86f);
            Row(list, 8, $"Speed  {member.Dexterity}     Strength  {member.Strength}     Spirit  {member.Spirit}", false, 0.86f);
        }
        else
        {
            int card = left.Height / 4;
            for (int i = 0; i < members.Length; i++)
            {
                Rectangle box = new(left.Left, left.Top + card * i, left.Width, card);
                Panel(box, margin);
                bool selected = menu.Page == PartyPage.MagicTarget ? menu.AllTargets || menu.Target == i : menu.Character == i && menu.Page is PartyPage.Character or PartyPage.Target or PartyPage.Magic;
                Portrait(box, members[i], selected);
            }
        }

        void Portrait(Rectangle box, PartyMember hero, bool selected)
        {
            faces ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("Face Atlas"));
            string face = resources.Catalog.Portraits[hero.SerialId];
            int faceHeight = Math.Min(4 * row, box.Height) - margin * 2;
            int width = faces.WidthForHeight(face, faceHeight);
            Rectangle portrait = new(box.Left + 2 * margin, box.Top + margin, width, faceHeight);
            faces.Draw(batch, face, portrait);
            int x = portrait.Right + margin;
            int y = box.Top + margin;
            string name = progress.CharacterName(resources, hero);
            if (selected)
            {
                general.Draw(batch, "cursor_hand_choice", new Rectangle(box.Left - margin, box.Top + row, 4 * margin, 2 * margin));
            }
            Color color = hero.Hp == 0 ? Color.Gray : selected ? Accent : Color.White;
            string formation = hero.Row == 0 ? "Back" : "Front";
            text.DrawLineClipped(batch, $"{name}     Lv {hero.Level}     {formation}", size, new Vector2(x, y), color, box);
            text.DrawLineClipped(batch, $"HP   {hero.Hp}/{hero.MaxHp}      MP   {hero.Mp}/{hero.MaxMp}", size * 0.94f, new Vector2(x, y + row), color, box);
            text.DrawLineClipped(batch, $"EXP   {hero.Experience}        Stones   {hero.Capacity}/{hero.MaxCapacity}", size * 0.8f, new Vector2(x, y + 2 * row), Accent, box);
        }

        void Row(Rectangle box, int index, string label, bool active, float scale = 1, bool enabled = true, string? value = null)
        {
            int y = box.Top + margin + row * index;
            int x = box.Left + (box == right ? margin : 0);
            if (active)
            {
                general.Draw(batch, "cursor_hand_choice", new Rectangle(x - margin, y, 3 * margin, 2 * margin));
            }
            Color color = !enabled ? Color.Gray : active ? Accent : Color.White;
            if (value != null)
            {
                int width = (int)Math.Ceiling(text.MeasureWrapped(value, size * scale, box.Width).X);
                text.DrawLineClipped(batch, value, size * scale, new Vector2(box.Right - margin - width, y), color, box);
                box.Width -= width + 2 * margin;
            }
            text.DrawLineClipped(batch, label, size * scale, new Vector2(x + margin * 2, y), color, box);
        }
    }
}
