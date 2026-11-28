using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private NativeCharacterVitals? strategicAutoPlayPreparedVitals;
    private byte[]? strategicAutoPlayJunctionKernel;
    internal Func<bool>? ReadStrategicAutoPlayPartyEnabled { get; set; }
    internal bool StrategicAutoPlayPartyEnabled => ReadStrategicAutoPlayPartyEnabled?.Invoke() == true;

    internal bool PrepareStrategicAutoPlayParty(bool seedScan)
    {
        if (session.State.CharacterVitals is not { } vitals)
        {
            return false;
        }
        if (!seedScan && ReferenceEquals(vitals, strategicAutoPlayPreparedVitals))
        {
            return true;
        }

        strategicAutoPlayJunctionKernel ??= assets.ReadResource(new ResourceKey("main/kernel.bin"));
        NativeCharacterVitals prepared = StrategicAutoPlayParty.Prepare(vitals, EffectiveBattleAllyCount, strategicAutoPlayJunctionKernel, seedScan);
        if (!ReferenceEquals(vitals, prepared))
        {
            session.SetCharacterVitals(prepared, updateFieldCheckpoints: true);
        }
        strategicAutoPlayPreparedVitals = session.State.CharacterVitals;
        return true;
    }
}

internal static class StrategicAutoPlayParty
{
    internal const int ScanSpell = 50;
    private const int StrengthJunction = 2;
    private const int EncNone = 81;

    internal static NativeCharacterVitals Prepare(NativeCharacterVitals original, int partyCapacity, byte[] kernel, bool seedScan)
    {
        NativeCharacterVitals party = original;
        if (seedScan)
        {
            for (int row = 0; row < party.Records.Length; row++)
            {
                int missing = 100 - party.GetMagicCount(row, ScanSpell);
                if (missing > 0)
                {
                    party = party.ChangeMagicStock(row, ScanSpell, missing, MagicOperationReason.ScriptReward, out MagicStockMutation change);
                    if (change.Accepted != missing)
                    {
                        throw new InvalidOperationException($"Strategic autoplay needs space for Scan in character record {row}.");
                    }
                }
            }
        }

        party = DisableEncNone(party);
        byte[] activeRows = party.GetBattlePartyRows(partyCapacity);
        if (activeRows.Length == 0)
        {
            return party;
        }

        int magicAbility = ResolveCommandAbility(party, 2);
        int drawAbility = ResolveCommandAbility(party, 6);
        int summonAbility = ResolveCommandAbility(party, 3);
        int itemAbility = ResolveCommandAbility(party, 4);
        byte[] roster = [.. activeRows, .. Enumerable.Range(0, party.Records.Length).Where(party.IsRosterMember).Select(row => (byte)row).Except(activeRows)];
        party = BalanceGuardianForces(party, roster, activeRows.Length, magicAbility, drawAbility);
        for (int row = 0; row < party.Records.Length; row++)
        {
            byte[] junctions = party.Records[row].Junction.MagicJunctions;
            for (int slot = 0; slot < 19; slot++)
            {
                if (junctions[slot] != 0 && (junctions[slot] == ScanSpell || slot is 9 or >= 11 and < 15))
                {
                    party = MagicJunctionPolicy.Assign(party, row, slot, 0);
                }
            }
        }
        for (int index = 0; index < roster.Length; index++)
        {
            int row = roster[index];
            party = index % 2 == 0
                ? EquipCommands(party, row, [magicAbility, drawAbility, summonAbility, itemAbility])
                : EquipCommands(party, row, [magicAbility, drawAbility, itemAbility, summonAbility]);
            party = NativeTutorialCatalog.AutoJunctionAttack(party, row, kernel, ScanSpell);
        }
        return party;
    }

