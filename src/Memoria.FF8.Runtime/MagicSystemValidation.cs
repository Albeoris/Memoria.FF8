using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial record NativeCharacterVitals
{
    /// <summary>Validates persisted logical banks and ownership at publication boundaries, after transactional reconciliation.</summary>
    public void ValidateMagicSystemConsistency()
    {
        MagicSystem.Validate(Records.Length);
        ValidateMagicSystemConsistency(vitalsValidated: false);
    }

    internal void ValidateWithMagicSystemConsistency()
    {
        Validate();
        ValidateMagicSystemConsistency(vitalsValidated: true);
    }

    private void ValidateMagicSystemConsistency(bool vitalsValidated)
    {
        if (!MagicSystem.RequiresMemoriaFormat)
        {
            return;
        }
        HashSet<int>? sharedStock = null;
        for (int row = 0; row < Records.Length; row++)
        {
            HashSet<int> ids = [];
            foreach (NativeMagicStock stock in Records[row].MagicInventory.Concat(row == 0 ? MagicSystem.RecordZeroExtension : Array.Empty<NativeMagicStock>()))
            {
                if (stock.SpellId != 0 && stock.Count != 0 && (!SupportsStockedSpell(stock.SpellId) || stock.Count > 100 || !ids.Add(stock.SpellId)))
                {
                    throw new InvalidDataException("Saved logical magic bank has invalid or duplicate positive stock.");
                }
            }
            if (row == 0 && MagicSystem.SharedMagicStock)
            {
                sharedStock = ids;
            }
        }
        foreach (IGrouping<(int BankId, int SpellId, MagicCastContext Context), MagicCastReservation> group in MagicSystem.Reservations.GroupBy(r => (r.BankId, r.SpellId, r.Context)))
        {
            int mask = 0;
            foreach (MagicCastReservation reservation in group)
            {
                if ((mask & reservation.TicketMask) != 0 || MagicSystem.UnlimitedMagic && reservation.TicketMask != 0 || MagicSystem.InfiniteMagic && !MagicSystem.UnlimitedMagic && System.Numerics.BitOperations.PopCount((uint)reservation.TicketMask) != reservation.Count - reservation.CommittedCount || (reservation.BankId == -1) != MagicSystem.SharedMagicStock || MagicSystem.CommittedActionIds.Contains(reservation.ActionId, StringComparer.Ordinal)
                    || reservation.PreservesStock && (reservation.Context != MagicCastContext.Battle || MagicSystem.InfiniteMagic || MagicSystem.UnlimitedMagic || reservation.TicketMask != 0))
                {
                    throw new InvalidDataException("Saved magic reservations overlap or contradict their active storage rules.");
                }
                mask |= reservation.TicketMask;
            }
        }
        if (sharedStock is null)
        {
            return;
        }
        HashSet<int> owners = [];
        ImmutableArray<ImmutableArray<GuardianForceAbilityTemplate>> templates = default;
        for (int row = 0; row < Records.Length; row++)
        {
            IReadOnlySet<int>? learned = null;
            byte[] junctions = Records[row].Junction.MagicJunctions;
            for (int slot = 0; slot < 19; slot++)
            {
                byte spell = junctions[slot];
                if (spell == 0)
                {
                    continue;
                }
                if (sharedStock.Contains(spell))
                {
                    if (!vitalsValidated)
                    {
                        Validate();
                        vitalsValidated = true;
                    }
                    learned ??= ReadJunctionLearnedAbilities(row, ref templates);
                    if (JunctionMagicSlotAvailable(learned, slot) && owners.Add(spell))
                    {
                        continue;
                    }
                }
                throw new InvalidDataException("Saved magic has invalid, depleted or duplicate active Junction ownership.");
            }
        }
    }
}
