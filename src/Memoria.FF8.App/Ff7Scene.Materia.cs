using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private int materiaCharacter;
    private int materiaEquippedSlot;

    private void RegisterMateriaMenus(MenuController menu)
    {
        menu.Register(new()
        {
            Id = "ff7-materia",
            Title = "Materia",
            Help = "Choose a party member.",
            Entries = controller => controller.Data.Characters.Where(character => character.InParty).Select(character =>
            {
                bool guest = IsGuestStoryCharacter(NativeMenuCharacterId(character.Id));
                string help = guest ? "Use the Final Fantasy VIII page for this guest." : "View weapon and armor slots.";
                return new MenuEntry(character.Id, character.Name, help, Action: new("ff7-materia-character", character.Id), Enabled: !guest);
            }).ToArray()
        });
        menu.Register(new()
        {
            Id = "ff7-materia-slots",
            Title = "Materia slots",
            Help = "Adjacent linked slots share support materia.",
            Entries = _ => ReadMateriaSlots()
        });
        menu.Register(new()
        {
            Id = "ff7-materia-stock",
            Title = "Materia stock",
            Help = "Choose materia to equip in this slot.",
            Entries = _ => ReadMateriaStock()
        });
    }

    private IReadOnlyList<MenuEntry> ReadMateriaSlots()
    {
        IReadOnlyList<Ff7EquippedMateriaSlot> slots = Session!.EquippedMateria(materiaCharacter);
        if (slots.Count == 0)
        {
            return [new("empty", "No materia slots", "The equipped weapon and armor have no materia slots.", Enabled: false)];
        }
        return slots.Select(slot =>
        {
            string id = slot.Slot.ToString(CultureInfo.InvariantCulture);
            string gear = slot.Slot < 8 ? "Weapon" : "Armor";
            string link = slot.Linked ? " [linked]" : "";
            string help = slot.MateriaId == byte.MaxValue ? "Choose materia to equip." : $"AP {slot.AbilityPoints}";
            return new MenuEntry(id, $"{gear} {slot.Slot % 8 + 1}{link}   {MateriaName(slot.MateriaId)}", help, Action: new("ff7-materia-slot", id));
        }).ToArray();
    }

    private IReadOnlyList<MenuEntry> ReadMateriaStock()
    {
        Ff7Session session = Session!;
        Ff7EquippedMateriaSlot equipped = session.EquippedMateria(materiaCharacter).Single(slot => slot.Slot == materiaEquippedSlot);
        Ff7MateriaState[] stock = Ff7NativeMateriaInventory.Normalize(session.Progress.Materia);
        bool hasMateria = equipped.MateriaId != byte.MaxValue;
        if (!hasMateria && stock.Length == 0)
        {
            return [new("empty", "No materia in inventory", "There is no materia to equip in this slot.", Enabled: false)];
        }

        List<MenuEntry> entries = [];
        if (hasMateria)
        {
            string help = stock.Length == 200 ? "Materia inventory is full. Choose materia to swap." : "Return the equipped materia to inventory.";
            entries.Add(new("remove", "Remove materia", help, Action: new("ff7-materia-equip"), Enabled: stock.Length < 200));
        }
        foreach (Ff7MateriaState materia in stock)
        {
            string id = materia.NativeSlot!.Value.ToString(CultureInfo.InvariantCulture);
            entries.Add(new(id, MateriaName(materia.MateriaId), $"AP {materia.AbilityPoints}", Action: new("ff7-materia-equip", id)));
        }
        return entries;
    }

    private bool ApplyMateriaMenuAction(MenuAction action)
    {
        switch (action.Kind)
        {
            case "ff7-materia-character":
                materiaCharacter = NativeMenuCharacterId(action.SubjectId);
                playerMenu!.Push("ff7-materia-slots");
                return true;
            case "ff7-materia-slot":
                materiaEquippedSlot = int.Parse(action.SubjectId, CultureInfo.InvariantCulture);
                playerMenu!.Push("ff7-materia-stock");
                return true;
            case "ff7-materia-equip":
                int? slot = action.SubjectId.Length == 0 ? null : int.Parse(action.SubjectId, CultureInfo.InvariantCulture);
                if (Session!.EquipMateria(materiaCharacter, materiaEquippedSlot, slot))
                {
                    playerMenu!.InvalidateLiveData();
                    playerMenu.Back();
                }
                return true;
            default:
                return false;
        }
    }

    private string MateriaName(int id)
    {
        if (id == byte.MaxValue)
        {
            return "Empty";
        }
        return installation.KernelText.MateriaNames[id];
    }
}