    internal static NativeCharacterVitals DisableEncNone(NativeCharacterVitals party)
    {
        for (int gf = 0; gf < party.GuardianForces.Length; gf++)
        {
            if (party.GuardianForces[gf] is { EncNoneDisabled: false } guardian && (guardian.Flags & 1) != 0 && guardian.HasLearnedAbility(EncNone))
            {
                party = party.SetGuardianForcePassiveAbilityEnabled(gf, EncNone, enabled: false);
            }
        }
        return party;
    }

    private static int ResolveCommandAbility(NativeCharacterVitals party, byte command)
    {
        int index = party.MenuDefinitions.CommandAbilityCommands.IndexOf(command);
        return index >= 0 ? 20 + index : 0;
    }

    private static NativeCharacterVitals BalanceGuardianForces(NativeCharacterVitals party, byte[] roster, int activeCount, int magicAbility, int drawAbility)
    {
        int[] counts = new int[party.Records.Length];
        int[] capacities = new int[counts.Length];
        bool[] strength = new bool[counts.Length];
        bool[] magic = new bool[counts.Length];
        bool[] draw = new bool[counts.Length];
        NativeGuardianForceVital[] guardians = party.GuardianForces;
        int[] acquired = Enumerable.Range(0, guardians.Length).Where(id => (guardians[id].Flags & 1) != 0)
            .OrderByDescending(id => magicAbility != 0 && guardians[id].HasLearnedAbility(magicAbility))
            .ThenByDescending(id => drawAbility != 0 && guardians[id].HasLearnedAbility(drawAbility))
            .ThenByDescending(id => guardians[id].HasLearnedAbility(StrengthJunction))
            .ToArray();
        HashSet<byte> activeRows = roster.Take(activeCount).ToHashSet();
        for (int index = 0; index < roster.Length; index++)
        {
            capacities[roster[index]] = acquired.Length / roster.Length + (index < acquired.Length % roster.Length ? 1 : 0);
        }
        foreach (int id in acquired)
        {
            ushort mask = (ushort)(1 << id);
            int current = Array.FindIndex(party.Records, record => (record.Junction.GuardianForces & mask) != 0);
            bool hasStrength = guardians[id].HasLearnedAbility(StrengthJunction);
            bool hasMagic = magicAbility != 0 && guardians[id].HasLearnedAbility(magicAbility);
            bool hasDraw = drawAbility != 0 && guardians[id].HasLearnedAbility(drawAbility);
            int destination = roster.Where(row => counts[row] < capacities[row])
                .OrderByDescending(row => activeRows.Contains(row) && hasMagic && !magic[row])
                .ThenByDescending(row => activeRows.Contains(row) && hasDraw && !draw[row])
                .ThenByDescending(row => activeRows.Contains(row) && hasStrength && !strength[row])
                .ThenBy(row => counts[row])
                .ThenBy(row => row != current)
                .First();
            counts[destination]++;
            strength[destination] |= hasStrength;
            magic[destination] |= hasMagic;
            draw[destination] |= hasDraw;
            if (current != destination)
            {
                party = current < 0 ? party.ToggleGuardianForceJunction(destination, id) : party.ReassignGuardianForceJunction(destination, id, current);
            }
        }
        return party;
    }

    private static NativeCharacterVitals EquipCommands(NativeCharacterVitals party, int row, int[] priority)
    {
        IReadOnlySet<int> learned = party.JunctionLearnedAbilities(row);
        uint commands = party.Records[row].Junction.Commands;
        int[] current = [(byte)commands, (byte)(commands >> 8), (byte)(commands >> 16)];
        int[] desired = priority.Concat(current).Where(ability => ability != 0 && learned.Contains(ability)).Distinct().Take(current.Length).ToArray();
        for (int slot = 0; slot < current.Length; slot++)
        {
            int ability = slot < desired.Length ? desired[slot] : 0;
            if ((byte)(party.Records[row].Junction.Commands >> (8 * slot)) != ability)
            {
                party = party.SetJunctionAbility(row, slot, ability, command: true);
            }
        }
        return party;
    }
}
