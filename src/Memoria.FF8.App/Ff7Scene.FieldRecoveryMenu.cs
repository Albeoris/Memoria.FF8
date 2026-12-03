using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private int nativeRecoveryId;

    private void RegisterNativeFieldRecoveryMenus(MenuController menu)
    {
        menu.Register(new()
        {
            Id = "ff7-items",
            Title = "Item",
            Help = "Choose an item to use, or browse the inventory.",
            Entries = ReadNativeFieldItems,
            Details = controller => [controller.SelectedEntry?.Help ?? ""]
        });
        menu.Register(new()
        {
            Id = "ff7-item-target",
            Title = "Item",
            Help = "Choose a party member.",
            Entries = controller => ReadNativeFieldRecoveryTargets(controller, magic: false)
        });
        menu.Register(new()
        {
            Id = "ff7-magic-target",
            Title = "Magic",
            Help = "Choose a party member.",
            Entries = controller => ReadNativeFieldRecoveryTargets(controller, magic: true)
        });
    }

    private IReadOnlyList<MenuEntry> ReadNativeFieldItems(MenuController menu)
    {
        if (menu.Data.Items.Count == 0)
        {
            return [new("empty", "Inventory is empty", "There are no items to use or browse.", Enabled: false)];
        }
        Ff7Session session = Session!;
        return menu.Data.Items.Select(item =>
        {
            int itemId = int.Parse(item.Id.AsSpan("ff7-item/".Length), CultureInfo.InvariantCulture);
            if (!session.SupportsFieldItem(itemId))
            {
                return new MenuEntry(item.Id, $"{item.Name}   {item.Quantity}", item.Description, Enabled: false) { DisabledReason = "This item cannot be used from the field menu." };
            }

            bool usable = session.Progress.Party.Any(target => session.CanUseFieldItem(itemId, target));
            string help = usable ? item.Description : $"{item.Description} No eligible party member.";
            return new MenuEntry(item.Id, $"{item.Name}   {item.Quantity}", help, Action: new("ff7-field-item-select", item.Id), Enabled: usable);
        }).ToArray();
    }

    private IReadOnlyList<MenuEntry> ReadNativeFieldMagic(Ff7CharacterState character)
    {
        Ff7Session session = Session!;
        IReadOnlyList<Ff7FieldMagicOption> options = session.ReadFieldMagicOptions(selectedNativeMenuCharacter);
        if (options.Count == 0)
        {
            return [new("empty", "No spells available", "Equip materia that grants spells to use Magic.", Enabled: false)];
        }
        return options.Select(option =>
        {
            Ff7BattleSpell spell = option.Spell;
            string id = $"spell-{spell.AttackId}";
            string label = $"{BattleSpellName(spell.AttackId)}   {spell.Attack.CastingCost} MP";
            string help = $"Current MP {character.MagicPoints}";
            if (!Ff7NativeFieldRecovery.SupportsMagic(spell.AttackId))
            {
                return new MenuEntry(id, label, $"{help}   Cannot be cast from the field menu.", Enabled: false);
            }

            bool usable = option.ValidTargets != 0;
            if (!usable)
            {
                help += character.MagicPoints < spell.Attack.CastingCost ? "   Not enough MP." : "   No eligible party member.";
            }
            return new MenuEntry(id, label, help, Action: new("ff7-field-magic-select", id), Enabled: usable);
        }).ToArray();
    }

    private IReadOnlyList<MenuEntry> ReadNativeFieldRecoveryTargets(MenuController menu, bool magic)
    {
        Ff7Session session = Session!;
        Ff7FieldMagicOption spell = magic ? session.ReadFieldMagicOptions(selectedNativeMenuCharacter).SingleOrDefault(option => option.Spell.AttackId == nativeRecoveryId) : default;
        return menu.Data.Characters.Where(character => character.InParty).Select(character =>
        {
            int id = NativeMenuCharacterId(character.Id);
            if (IsGuestStoryCharacter(id))
            {
                return new MenuEntry(character.Id, character.Name, "Use the Final Fantasy VIII page for this guest.", Enabled: false);
            }

            bool usable = magic ? spell.CanTarget(id) : session.CanUseFieldItem(nativeRecoveryId, id);
            string help = usable
                ? magic ? BattleSpellName(nativeRecoveryId) : menuText!.ItemNames[nativeRecoveryId]
                : "Cannot use this on this party member.";
            string hp = FormatNativeMenuVital(character.CurrentHp, character.MaximumHp);
            string label = $"{character.Name}   HP {hp}";
            if (character.MagicPointsReadout is { } mp)
            {
                label += $"   {mp}";
            }
            return new MenuEntry(character.Id, label, help, Action: new("ff7-field-recovery-apply", TargetId: character.Id), Enabled: usable);
        }).ToArray();
    }

    private static void OpenNativeFieldRecoveryTargets(MenuController menu, string destination)
    {
        menu.Push(destination);
        if (menu.Entries.FirstOrDefault(entry => entry.Enabled) is { } firstTarget)
        {
            menu.SelectEntry(destination, firstTarget.Id);
        }
    }

    private bool ApplyNativeFieldRecoveryAction(MenuAction action)
    {
        Ff7Session session = Session!;
        MenuController menu = playerMenu!;
        switch (action.Kind)
        {
            case "ff7-field-item-select":
                nativeRecoveryId = int.Parse(action.SubjectId.AsSpan("ff7-item/".Length), CultureInfo.InvariantCulture);
                if (session.Progress.Party.Any(target => session.CanUseFieldItem(nativeRecoveryId, target)))
                {
                    OpenNativeFieldRecoveryTargets(menu, "ff7-item-target");
                }
                return true;
            case "ff7-field-magic-select":
                nativeRecoveryId = int.Parse(action.SubjectId.AsSpan("spell-".Length), CultureInfo.InvariantCulture);
                if (session.ReadFieldMagicOptions(selectedNativeMenuCharacter).Any(option => option.Spell.AttackId == nativeRecoveryId && option.ValidTargets != 0))
                {
                    OpenNativeFieldRecoveryTargets(menu, "ff7-magic-target");
                }
                return true;
            case "ff7-field-recovery-apply":
                int targetId = NativeMenuCharacterId(action.TargetId);
                if (menu.ScreenId == "ff7-item-target" && session.TryUseFieldItem(nativeRecoveryId, targetId))
                {
                    menu.InvalidateLiveData();
                    if (!session.Progress.Inventory.Any(slot => slot.ItemId == nativeRecoveryId && slot.Quantity > 0))
                    {
                        menu.Back();
                    }
                }
                else if (menu.ScreenId == "ff7-magic-target" && session.TryCastFieldMagic(selectedNativeMenuCharacter, nativeRecoveryId, targetId))
                {
                    menu.InvalidateLiveData();
                }
                return true;
            default:
                return false;
        }
    }
}
