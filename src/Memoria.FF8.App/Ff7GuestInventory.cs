using Memoria.Battle;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class Ff7GuestInventory(CombinedSessionSave source, CharacterAppearanceMapping actor, CharacterAppearanceMapping[] mappings, Func<string, string, string> localize) : GuestInventory(source, actor, mappings, localize)
{
    private readonly SeventhHeavenMount mount = new();
    private Ff7Installation installation = null!;
    private Ff7KernelTextResources text = null!;
    private Ff7Session.VisitorInventory reader = null!;
    private Ff7Session Menu => reader.Menu;
    private Ff7CharacterState Member => Ff7NativeCharacterIdentity.ActiveRecord(Menu.Progress, Character)!;
    private Ff7CharacterSheetStats Stats => Menu.ReadMenuCharacterStats(Character)!;
    internal override string Name => CharacterName(Character);
    internal override string Summary => $"HP {Stats.HitPoints}/{Stats.MaximumHitPoints}   MP {Stats.MagicPoints}/{Stats.MaximumMagicPoints}";

    protected override void Load(LaunchOptions options)
    {
        installation = mount.Open(options);
        text = Ff7KernelTextResources.Load(installation);
        ReloadOwner();
    }

    protected override void ReloadOwner()
    {
        reader?.Dispose();
        reader = new(installation, Source.Ff7!, Character);
    }

    protected override void Release()
    {
        reader?.Dispose();
        mount.Dispose();
    }

    private string CharacterName(int id) => Ff7CharacterDisplayName.Resolve(Menu.Progress.Characters, id, installation: installation);
    private string Item(int? id) => id is int item ? text.ItemNames[item] : Remove;
    private string Materia(int id) => id == byte.MaxValue ? "—" : installation.KernelText.MateriaNames[id];

    protected override Entry[] OwnerSections()
    {
        string? blocked = Menu.CanUsePlayerMenu ? null : Text("locked", "The home party menu is unavailable at this point.");
        return
        [
            Category(GuestInventorySection.Items, "Items", Items, unavailable: blocked),
            Category(GuestInventorySection.Magic, "Magic", Magic, unavailable: blocked),
            Category(GuestInventorySection.Equipment, "Equipment", Equipment, unavailable: blocked),
            Category(GuestInventorySection.Materia, "Materia", MateriaSlots, unavailable: blocked)
        ];
    }

    protected override RecoveryTarget ReadTarget(int character)
    {
        Ff7CharacterSheetStats stats = character == Character ? Stats : new CrossoverFf7Guest(installation, Source.Ff7!, character).Stats;
        return new(stats.HitPoints, stats.MaximumHitPoints, stats.MagicPoints, stats.MaximumMagicPoints, stats.Spirit, Menu.CanUsePlayerMenu);
    }

    protected override CombinedSessionSave Receive(CombinedSessionSave paid, Delivery[] changes)
    {
        Ff7SessionSave updated = paid.Ff7!;
        foreach ((int character, FieldRecovery transfer) in changes)
        {
            RecoveryTarget result = transfer.Result!.Value;
            CrossoverFf7Guest member = new(installation, updated, character);
            updated = member.Apply(updated, result.Hp, result.Mp, 0, 0);
        }
        return paid with { Ff7 = updated };
    }

    protected override Entry[] RecoveryActions(RecoveryTarget target)
    {
        List<Entry> actions = [];
        foreach (Ff7InventorySlot item in Menu.Progress.Inventory.Where(item => item.Quantity > 0 && Menu.SupportsFieldItem(item.ItemId)))
        {
            actions.Add(Treat(Item(item.ItemId), $"×{item.Quantity}", target,
                transfer => Changed(reader.RecoverWithItem(item.ItemId, transfer), reader),
                reader.RecoverWithItem(item.ItemId, new(target), preview: true)));
        }
        foreach (Ff7FieldMagicOption option in Menu.ReadFieldMagicOptions(Character).Where(option => option.CanSelectTarget))
        {
            int spell = option.Spell.AttackId;
            actions.Add(Treat(installation.KernelText.SpellNames[spell], $"MP {option.Spell.Attack.CastingCost}", target,
                transfer => Changed(reader.RecoverWithMagic(spell, transfer), reader),
                reader.RecoverWithMagic(spell, new(target), preview: true)));
        }
        return actions.ToArray();
    }

    private Entry[] Items()
    {
        return Menu.Progress.Inventory.Where(item => item.Quantity > 0 && Menu.SupportsFieldItem(item.ItemId)).Select(item =>
            Action(Item(item.ItemId), $"×{item.Quantity}", () => Changed(Menu.TryUseFieldItem(item.ItemId, Character), reader), Menu.CanUseFieldItem(item.ItemId, Character) ? null : Unavailable)).ToArray();
    }

    private Entry[] Magic()
    {
        return Menu.ReadFieldMagicOptions(Character).Where(spell => spell.CanSelectTarget).Select(spell =>
            Group(installation.KernelText.SpellNames[spell.Spell.AttackId], $"MP {spell.Spell.Attack.CastingCost}", () => Party.Select(target =>
            {
                using Ff7Session.VisitorInventory preview = new(installation, Source.Ff7!, Character, target);
                Ff7CharacterSheetStats stats = preview.Menu.ReadMenuCharacterStats(target)!;
                return Action(CharacterName(target), $"HP {stats.HitPoints}/{stats.MaximumHitPoints}", () =>
                {
                    using Ff7Session.VisitorInventory selected = new(installation, Source.Ff7!, Character, target);
                    return Changed(selected.Menu.TryCastFieldMagic(Character, spell.Spell.AttackId, target), selected);
                }, preview.Menu.CanCastFieldMagic(Character, spell.Spell, target) ? null : Unavailable);
            }).ToArray())).ToArray();
    }

    private Entry[] Equipment()
    {
        return Enum.GetValues<Ff7EquipmentSlot>().Select(slot =>
            Group(Text(slot.ToString(), slot.ToString()), Item(Menu.EquippedMenuItem(Member, slot)), () => Menu.MenuEquipmentChoices(Character, slot).Select(choice =>
                Action(Item(choice.ItemId), choice.ItemId.HasValue ? $"×{choice.Quantity}" : "", () => Changed(Menu.TryEquipMenuItem(Character, slot, choice.ItemId), reader), choice.UnavailableReason)).ToArray())).ToArray();
    }

    private Entry[] MateriaSlots()
    {
        return Menu.EquippedMateria(Character).Select(socket =>
            Group($"{(socket.Slot < 8 ? Text("Weapon", "Weapon") : Text("Armor", "Armor"))} {socket.Slot % 8 + 1}", Materia(socket.MateriaId), () =>
            {
                List<Entry> options = [];
                if (socket.MateriaId != byte.MaxValue)
                {
                    options.Add(Action(Remove, Materia(socket.MateriaId), () => Changed(Menu.EquipMateria(Character, socket.Slot, null), reader)));
                }
                foreach (Ff7MateriaState material in Ff7NativeMateriaInventory.Normalize(Menu.Progress.Materia))
                {
                    options.Add(Action(Materia(material.MateriaId), $"AP {material.AbilityPoints}", () => Changed(Menu.EquipMateria(Character, socket.Slot, material.NativeSlot), reader)));
                }
                return options.ToArray();
            })).ToArray();
    }

    private CombinedSessionSave Changed(bool changed, Ff7Session.VisitorInventory selected)
    {
        if (!changed)
        {
            throw new InvalidOperationException(Unavailable);
        }
        return Source with { Ff7 = selected.Capture() };
    }
}
