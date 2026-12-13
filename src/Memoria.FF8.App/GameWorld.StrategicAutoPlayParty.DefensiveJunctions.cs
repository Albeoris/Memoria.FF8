using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static partial class StrategicAutoPlayParty
{
    private readonly record struct DefenseSpell(byte Id, ushort Mask, int Value);

    private static NativeCharacterVitals PreserveFocusedStatusDefenses(NativeCharacterVitals incoming, NativeCharacterVitals prepared, byte[] activeRows,
        Func<NativeCharacterVitals, int, int?, BattleNativePlayerStatRules> readRules, Func<int, bool> canEquip, (int Row, int Spell)? statusDefense)
    {
        ReadOnlySpan<int> statusIndices = BattleNativePlayerStatRules.StatusDefenseIndices;
        Span<byte> incomingSpells = stackalloc byte[4];
        Span<DefenseSpell> spells = stackalloc DefenseSpell[8];
        foreach (byte row in activeRows)
        {
            byte[] previous = incoming.Records[row].Junction.MagicJunctions;
            byte[] current = prepared.Records[row].Junction.MagicJunctions;
            bool present = false;
            bool unchanged = true;
            for (int slot = 15; slot < 19; slot++)
            {
                present |= previous[slot] != 0;
                unchanged &= previous[slot] == current[slot];
            }
            if (!present || unchanged || !canEquip(row) || !prepared.JunctionMagicSlotAvailable(row, 15))
            {
                continue;
            }
            int availableSlots = 1;
            while (availableSlots < 4 && prepared.JunctionMagicSlotAvailable(row, 15 + availableSlots))
            {
                availableSlots++;
            }
            int incomingCount = 0;
            bool unbound = false;
            for (int slot = 15; slot < 19; slot++)
            {
                byte spell = previous[slot];
                if (spell == 0 || !incoming.JunctionMagicSlotAvailable(row, slot) || incomingSpells[..incomingCount].Contains(spell) ||
                    !MagicJunctionPolicy.CanAccess(incoming, row, spell))
                {
                    continue;
                }
                incomingSpells[incomingCount++] = spell;
                unbound |= MagicJunctionPolicy.CanAccess(prepared, row, spell) && !NativeCharacterVitals.IsMagicJunctioned(prepared.Records[row], spell);
            }
            if (!unbound)
            {
                continue;
            }
            BattleNativePlayerStatRules rules = readRules(prepared, row, null);
            int spellCount = 0;
            for (int index = 0; index < incomingCount; index++)
            {
                AddDefenseSpell(spells, ref spellCount, prepared, row, incomingSpells[index], rules.MagicRecords);
            }
            for (int slot = 15; slot < 19; slot++)
            {
                AddDefenseSpell(spells, ref spellCount, prepared, row, current[slot], rules.MagicRecords);
            }
            ReadOnlySpan<DefenseSpell> cached = spells[..spellCount];
            ImmutableArray<byte> effective = rules.ProjectStatusResistances(prepared.GetMagicInventory(row));
            int focus = 0;
            int desired = 100;
            for (int bit = 0; bit < statusIndices.Length; bit++)
            {
                if (effective[statusIndices[bit]] >= 200)
                {
                    continue;
                }
                int value = FocusProtection(incomingSpells[..incomingCount], cached, bit);
                if (value > desired)
                {
                    focus = bit;
                    desired = value;
                }
            }
            bool protectsHealer = statusDefense is { } defender && defender.Row == row;
            while (CurrentProtection(prepared, row, availableSlots, cached, focus) < desired)
            {
                int bestGain = 0;
                int selectedSpell = 0;
                int selectedSlot = -1;
                current = prepared.Records[row].Junction.MagicJunctions;
                for (int index = 0; index < incomingCount; index++)
                {
                    byte spell = incomingSpells[index];
                    if (!MagicJunctionPolicy.CanAccess(prepared, row, spell) || NativeCharacterVitals.IsMagicJunctioned(prepared.Records[row], spell))
                    {
                        continue;
                    }
                    int contribution = Contribution(cached, spell, focus);
                    for (int slot = 15; slot < 15 + availableSlots; slot++)
                    {
                        if (protectsHealer && slot == 15)
                        {
                            continue;
                        }
                        int gain = contribution - Contribution(cached, current[slot], focus);
                        if (gain <= bestGain)
                        {
                            continue;
                        }
                        if (protectsHealer && Contribution(cached, spell, (int)NativeStatusId.Petrify) < Contribution(cached, current[slot], (int)NativeStatusId.Petrify))
                        {
                            continue;
                        }
                        bestGain = gain;
                        selectedSpell = spell;
                        selectedSlot = slot;
                    }
                }
                if (selectedSlot < 0)
                {
                    break;
                }
                prepared = MagicJunctionPolicy.Assign(prepared, row, selectedSlot, selectedSpell);
            }
        }
        return prepared;
    }

    private static void AddDefenseSpell(Span<DefenseSpell> spells, ref int count, NativeCharacterVitals party, int row, byte spell, ImmutableArray<ImmutableArray<byte>> records)
    {
        if (spell == 0 || spell >= records.Length)
        {
            return;
        }
        for (int index = 0; index < count; index++)
        {
            if (spells[index].Id == spell)
            {
                return;
            }
        }
        ImmutableArray<byte> record = records[spell];
        spells[count++] = new(spell, (ushort)(record[40] | record[41] << 8), record[37] * party.Definitions.ProjectJunctionQuantity(party.GetMagicCount(row, spell)) / 100);
    }

    private static int CurrentProtection(NativeCharacterVitals party, int row, int availableSlots, ReadOnlySpan<DefenseSpell> spells, int bit)
    {
        int total = 100;
        for (int slot = 15; slot < 15 + availableSlots; slot++)
        {
            total += Contribution(spells, party.Records[row].Junction.MagicJunctions[slot], bit);
        }
        return Math.Min(200, total);
    }

    private static int FocusProtection(ReadOnlySpan<byte> selected, ReadOnlySpan<DefenseSpell> spells, int bit)
    {
        int total = 100;
        foreach (byte spell in selected)
        {
            total += Contribution(spells, spell, bit);
        }
        return Math.Min(200, total);
    }

    private static int Contribution(ReadOnlySpan<DefenseSpell> spells, byte spell, int bit)
    {
        foreach (DefenseSpell candidate in spells)
        {
            if (candidate.Id == spell)
            {
                return (candidate.Mask & 1 << bit) != 0 ? candidate.Value : 0;
            }
        }
        return 0;
    }
}
