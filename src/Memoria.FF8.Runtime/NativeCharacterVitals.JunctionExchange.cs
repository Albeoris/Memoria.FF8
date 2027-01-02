namespace Memoria.FF8.Runtime;

public sealed partial record NativeCharacterVitals
{
    /// <summary>4CB4A0 exchanges both saved junction packages; the menu then rebuilds all eight rows through4BFD40.</summary>
    public NativeCharacterVitals ExchangeJunctions(int sourceRow, int targetRow)
    {
        Validate();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)sourceRow, (uint)Records.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)targetRow, (uint)Records.Length);
        if (sourceRow == targetRow)
        {
            throw new ArgumentException("Junction exchange requires distinct saved character rows.", nameof(targetRow));
        }
        if (MagicSystem.Reservations.Length != 0)
        {
            throw new InvalidOperationException("Junction exchange requires all pending magic casts to finish.");
        }
        if (ExchangesExtendedPersonalMagicBank(sourceRow, targetRow))
        {
            throw new NotSupportedException("Junction exchange cannot move an extended personal magic bank into a thirty-two-slot character record.");
        }
        NativeCharacterVitals next = DeepCopy();
        NativeCharacterVital source = next.Records[sourceRow];
        NativeCharacterVital target = next.Records[targetRow];
        uint restricted = 0;
        foreach (int id in source.Junction.GuardianForceAssignments.Concat(target.Junction.GuardianForceAssignments))
        {
            if (GetGuardianDefinition(id)?.Character is not null)
            {
                restricted |= 1u << id;
            }
        }
        next.Records[sourceRow] = source with { Junction = target.Junction with { GuardianForces = (target.Junction.GuardianForces & ~restricted) | (source.Junction.GuardianForces & restricted) } };
        next.Records[targetRow] = target with { Junction = source.Junction with { GuardianForces = (source.Junction.GuardianForces & ~restricted) | (target.Junction.GuardianForces & restricted) } };
        if (!MagicSystem.SharedMagicStock)
        {
            next.Records[sourceRow] = next.Records[sourceRow] with { MagicInventory = target.MagicInventory };
            next.Records[targetRow] = next.Records[targetRow] with { MagicInventory = source.MagicInventory };
            // Spent casts follow the exchanged personal stocks, so exchanging never refills them.
            (next.MagicSystem.PersonalFieldMasks[sourceRow], next.MagicSystem.PersonalFieldMasks[targetRow]) = (next.MagicSystem.PersonalFieldMasks[targetRow], next.MagicSystem.PersonalFieldMasks[sourceRow]);
            (next.MagicSystem.PersonalBattleMasks[sourceRow], next.MagicSystem.PersonalBattleMasks[targetRow]) = (next.MagicSystem.PersonalBattleMasks[targetRow], next.MagicSystem.PersonalBattleMasks[sourceRow]);
        }
        for (int row = 0; row < next.Records.Length; row++)
        {
            next = next.RebuildMenuRow(row);
        }
        if (restricted != 0)
        {
            next = next.ReconcileGuardianForceJunctions();
        }
        next.ValidateMagicSystemConsistency();
        return next;
    }

    /// <summary>After a party switch, exchanges junctions between outgoing and incoming combat rows at the same slot.</summary>
    public NativeCharacterVitals TransferJunctionsOnPartySwitch(byte[] outgoingParty)
    {
        if (MagicSystem.Reservations.Length != 0)
        {
            return this;
        }

        NativeCharacterVitals next = this;
        for (int slot = 0; slot < CombatParty.Length; slot++)
        {
            byte outgoing = outgoingParty[slot];
            byte incoming = CombatParty[slot];
            // A member selected in both parties keeps their own loadout, even if their slot differs.
            if (outgoing == byte.MaxValue || incoming == byte.MaxValue || CombatParty.Contains(outgoing) || outgoingParty.Contains(incoming) || ExchangesExtendedPersonalMagicBank(outgoing, incoming))
            {
                continue;
            }
            if (HasJunctionAssignments(next.Records[outgoing].Junction) && !HasJunctionAssignments(next.Records[incoming].Junction))
            {
                next = next.ExchangeJunctions(outgoing, incoming);
            }
        }
        return next;
    }

    private bool ExchangesExtendedPersonalMagicBank(int sourceRow, int targetRow)
    {
        return !MagicSystem.SharedMagicStock && (sourceRow == 0 || targetRow == 0) && MagicSystem.RecordZeroExtension.Length != 0;
    }

    private static bool HasJunctionAssignments(NativeCharacterJunction junction)
    {
        return junction.GuardianForces != 0 || junction.Commands != 0 || junction.Abilities != 0 || junction.MagicJunctions.Any(spell => spell != 0);
    }
}
