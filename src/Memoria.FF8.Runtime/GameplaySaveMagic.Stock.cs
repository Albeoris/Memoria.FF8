using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial record GameplaySaveMagic
{
    internal GameplaySaveCharacters TransferStock(GameplaySaveCharacters source, SavedStockIdentity? installed)
    {
        HashSet<byte> changed = SavedStockIdentity.Changes(SpellIdentities, installed, NativeMagicStock.MaximumSpellId);
        if (changed.Count == 0)
        {
            return source;
        }
        NativeMagicStock empty = new(0, 0);
        NativeMagicStock[] FilterSlots(IEnumerable<NativeMagicStock> stock) => stock.Select(slot => changed.Contains(slot.SpellId) ? empty : slot).ToArray();
        NativeMagicStock[] FilterExtension(IEnumerable<NativeMagicStock> stock) => stock.Where(slot => !changed.Contains(slot.SpellId)).ToArray();
        byte[] FilterMasks(IEnumerable<byte> masks) => masks.Select((mask, spell) => changed.Contains((byte)spell) ? (byte)0 : mask).ToArray();
        NativeCharacterVital TransferRecord(NativeCharacterVital record)
        {
            byte[] junctions = record.Junction.MagicJunctions.Select(spell => changed.Contains(spell) ? (byte)0 : spell).ToArray();
            return record with { MagicInventory = FilterSlots(record.MagicInventory), Junction = record.Junction with { MagicJunctions = junctions } };
        }
        NewGamePlusDreamMagicBank TransferDreamBank(NewGamePlusDreamMagicBank bank)
        {
            return bank with { Stock = [.. FilterSlots(bank.Stock)], FieldMasks = [.. FilterMasks(bank.FieldMasks)], BattleMasks = [.. FilterMasks(bank.BattleMasks)] };
        }
        return source with
        {
            Records = source.Records.Select(TransferRecord).ToArray(),
            Magic = this with { SpellIdentities = installed, RecordZeroExtension = FilterExtension(RecordZeroExtension), PersonalFieldMasks = PersonalFieldMasks.Select(row => FilterMasks(row)).ToArray(), SharedFieldMasks = FilterMasks(SharedFieldMasks) },
            NewGamePlusDreamMagicBackup = source.NewGamePlusDreamMagicBackup?.ToImmutableSortedDictionary(pair => pair.Key, pair => TransferDreamBank(pair.Value)),
            NewGamePlusDreamMagicExtensionBackup = source.NewGamePlusDreamMagicExtensionBackup is { } extension ? [.. FilterExtension(extension)] : null
        };
    }

    internal ImmutableArray<uint> TransferKnownMagic(ImmutableArray<uint> words, SavedStockIdentity? installed)
    {
        HashSet<byte> changed = SavedStockIdentity.Changes(SpellIdentities, installed, NativeMagicStock.MaximumSpellId);
        if (changed.Count == 0)
        {
            return words;
        }
        var result = words.ToBuilder();
        foreach (byte spell in changed)
        {
            int bit = spell - 1;
            result[bit / 32] &= ~(1u << (bit % 32));
        }
        return result.MoveToImmutable();
    }
}
