using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private static readonly Ff7EquipmentSlot[] NativeEquipmentSlots = Enum.GetValues<Ff7EquipmentSlot>();
    private Ff7EquipmentSlot selectedNativeEquipmentSlot;
    private string? pendingNativeEquipmentChoice;

    private void RegisterNativeEquipmentMenu(MenuController menu)
    {
        menu.Register(new()
        {
            Id = "ff7-equip",
            Title = "Equip",
            TitleText = controller => controller.SystemText("ff7.equip.confirm", "Equip"),
            Help = "Choose a party member.",
            HelpText = controller => controller.SystemText("ff7.equip.choose-character.help", "Choose a party member."),
            Entries = controller => controller.Data.Characters.Where(character => character.InParty).Select(character =>
            {
                int story = NativeMenuCharacterId(character.Id);
                bool enabled = CanEditNativeEquipment(story);
                string help = !enabled ? controller.SystemText("ff7.equip.guest", "FFVIII guests use their own equipment rules.")
                    : IsGuestStoryCharacter(story) ? BraceletHelp(controller)
                    : controller.SystemText("ff7.equip.select-slot", "Choose a slot and equip gear from inventory.");
                return new MenuEntry(character.Id, character.Name, help, Action: new("ff7-character-menu-select", character.Id, Value: "ff7-equip-character"), Enabled: enabled);
            }).ToArray(),
            BuildContent = (controller, panel) =>
            {
                MenuCharacter? selected = SelectedNativeMenuMember(controller);
                panel.Children.Add(controller.BuildFf7CharacterSheet(selected is null ? null : ReadCharacterSheet(selected)));
            }
        });
        menu.Register(new()
        {
            Id = "ff7-equip-character",
            Title = "Equip",
            TitleText = controller => controller.SystemText("ff7.equip.confirm", "Equip"),
            Help = "Choose a slot and equip gear from inventory.",
            HelpText = controller => controller.SystemText("ff7.equip.select-slot", "Choose a slot and equip gear from inventory."),
            Entries = ReadNativeEquipment,
            BuildContent = (controller, panel) => panel.Children.Add(BuildNativeEquipmentSheet(controller))
        });
        menu.Register(new()
        {
            Id = "ff7-equip-choice",
            Title = "Equip",
            TitleText = controller => controller.SystemText("ff7.equip.confirm", "Equip"),
            Help = "Choose gear from inventory.",
            HelpText = controller => controller.SystemText("ff7.equip.choose-gear.help", "Choose gear from inventory."),
            Entries = ReadNativeEquipmentChoices,
            BuildContent = (controller, panel) => panel.Children.Add(BuildNativeEquipmentSheet(controller, comparison: true, choice: controller.SelectedEntry))
        });
        menu.Register(new()
        {
            Id = "ff7-equip-review",
            Title = "Review equipment",
            TitleText = controller => controller.SystemText("ff7.equip.preview", "Review equipment"),
            Help = "Review the changes before equipping.",
            HelpText = controller => controller.SystemText("ff7.equip.preview.help", "Review the changes before equipping."),
            Entries = ReadNativeEquipmentReview,
            BuildContent = (controller, panel) => panel.Children.Add(BuildNativeEquipmentSheet(controller, comparison: true, choice: FindNativeEquipmentChoice(controller, pendingNativeEquipmentChoice)))
        });
    }

    private bool CanEditNativeEquipment(int characterId)
    {
        return Session is { } session && NativeEquipmentSlots.Any(slot => session.CanEditMenuEquipment(characterId, slot));
    }

    private static string BraceletHelp(MenuController controller)
    {
        return controller.SystemText("ff7.equip.bracelet.help", "Bracelet rank scales junctions and weapon upgrades. Native armor bonuses do not apply.");
    }

    private string EquipmentHelp(MenuController controller, int? item)
    {
        if (IsGuestStoryCharacter(selectedNativeMenuCharacter))
        {
            int rank = Ff7Session.BraceletRank(guestBalance!, item);
            return $"{controller.SystemText("ff7.sheet.bracelet-rank", "Bracelet rank")} {rank}. {BraceletHelp(controller)}";
        }
        return item is int id ? menuText!.ItemDescriptions.GetValueOrDefault(id, controller.SystemText("ff7.equip.description-unavailable", "Equipment description unavailable."))
            : controller.SystemText("ff7.equip.none-equipped", "No gear equipped.");
    }

    private IReadOnlyList<MenuEntry> ReadNativeEquipment(MenuController controller)
    {
        Ff7Session session = Session!;
        if (Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, selectedNativeMenuCharacter) is not { } character)
        {
            return [];
        }
        bool guest = IsGuestStoryCharacter(selectedNativeMenuCharacter);
        return NativeEquipmentSlots.Where(slot => session.CanEditMenuEquipment(selectedNativeMenuCharacter, slot)).Select(slot =>
        {
            int? equipped = session.EquippedMenuItem(character, slot);
            string slotId = slot.ToString();
            string missingName = controller.SystemText("ff7.equip.gear-unavailable", "Unavailable");
            string name = equipped is int item ? menuText!.ItemNames.GetValueOrDefault(item, missingName) : controller.SystemText("ff7.equip.empty-slot", "None");
            string label = guest ? controller.SystemText("ff7.sheet.bracelet", "Bracelet") : controller.SystemText("ff7.sheet." + slotId.ToLowerInvariant(), slotId);
            return new MenuEntry(slotId, $"{label}   {name}", EquipmentHelp(controller, equipped), Action: new("ff7-equip-slot", slotId));
        }).ToArray();
    }

    private IReadOnlyList<MenuEntry> ReadNativeEquipmentChoices(MenuController controller)
    {
        IReadOnlyList<Ff7EquipmentChoice> choices = Session!.MenuEquipmentChoices(selectedNativeMenuCharacter, selectedNativeEquipmentSlot);
        if (choices.Count == 0)
        {
            return [new("empty", controller.SystemText("ff7.equip.no-compatible-gear", "No compatible gear"), controller.SystemText("ff7.equip.no-compatible-gear.help", "This character has no compatible gear in inventory for this slot."), Enabled: false)];
        }
        return choices.Select(choice =>
        {
            string? disabled = choice.UnavailableReason is { } reason && choice.UnavailableReasonKey is { } key ? controller.SystemText(key, reason) : choice.UnavailableReason;
            if (choice.ItemId is not int item)
            {
                string label = controller.SystemText("ff7.equip.remove-accessory", "Remove accessory");
                string description = controller.SystemText("ff7.equip.remove-accessory.help", "Return the equipped accessory to inventory.");
                return new MenuEntry("remove", label, description, Action: new("ff7-equip-apply"), Enabled: disabled is null) { DisabledReason = disabled };
            }
            string name = menuText!.ItemNames.GetValueOrDefault(item, controller.SystemText("ff7.equip.gear-unavailable", "Unavailable"));
            string id = item.ToString(CultureInfo.InvariantCulture);
            return new MenuEntry(id, $"{name}   ×{choice.Quantity}", EquipmentHelp(controller, item), Action: new("ff7-equip-apply", id), Enabled: disabled is null) { DisabledReason = disabled };
        }).ToArray();
    }

    private MenuEntry? FindNativeEquipmentChoice(MenuController controller, string? subject)
    {
        return subject is null ? null : ReadNativeEquipmentChoices(controller).FirstOrDefault(entry => entry.Enabled && entry.Action?.SubjectId == subject);
    }

    private IReadOnlyList<MenuEntry> ReadNativeEquipmentReview(MenuController controller)
    {
        MenuEntry? choice = FindNativeEquipmentChoice(controller, pendingNativeEquipmentChoice);
        string reviewHelp = controller.SystemText("ff7.equip.preview.help", "Review the changes before equipping.");
        MenuEntry confirm = choice?.Action is { } action
            ? new("equip", action.SubjectId.Length == 0 ? controller.SystemText("ff7.equip.confirm-remove", "Remove") : controller.SystemText("ff7.equip.confirm", "Equip"), reviewHelp, Action: action)
            : new("equip", controller.SystemText("ff7.equip.confirm", "Equip"), controller.SystemText("ff7.equip.preview.unavailable", "No comparison available for this choice."), Enabled: false);
        return [confirm, new("cancel", controller.SystemText("ff7.equip.cancel", "Cancel"), reviewHelp, Action: new("menu-back"))];
    }

    private UiElement BuildNativeEquipmentSheet(MenuController controller, bool comparison = false, MenuEntry? choice = null)
    {
        MenuCharacter? character = controller.Data.Characters.FirstOrDefault(member => member.InParty && NativeMenuCharacterId(member.Id) == selectedNativeMenuCharacter);
        if (character is null || !CanEditNativeEquipment(selectedNativeMenuCharacter))
        {
            return controller.BuildFf7CharacterSheet(null);
        }
        Ff7CharacterSheet? sheet = ReadCharacterSheet(character);
        Ff7CharacterSheet? preview = choice is { Enabled: true, Action: { } action } ? ReadCharacterSheet(character, selectedNativeEquipmentSlot, NativeEquipmentItemId(action.SubjectId)) : null;
        return controller.BuildFf7CharacterSheet(sheet, comparison, preview);
    }

    private static int? NativeEquipmentItemId(string id) => id.Length == 0 ? null : int.Parse(id, CultureInfo.InvariantCulture);

    private bool ApplyNativeEquipmentMenuAction(MenuAction action)
    {
        MenuController menu = playerMenu!;
        if (action.Kind == "ff7-equip-slot")
        {
            if (menu.ScreenId == "ff7-equip-character" && Enum.TryParse(action.SubjectId, out Ff7EquipmentSlot slot) && Session!.CanEditMenuEquipment(selectedNativeMenuCharacter, slot))
            {
                selectedNativeEquipmentSlot = slot;
                pendingNativeEquipmentChoice = null;
                menu.Push("ff7-equip-choice");
            }
            return true;
        }
        if (action.Kind != "ff7-equip-apply")
        {
            return false;
        }
        if (menu.ScreenId is not ("ff7-equip-choice" or "ff7-equip-review") || !CanEditNativeEquipment(selectedNativeMenuCharacter) || FindNativeEquipmentChoice(menu, action.SubjectId) is null)
        {
            menu.SetActionSound(MenuSound.Error);
            return true;
        }
        if (menu.ScreenId == "ff7-equip-choice")
        {
            pendingNativeEquipmentChoice = action.SubjectId;
            menu.Push("ff7-equip-review");
        }
        else if (menu.ScreenId == "ff7-equip-review" && pendingNativeEquipmentChoice == action.SubjectId)
        {
            if (Session!.TryEquipMenuItem(selectedNativeMenuCharacter, selectedNativeEquipmentSlot, NativeEquipmentItemId(action.SubjectId)))
            {
                pendingNativeEquipmentChoice = null;
                menu.InvalidateLiveData();
                guestPlayerMenu?.InvalidateLiveData();
                menu.BackCore(playSound: false);
                menu.BackCore(playSound: false);
            }
            else
            {
                menu.SetActionSound(MenuSound.Error);
            }
        }
        return true;
    }
}
