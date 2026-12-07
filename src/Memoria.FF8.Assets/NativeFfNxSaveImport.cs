using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

internal static class NativeFfNxSaveImport
{
    private const int InventoryBlockOffset = 0x1600;
    private const int AbilityBlockOffset = 0x1810;
    private const int ExtensionHeaderSize = 12;
    private const int GuardianCount = 16;
    private const int NativeGuardianRecordSize = 68;
    private const int NativeAbilityBytes = 16;
    private const int NativeBankOffset = 20;

    internal sealed record Resolved(byte[] Block, NativeGuardianForceLearnedBank[] Learned, NativeItemStock[]? Items);

    internal static bool HasExtensionMarker(ReadOnlySpan<byte> block)
    {
        return block.Slice(InventoryBlockOffset, 4).SequenceEqual("FXIM"u8) || block.Slice(AbilityBlockOffset, 4).SequenceEqual("FXAB"u8);
    }

    public static Resolved Read(byte[] original, NativeGuardianForceAbilityResource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        Dictionary<int, int> identities = resource.SourceMap.Rules.ToDictionary(rule => rule.SourceId, rule => rule.CanonicalId);
        byte Translate(int source, string owner)
        {
            if (source == 0)
            {
                return 0;
            }
            if (!identities.TryGetValue(source, out int canonical))
            {
                throw new NotSupportedException($"Native save {owner} references source GF ability {source} without an approved canonical identity.");
            }
            return (byte)canonical;
        }

        int bankSize = GuardianCount * NativeAbilityBytes;
        ReadOnlySpan<byte> abilities = ReadExtension(original, AbilityBlockOffset, "FXAB"u8, GuardianCount, bankSize * 2);
        byte[] block = original.ToArray();
        NativeGuardianForceLearnedBank[] learned = new NativeGuardianForceLearnedBank[GuardianCount];
        for (int guardian = 0; guardian < GuardianCount; guardian++)
        {
            int record = NativePcSaveData.MainOffset + guardian * NativeGuardianRecordSize;
            ReadOnlySpan<byte> low = original.AsSpan(record + NativeBankOffset, NativeAbilityBytes);
            if (!abilities.IsEmpty && !low.SequenceEqual(abilities.Slice(guardian * NativeAbilityBytes, NativeAbilityBytes)))
            {
                throw new InvalidDataException($"FFNx GF {guardian} has a stale learned-bank echo. No extension progress was imported.");
            }
            NativeGuardianForceLearnedBank bank = new((ulong)(low[0] & 1), 0);
            for (int source = 1; source < 256; source++)
            {
                ReadOnlySpan<byte> bits = source < 128 ? low : abilities.IsEmpty ? default : abilities.Slice(bankSize + guardian * NativeAbilityBytes, NativeAbilityBytes);
                if (!bits.IsEmpty && (bits[(source & 127) / 8] & (1 << (source % 8))) != 0)
                {
                    bank = bank.Add(Translate(source, $"GF {guardian} learned bank"));
                }
            }
            learned[guardian] = bank;
            if (block[record + 64] != byte.MaxValue)
            {
                block[record + 64] = Translate(block[record + 64], $"GF {guardian} learning target");
            }
        }
        for (int character = 0; character < 8; character++)
        {
            int equipped = NativePcSaveData.MainOffset + 1088 + character * 152 + 80;
            for (int slot = 0; slot < 8; slot++)
            {
                byte source = original[equipped + slot];
                byte ability = source == byte.MaxValue ? (byte)0 : Translate(source, $"character {character} equipped slot {slot}");
                NativeGuardianForceAbilityKind? extensionKind = resource.Extensions.FirstOrDefault(entry => entry.Ability == ability)?.Kind;
                if (ability != 0 && (slot < 4 ? ability is not (>= 20 and < 39) && extensionKind != NativeGuardianForceAbilityKind.Command : ability is not (>= 39 and < 83) && extensionKind is not (NativeGuardianForceAbilityKind.Stat or NativeGuardianForceAbilityKind.Character or NativeGuardianForceAbilityKind.Party)))
                {
                    throw new InvalidDataException($"FFNx character {character} equipped ability {source} is incompatible with its saved slot.");
                }
                block[equipped + slot] = ability;
            }
        }

        ReadOnlySpan<byte> items = ReadExtension(original, InventoryBlockOffset, "FXIM"u8, NativeEconomy.ExtendedItemSlotCount, NativeEconomy.ExtendedItemSlotCount * 2);
        if (items.IsEmpty)
        {
            return new(block, learned, null);
        }
        if (!items[..(NativeEconomy.ItemSlotCount * 2)].SequenceEqual(original.AsSpan(NativePcSaveData.MainOffset + 2804, NativeEconomy.ItemSlotCount * 2)))
        {
            throw new InvalidDataException("FFNx inventory has a stale echo of the original 198 slots. No extension inventory was imported.");
        }
        NativeItemStock[] inventory = new NativeItemStock[NativeEconomy.ExtendedItemSlotCount];
        HashSet<byte> ids = [];
        for (int slot = 0; slot < inventory.Length; slot++)
        {
            byte id = items[slot * 2];
            byte count = items[slot * 2 + 1];
            if (count > 100 || (id == 0) != (count == 0) || id != 0 && !ids.Add(id))
            {
                throw new InvalidDataException($"FFNx inventory slot {slot} has malformed or duplicate stock.");
            }
            inventory[slot] = new(id, count);
        }
        return new(block, learned, inventory);
    }

    private static ReadOnlySpan<byte> ReadExtension(ReadOnlySpan<byte> original, int offset, ReadOnlySpan<byte> marker, int expectedCount, int dataSize)
    {
        ReadOnlySpan<byte> header = original.Slice(offset, ExtensionHeaderSize);
        if (!header[..4].SequenceEqual(marker))
        {
            return [];
        }
        ReadOnlySpan<byte> data = original.Slice(offset + ExtensionHeaderSize, dataSize);
        uint hash = 2166136261;
        foreach (byte value in data)
        {
            hash = unchecked((hash ^ value) * 16777619);
        }
        if (BinaryPrimitives.ReadUInt16LittleEndian(header[4..]) != 1 || BinaryPrimitives.ReadUInt16LittleEndian(header[6..]) != expectedCount || BinaryPrimitives.ReadUInt32LittleEndian(header[8..]) != hash)
        {
            throw new InvalidDataException($"FFNx save block at 0x{offset:X} has an unsupported version, extent or checksum.");
        }
        return data;
    }
}
