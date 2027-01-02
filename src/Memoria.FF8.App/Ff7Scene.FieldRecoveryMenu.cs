using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private int nativeRecoveryId;

    private void RegisterNativeFieldRecoveryMenus(MenuController menu)
    {
        RegisterItemCommands(menu);
        menu.Register(new()
        {
            Id = "ff7-items",
            Title = "Item",
            TitleText = controller => controller.SystemText("ff7.menu.items", "Item"),
            Help = "Choose an item to use, or browse the inventory.",
            HelpText = controller => controller.SystemText("ff7.items.choose", "Choose an item to use, or browse the inventory."),
            Entries = ReadNativeFieldItems,
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7Items())
        });
        menu.Register(new()
        {
            Id = "ff7-item-target",
            Title = "Item",
            TitleText = controller => controller.SystemText("ff7.menu.items", "Item"),
            Help = "Choose a party member.",
            HelpText = controller => controller.SystemText("ff7.equip.choose-character.help", "Choose a party member."),
            Entries = controller => ReadNativeFieldRecoveryTargets(controller, magic: false),
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7PartySelection())
        });
        menu.Register(new()
        {
            Id = "ff7-magic-target",
            Title = "Magic",
            TitleText = controller => controller.SystemText("ff7.menu.magic", "Magic"),
            Help = "Choose a party member.",
            HelpText = controller => controller.SystemText("ff7.equip.choose-character.help", "Choose a party member."),
            Entries = controller => ReadNativeFieldRecoveryTargets(controller, magic: true),
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7PartySelection())
        });
    }

    private IReadOnlyList<MenuEntry> ReadNativeFieldItems(MenuController menu)
    {
        if (menu.Data.Items.Count == 0)
        {
            return [new("empty", menu.SystemText("ff7.items.empty", "Inventory is empty"), menu.SystemText("ff7.items.empty.help", "There are no items to use or browse."), Enabled: false)];
        }
        Ff7Session session = Session!;
        return menu.Data.Items.Select(item =>
        {
            int itemId = int.Parse(item.Id.AsSpan("ff7-item/".Length), CultureInfo.InvariantCulture);
            if (!session.SupportsFieldItem(itemId))
            {
                return new MenuEntry(item.Id, $"{item.Name}   {item.Quantity}", item.Description, Enabled: false) { DisabledReason = menu.SystemText("ff7.items.unusable", "This item cannot be used from the field menu.") };
            }

            bool usable = session.Progress.Party.Any(target => session.CanUseFieldItem(itemId, target));
            string help = usable ? item.Description : item.Description + " " + menu.SystemText("ff7.items.no-target", "No eligible party member.");
            return new MenuEntry(item.Id, $"{item.Name}   {item.Quantity}", help, Action: new("ff7-field-item-select", item.Id), Enabled: usable);
        }).ToArray();
    }

    private IReadOnlyList<MenuEntry> ReadNativeFieldMagic(MenuController menu, Ff7CharacterState character)
    {
        Ff7Session session = Session!;
        IReadOnlyList<Ff7FieldMagicOption> options = session.ReadFieldMagicOptions(selectedNativeMenuCharacter);
        if (options.Count == 0)
        {
            return [new("empty", menu.SystemText("ff7.magic.empty", "No spells available"), menu.SystemText("ff7.magic.empty.help", "Equip materia that grants spells to use Magic."), Enabled: false)];
        }
        return options.Select(option =>
        {
            Ff7BattleSpell spell = option.Spell;
            string id = $"spell-{spell.AttackId}";
            string cost = menu.FormatSystemText("ff7.magic.cost", "{0} MP", spell.Attack.CastingCost);
            string label = $"{BattleSpellName(spell.AttackId)}   {cost}";
            string help = menu.FormatSystemText("ff7.magic.current", "Current MP {0}", character.MagicPoints);
            if (!Ff7NativeFieldRecovery.SupportsMagic(spell.AttackId))
            {
                return new MenuEntry(id, label, help + "   " + menu.SystemText("ff7.magic.unusable", "Cannot be cast from the field menu."), Enabled: false);
            }

            if (character.HitPoints == 0)
            {
                help += "   " + menu.SystemText("ff7.magic.ko", "This party member is knocked out.");
            }
            return new MenuEntry(id, label, help, Action: new("ff7-field-magic-select", id), Enabled: option.CanSelectTarget);
        }).ToArray();
    }

    private IReadOnlyList<MenuEntry> ReadNativeFieldRecoveryTargets(MenuController menu, bool magic)
    {
        Ff7Session session = Session!;
        Ff7FieldMagicOption spell = magic ? session.ReadFieldMagicOptions(selectedNativeMenuCharacter).SingleOrDefault(option => option.Spell.AttackId == nativeRecoveryId) : default;
        bool insufficientMp = magic && spell.Spell is { } equipped &&
            Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, selectedNativeMenuCharacter) is { } caster && caster.MagicPoints < equipped.Attack.CastingCost;
        return menu.Data.Characters.Where(character => character.InParty).Select(character =>
        {
            int id = NativeMenuCharacterId(character.Id);
            bool usable = magic ? spell.CanTarget(id) : session.CanUseFieldItem(nativeRecoveryId, id);
            string help = usable
                ? magic ? BattleSpellName(nativeRecoveryId) : menuText!.ItemNames[nativeRecoveryId]
                : insufficientMp ? menu.SystemText("ff7.magic.insufficient", "Not enough MP.") : menu.SystemText("ff7.recovery.invalid", "Cannot use this on this party member.");
            string label = $"{character.Name}   {menu.Ff7SheetHitPoints(character)}";
            if (menu.Ff7SheetMagicPoints(character) is { } mp)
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
            case "ff7-item-sort":
            case "ff7-item-move":
            case "ff7-item-swap":
                ArrangeFieldItems(menu, session, action);
                return true;
            case "ff7-field-item-select":
                nativeRecoveryId = int.Parse(action.SubjectId.AsSpan("ff7-item/".Length), CultureInfo.InvariantCulture);
                if (session.Progress.Party.Any(target => session.CanUseFieldItem(nativeRecoveryId, target)))
                {
                    OpenNativeFieldRecoveryTargets(menu, "ff7-item-target");
                }
                return true;
            case "ff7-field-magic-select":
                nativeRecoveryId = int.Parse(action.SubjectId.AsSpan("spell-".Length), CultureInfo.InvariantCulture);
                if (session.ReadFieldMagicOptions(selectedNativeMenuCharacter).Any(option => option.Spell.AttackId == nativeRecoveryId && option.CanSelectTarget))
                {
                    OpenNativeFieldRecoveryTargets(menu, "ff7-magic-target");
                }
                return true;
            case "ff7-field-recovery-apply":
                int targetId = NativeMenuCharacterId(action.TargetId);
                if (menu.ScreenId == "ff7-item-target" && session.TryUseFieldItem(nativeRecoveryId, targetId))
                {
                    menu.SetActionSound(MenuSound.Recovery);
                    menu.InvalidateLiveData();
                    if (!session.Progress.Inventory.Any(slot => slot.ItemId == nativeRecoveryId && slot.Quantity > 0))
                    {
                        menu.BackCore(playSound: false);
                    }
                }
                else if (menu.ScreenId == "ff7-magic-target" && session.TryCastFieldMagic(selectedNativeMenuCharacter, nativeRecoveryId, targetId))
                {
                    menu.SetActionSound(MenuSound.Recovery);
                    menu.InvalidateLiveData();
                }
                else
                {
                    menu.SetActionSound(MenuSound.Error);
                }
                return true;
            default:
                return false;
        }
    }
}
