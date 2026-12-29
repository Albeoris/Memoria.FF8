using Memoria.FF7.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal UiElement BuildFf7Materia(MenuCharacter member, string weapon, string armor, IReadOnlyList<Ff7EquippedMateriaSlot> slots, int selectedSlot, string description)
    {
        UiGrid page = Ff7CharacterPage(description.Length > 0 ? description : CurrentScreen.Help);
        UiGrid body = Grid([1, 1.65f], [1], 6);
        UiGrid equipment = Grid([1], [1, 1.3f], 6);
        Place(equipment, Panel(null, Ff7PartyCard(member, compact: true)), 0);
        UiGrid gear = Grid([1, 1, 1, 1], [1, 2.4f], 0);
        AddGear(0, SystemText("ff7.sheet.weapon", "Weapon"), weapon, slots.Where(socket => socket.Slot < 8).ToArray());
        AddGear(2, SystemText("ff7.sheet.armor", "Armor"), armor, slots.Where(socket => socket.Slot >= 8).ToArray());
        Place(equipment, Panel(null, gear), 0, 1);
        Place(body, equipment, 0);
        UiGrid inventory = Grid([1], [1, 1.5f], 6);
        UiGrid info = Grid([1, 1, 1], [1], 4);
        Place(info, Ff7Readout(SelectedEntry?.Label ?? "", 21), 0);
        Place(info, Ff7Caption(Ff7EntryHelp(), 19), 1);
        Place(info, Ff7Readout(CurrentScreen.Help, 17), 2);
        Place(inventory, Panel(null, info), 0);
        UiList commands = Commands(39, 19);
        commands.TextFlow = UiTextFlow.Wrap;
        if (ScreenId == "ff7-materia-stock")
        {
            commands.SecondaryItems = Entries.Select(entry => entry.Action is { SubjectId.Length: > 0 } ? entry.Help : "").ToArray();
            commands.SecondaryAlignment = UiAlignment.End;
        }
        Place(inventory, Panel(null, commands), 0, 1);
        Place(body, inventory, 1);
        Place(page, body, 1);
        return page;

        void AddGear(int row, string category, string name, IReadOnlyList<Ff7EquippedMateriaSlot> sockets)
        {
            Place(gear, Ff7Caption(category, 18), row);
            Place(gear, Ff7Readout(name, 20), row, 1);
            Place(gear, new Ff7MateriaStrip(sockets, selectedSlot) { Id = row == 0 ? "ff7-weapon-slots" : "ff7-armor-slots" }, row + 1, 0, 1, 2);
        }
    }

    private sealed class Ff7MateriaStrip(IReadOnlyList<Ff7EquippedMateriaSlot> slots, int selectedSlot = -1) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            float pitch = Math.Min(Bounds.Width / 8, Bounds.Height * 1.4f);
            float center = Bounds.Y + Bounds.Height / 2;
            float radius = Math.Min(13, pitch * .32f);
            int nextPair = -1;
            foreach (Ff7EquippedMateriaSlot slot in slots)
            {
                float x = Bounds.X + (slot.Slot % 8 + .5f) * pitch;
                if (slot.Linked && slot.Slot == nextPair)
                {
                    float start = x - pitch + radius * .7f;
                    float length = pitch - radius * 1.4f;
                    canvas.Fill(new(start, center - radius * .32f, length, radius * .64f), theme.BorderLight);
                    canvas.Fill(new(start, center - radius * .10f, length, radius * .25f), theme.BorderDark);
                    nextPair = -1;
                }
                else
                {
                    nextPair = slot.Linked ? slot.Slot + 1 : -1;
                }
                Disc(x, center, radius, slot.Slot == selectedSlot ? theme.ReadableAccent(new(255, 216, 85)) : theme.BorderLight);
                Disc(x, center, radius * .76f, new(19, 21, 44));
                if (slot.MateriaId != byte.MaxValue)
                {
                    UiColor color = slot.MateriaClass switch
                    {
                        Ff7MateriaClass.Magic => new(59, 216, 118),
                        Ff7MateriaClass.Support => new(67, 151, 255),
                        Ff7MateriaClass.Command => new(255, 214, 55),
                        Ff7MateriaClass.Independent => new(189, 101, 240),
                        Ff7MateriaClass.Summon => new(243, 67, 72),
                        _ => throw new InvalidDataException("An occupied materia slot requires a recognized native class.")
                    };
                    Disc(x, center, radius * .65f, color);
                    Disc(x - radius * .2f, center - radius * .22f, radius * .24f, new(255, 255, 255, 200));
                }
            }

            void Disc(float x, float y, float size, UiColor color)
            {
                int rows = Math.Max(1, (int)Math.Ceiling(size));
                for (int row = -rows; row < rows; row++)
                {
                    float height = size / rows;
                    float offset = (row + .5f) * height;
                    float width = MathF.Sqrt(Math.Max(0, size * size - offset * offset));
                    canvas.Fill(new(x - width, y + row * height, width * 2, height), color);
                }
            }
        }
    }
}
