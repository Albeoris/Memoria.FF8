using Memoria.Battle;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class PartyMenu
{
    public static void ToggleRow(PartyMember member)
    {
        member.Row ^= 1;
    }

    public static bool CanRecover(int id, PartyCatalog catalog, RecoveryTarget target)
    {
        return RecoveryItem(id, catalog, target) is not null;
    }

    private static ItemEffect? RecoveryItem(int id, PartyCatalog catalog, RecoveryTarget target)
    {
        int status = unchecked((int)Ff9BattleProfile.Conditions.Write(target.Conditions));
        return target.Available ? ApplicableItem(id, catalog, target, status) : null;
    }

    internal static bool Recover(int id, PartyCatalog catalog, GameProgress progress, FieldRecovery transfer)
    {
        if (progress.ItemCount(id) <= 0 || RecoveryItem(id, catalog, transfer.Target) is not { } effect || transfer.Result is not null)
        {
            return false;
        }
        CombatCondition clear = effect.Program is 62 or 73 ? Ff9BattleProfile.Conditions.Read((uint)effect.Status) : CombatCondition.None;
        (int hp, int mp) = clear != CombatCondition.None ? (transfer.Target.Hp, transfer.Target.Mp) : Recovery(effect, progress, transfer.Target);
        if (!transfer.Stage(hp, mp, clear))
        {
            return false;
        }
        progress.RemoveItem(id, 1);
        return true;
    }

    internal static bool TryUseOwnedItem(int id, PartyCatalog catalog, GameProgress progress, PartyMember target)
    {
        if (progress.ItemCount(id) <= 0 || !UseItem(id, catalog, progress, target))
        {
            return false;
        }
        progress.RemoveItem(id, 1);
        return true;
    }

    internal void Equip(PartyCatalog catalog, GameProgress progress, PartyMember member, int next, int scenario)
    {
        if (Action != PartyAction.Equipment || (uint)Slot >= member.Equipment.Length || !ChoicesFor(catalog, progress, member).Contains(next))
        {
            throw new InvalidOperationException("This item cannot be equipped by the selected party member.");
        }
        ChangeEquipment(progress, member, Slot, next);
        member.Update(catalog, initialize: false, rebuild: false, scenario);
    }

    private static void ChangeEquipment(GameProgress progress, PartyMember member, int slot, int next)
    {
        int previous = member.Equipment[slot];
        if (previous == next)
        {
            return;
        }
        if (previous != 255)
        {
            progress.AddItem(previous, 1);
        }
        if (next != 255)
        {
            progress.RemoveItem(next, 1);
        }
        member.Equipment[slot] = next;
    }
}

public sealed partial class Ff9Session
{
    private PartyMember InventoryMember(int slot)
    {
        if (Battle is not null || BattleGuests is not null || (uint)slot >= Progress.Party.Members.Length)
        {
            throw new InvalidOperationException("A visiting character requires its original saved FFIX party outside battle.");
        }
        return Progress.Party.Members[slot];
    }

    public bool RecoverWithItem(int character, int item, FieldRecovery transfer)
    {
        PartyMenu menu = new() { Action = PartyAction.Item };
        return menu.ChoicesFor(Catalog, Progress, InventoryMember(character)).Contains(item) && PartyMenu.Recover(item, Catalog, Progress, transfer);
    }

    public bool RecoverWithMagic(int character, int spell, FieldRecovery transfer)
    {
        return RecoverWithMagic(character, spell, [transfer]);
    }

    public bool RecoverWithMagic(int character, int spell, IReadOnlyList<FieldRecovery> transfers)
    {
        PartyMember caster = InventoryMember(character);
        PartyMenu menu = new() { Action = PartyAction.Magic };
        return !FieldMagicSealed && menu.ChoicesFor(Catalog, Progress, caster).Contains(spell) && FieldMagic.Recover(Catalog, Progress, caster, Catalog.Abilities[spell], transfers, HighSpellCost, Configuration.BattleAssistance);
    }

    public bool UseVisitorItem(int character, int item)
    {
        PartyMember target = InventoryMember(character);
        PartyMenu menu = new() { Action = PartyAction.Item };
        return menu.ChoicesFor(Catalog, Progress, target).Contains(item) && PartyMenu.TryUseOwnedItem(item, Catalog, Progress, target);
    }

    public void EquipVisitor(int character, int slot, int item)
    {
        PartyMenu menu = new() { Action = PartyAction.Equipment, Slot = slot };
        menu.Equip(Catalog, Progress, InventoryMember(character), item, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(Machine.Globals));
    }

    public bool CastVisitorMagic(int character, int spell, IReadOnlyList<int> targets)
    {
        PartyMember caster = InventoryMember(character);
        PartyMenu menu = new() { Action = PartyAction.Magic };
        if (FieldMagicSealed || targets.Count == 0 || targets.Count > Progress.Party.Slots.Length || targets.Distinct().Count() != targets.Count || !menu.ChoicesFor(Catalog, Progress, caster).Contains(spell))
        {
            return false;
        }
        return FieldMagic.Cast(Catalog, Progress, caster, Catalog.Abilities[spell], targets.Select(InventoryMember).ToArray(), 0, targets.Count > 1, HighSpellCost, Configuration.BattleAssistance);
    }
}
