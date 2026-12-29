using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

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
            TitleText = controller => controller.SystemText("ff7.menu.materia", "Materia"),
            Help = "Choose a party member.",
            HelpText = controller => controller.SystemText("ff7.equip.choose-character.help", "Choose a party member."),
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7PartySelection()),
            Entries = controller => controller.Data.Characters.Where(character => character.InParty).Select(character =>
            {
                bool guest = IsGuestStoryCharacter(NativeMenuCharacterId(character.Id));
                string help = guest ? controller.SystemText("ff7.menu.guest", "Use the Final Fantasy VIII page for this guest.") : controller.SystemText("ff7.materia.view", "View weapon and armor slots.");
                return new MenuEntry(character.Id, character.Name, help, Action: new("ff7-materia-character", character.Id), Enabled: !guest);
            }).ToArray()
        });
        menu.Register(new()
        {
            Id = "ff7-materia-slots",
            Title = "Materia slots",
            TitleText = controller => controller.SystemText("ff7.materia.slots", "Materia slots"),
            Help = "Adjacent linked slots share support materia.",
            HelpText = controller => controller.SystemText("ff7.materia.slots.help", "Adjacent linked slots share support materia."),
            BuildContent = BuildMateriaMenu,
            Entries = ReadMateriaSlots
        });
        menu.Register(new()
        {
            Id = "ff7-materia-stock",
            Title = "Materia stock",
            TitleText = controller => controller.SystemText("ff7.materia.stock", "Materia stock"),
            Help = "Choose materia to equip in this slot.",
            HelpText = controller => controller.SystemText("ff7.materia.stock.help", "Choose materia to equip in this slot."),
            BuildContent = BuildMateriaMenu,
            Entries = ReadMateriaStock
        });
    }

    private void BuildMateriaMenu(MenuController menu, UiPanel panel)
    {
        Ff7Session session = Session!;
        MenuCharacter member = NativeMenuMember(menu, materiaCharacter);
        Ff7CharacterState native = Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, materiaCharacter)!;
        IReadOnlyList<Ff7EquippedMateriaSlot> slots = session.EquippedMateria(materiaCharacter);
        string? selected = menu.SelectedEntry?.Id;
        bool stock = menu.ScreenId == "ff7-materia-stock";
        int slot = stock ? materiaEquippedSlot : int.TryParse(selected, CultureInfo.InvariantCulture, out int index) ? index : -1;
        int? materia = slots.FirstOrDefault(entry => entry.Slot == slot)?.MateriaId;
        if (stock)
        {
            materia = int.TryParse(selected, CultureInfo.InvariantCulture, out int source)
                ? Ff7NativeMateriaInventory.Normalize(session.Progress.Materia).Single(entry => entry.NativeSlot == source).MateriaId
                : null;
        }
        string description = materia is int id && id != byte.MaxValue ? installation.KernelText.MateriaDescriptions[id] : "";
        panel.Children.Add(menu.BuildFf7Materia(member, Gear(Ff7EquipmentSlot.Weapon), Gear(Ff7EquipmentSlot.Armor), slots, slot, description));

        string Gear(Ff7EquipmentSlot type)
        {
            return session.EquippedMenuItem(native, type) is int item ? menuText!.ItemNames[item] : menu.SystemText("ff7.equip.empty-slot", "None");
        }
    }

    private IReadOnlyList<MenuEntry> ReadMateriaSlots(MenuController menu)
    {
        IReadOnlyList<Ff7EquippedMateriaSlot> slots = Session!.EquippedMateria(materiaCharacter);
        if (slots.Count == 0)
        {
            return [new("empty", menu.SystemText("ff7.materia.no-slots", "No materia slots"), menu.SystemText("ff7.materia.no-slots.help", "The equipped weapon and armor have no materia slots."), Enabled: false)];
        }
        return slots.Select(slot =>
        {
            string id = slot.Slot.ToString(CultureInfo.InvariantCulture);
            string gear = slot.Slot < 8 ? menu.SystemText("ff7.sheet.weapon", "Weapon") : menu.SystemText("ff7.sheet.armor", "Armor");
            string link = slot.Linked ? " " + menu.SystemText("ff7.materia.linked", "[linked]") : "";
            string help = slot.MateriaId == byte.MaxValue ? menu.SystemText("ff7.materia.equip", "Choose materia to equip.") : MateriaProgress(menu, slot.MateriaId, slot.AbilityPoints);
            return new MenuEntry(id, $"{gear} {slot.Slot % 8 + 1}{link}   {MateriaName(slot.MateriaId)}", help, Action: new("ff7-materia-slot", id));
        }).ToArray();
    }

    private IReadOnlyList<MenuEntry> ReadMateriaStock(MenuController menu)
    {
        Ff7Session session = Session!;
        Ff7EquippedMateriaSlot equipped = session.EquippedMateria(materiaCharacter).Single(slot => slot.Slot == materiaEquippedSlot);
        Ff7MateriaState[] stock = Ff7NativeMateriaInventory.Normalize(session.Progress.Materia);
        bool hasMateria = equipped.MateriaId != byte.MaxValue;
        if (!hasMateria && stock.Length == 0)
        {
            return [new("empty", menu.SystemText("ff7.materia.no-stock", "No materia in inventory"), menu.SystemText("ff7.materia.no-stock.help", "There is no materia to equip in this slot."), Enabled: false)];
        }

        List<MenuEntry> entries = [];
        if (hasMateria)
        {
            string help = stock.Length == 200 ? menu.SystemText("ff7.materia.full", "Materia inventory is full. Choose materia to swap.") : menu.SystemText("ff7.materia.remove.help", "Return the equipped materia to inventory.");
            entries.Add(new("remove", menu.SystemText("ff7.materia.remove", "Remove materia"), help, Action: new("ff7-materia-equip"), Enabled: stock.Length < 200));
        }
        foreach (Ff7MateriaState materia in stock)
        {
            string id = materia.NativeSlot!.Value.ToString(CultureInfo.InvariantCulture);
            entries.Add(new(id, MateriaName(materia.MateriaId), MateriaProgress(menu, materia.MateriaId, materia.AbilityPoints), Action: new("ff7-materia-equip", id)));
        }
        return entries;
    }

    private string MateriaProgress(MenuController menu, int id, uint abilityPoints)
    {
        return Session!.EnemySkillCount(id, abilityPoints) is int learned
            ? $"{MateriaName(id)}   {learned}/24"
            : menu.FormatSystemText("ff7.materia.ap", "AP {0}", abilityPoints);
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
                    playerMenu.BackCore(playSound: false);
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
            return SystemTextCatalog.Translate(localizeSystemText, "ff7.materia.empty", "Empty", systemTextLanguage?.Invoke());
        }
        return installation.KernelText.MateriaNames[id];
    }
}
