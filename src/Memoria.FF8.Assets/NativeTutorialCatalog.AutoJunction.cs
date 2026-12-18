using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class NativeTutorialCatalog
{
    /// <summary>Original Junction Auto: 4DC439, priority tables B885C8/B885D8/B885E8 and greedy selectors 4DFDE0/4DFE90.</summary>
    public NativeCharacterVitals AutoJunction(NativeCharacterVitals party, int row, int priority)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, 8u);
        return AutoJunction(party, row, priority, kernel, allowElementalJunctions: true, reservedSpell: 0);
    }

    public static NativeCharacterVitals AutoJunctionAttack(NativeCharacterVitals party, int row, ReadOnlySpan<byte> kernel, int reservedSpell, ushort preferredStatusAttack = 0)
    {
        return AutoJunctionAttack(party, row, kernel, reservedSpell, preferredStatusAttack, preserveStatusDefense: false);
    }

    public static NativeCharacterVitals AutoJunctionAttack(NativeCharacterVitals party, int row, ReadOnlySpan<byte> kernel, int reservedSpell, ushort preferredStatusAttack, bool preserveStatusDefense)
    {
        return AutoJunction(party, row, priority: 0, kernel, allowElementalJunctions: false, reservedSpell, preferredStatusAttack, preserveStatusDefense);
    }

    private static NativeCharacterVitals AutoJunction(NativeCharacterVitals party, int row, int priority, ReadOnlySpan<byte> kernel, bool allowElementalJunctions, int reservedSpell, ushort preferredStatusAttack = 0, bool preserveStatusDefense = false)
    {
        ArgumentNullException.ThrowIfNull(party);
        party.Validate();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, (uint)party.Records.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)priority, 3u);
        ReadOnlySpan<byte> magicRecords = NativeKernelDirectory.ReadMagic(kernel, NativeKernelDirectory.Read(kernel));
        int magicCount = magicRecords.Length / NativeKernelDirectory.MagicRecordSize;
        // The authenticated executable fixes these three orders; they are not inferred from host menu positions.
        byte[][] priorities =
        [
            [1, 5, 6, 7, 8, 0, 2, 3, 4, 9, 10, 11, 12],
            [3, 5, 0, 1, 2, 4, 6, 7, 8, 9, 10, 11, 12],
            [0, 2, 4, 6, 10, 12, 1, 3, 5, 7, 8, 9, 11]
        ];
        NativeCharacterVital character = party.Records[row];
        NativeCharacterStatPolicy? policy = party.Definitions.FindStatPolicy(character.CharacterId);
        int level = party.CharacterLevel(character);
        byte[] junctions = character.Junction.MagicJunctions.ToArray();
        for (int slot = 0; slot < (preserveStatusDefense ? 15 : 19); slot++)
        {
            if (policy is null || policy.AllowsJunctionSlot(slot))
            {
                junctions[slot] = 0;
            }
        }
        NativeMagicStock[] inventory = party.GetMagicInventory(row).Where(stock => stock.SpellId != 0 && stock.SpellId != reservedSpell && stock.Count != 0 &&
            !junctions.AsSpan(0, 19).Contains(stock.SpellId) &&
            (!party.MagicSystem.SharedMagicStock || MagicJunctionPolicy.GetOwner(party, stock.SpellId) is not int owner || owner == row)).ToArray();
        HashSet<int> remaining = Enumerable.Range(0, inventory.Length).ToHashSet();
        if (inventory.Any(stock => stock.SpellId >= magicCount))
        {
            throw new InvalidDataException("Original Auto junction stock has no magic kernel record.");
        }
        foreach (int category in priorities[priority])
        {
            if ((!allowElementalJunctions && category is 9 or 11) || (preserveStatusDefense && category == 12))
            {
                continue;
            }
            int destination = category < 11 ? category : category == 11 ? 11 : 15;
            int count = category < 11 ? party.IsJunctionSlotEffective(row, destination) ? 1 : 0 : Enumerable.Range(destination, 4).Count(slot => party.IsJunctionSlotEffective(row, slot));
            for (int repeat = 0; repeat < count; repeat++)
            {
                int selected = -1;
                int maximum = 0;
                int maximumPreferred = 0;
                for (int index = 0; index < inventory.Length; index++)
                {
                    if (!remaining.Contains(index))
                    {
                        continue;
                    }
                    NativeMagicStock stock = inventory[index];
                    ReadOnlySpan<byte> magic = magicRecords.Slice(stock.SpellId * NativeKernelDirectory.MagicRecordSize, NativeKernelDirectory.MagicRecordSize);
                    int coefficient = category switch
                    {
                        < 9 => policy is null ? unchecked((sbyte)magic[0x17 + category]) : magic[0x17 + category],
                        9 => BitOperations.PopCount((uint)magic[0x20]) * magic[0x21],
                        10 => BitOperations.PopCount((uint)BinaryPrimitives.ReadUInt16LittleEndian(magic[0x26..])) * magic[0x24],
                        11 => party.Definitions.ElementalDefense?.FindSpell(stock.SpellId)?.Percentages.Sum(value => (int)value) ?? BitOperations.PopCount((uint)magic[0x22]) * magic[0x23],
                        12 => BitOperations.PopCount((uint)BinaryPrimitives.ReadUInt16LittleEndian(magic[0x28..])) * magic[0x25],
                        _ => throw new InvalidDataException("Original Auto junction priority category is invalid.")
                    };
                    int score = policy is not null && category < 9
                        ? party.Definitions.ProjectStatJunctionBonus(character.CharacterId, category, coefficient, stock.Count, level)
                        : coefficient * unchecked((sbyte)stock.Count);
                    int preferred = category == 10 && preferredStatusAttack != 0 && (BinaryPrimitives.ReadUInt16LittleEndian(magic[0x26..]) & preferredStatusAttack) != 0 ? magic[0x24] * stock.Count : 0;
                    if (preferred > maximumPreferred || preferred == maximumPreferred && score > maximum)
                    {
                        maximum = score;
                        maximumPreferred = preferred;
                        selected = index;
                    }
                }
                if (selected >= 0)
                {
                    remaining.Remove(selected);
                    junctions[destination + repeat] = inventory[selected].SpellId;
                }
            }
        }
        if (!allowElementalJunctions && junctions.AsSpan().SequenceEqual(character.Junction.MagicJunctions))
        {
            return party;
        }
        NativeCharacterVital[] records = party.Records.ToArray();
        records[row] = character with { Junction = character.Junction with { MagicJunctions = junctions } };
        NativeCharacterVitals result = (party with { Records = records }).RebuildMagicMenuRow(row);
        return result.RebuildParty();
    }
}
