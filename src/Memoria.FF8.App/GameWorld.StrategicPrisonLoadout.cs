using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private static readonly IReadOnlySet<int> PrisonLoadoutSpells = new HashSet<int> { 13, 19, 21, 22, 23, 26, 29, 32, 35 };

    internal bool TryPrepareStrategicPrisonLoadout()
    {
        const int squall = 0;
        const int rinoa = 4;
        const int aura = 32;
        const int ultima = 19;
        const int leviathan = 7;

        if (HasPendingBattle || !Events.CanOpenFieldMenu || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None ||
            session.State.CharacterVitals is not { MagicSystem: { SharedMagicStock: false, Reservations.Length: 0 } } vitals ||
            session.State.Economy is not { } economy)
        {
            return false;
        }
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        if (!active.Order().SequenceEqual(new byte[] { squall, 1, rinoa }))
        {
            return false;
        }

        // NG-083: The earned Bahamut card and GF abilities fund an ordinary pre-guardian loadout.
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        int[] reserves = Enumerable.Range(0, vitals.Records.Length).Where(row => IsFinalReserve(vitals, row, active)).ToArray();
        if (vitals.GetMagicCount(rinoa, aura) < 100 &&
            (Refine(103, 161, aura, rinoa, magicOutput: true) || Refine(115, 96, 161, rinoa, magicOutput: false)))
        {
            return true;
        }
        if (vitals.GetMagicCount(rinoa, aura) == 100 && SetJunction(rinoa, 2, aura))
        {
            return true;
        }
        if ((vitals.Records[squall].Junction.GuardianForces & 1 << leviathan) != 0 &&
            vitals.GuardianForces[12].HasLearnedAbility(19) && vitals.GuardianForces[leviathan].HasLearnedAbility(19) &&
            Apply(new(PlayerActionKind.ReassignGuardianForce, rinoa, Text: FormattableString.Invariant($"{leviathan}"), Quantity: squall)).Accepted)
        {
            return true;
        }

        var magic = BattleResources.ReadPlayerNativeStatRules(vitals, rinoa).MagicRecords;
        int strength = vitals.GetMagicInventory(rinoa)
            .Where(stock => stock.Count > 0 && (vitals.Records[rinoa].Junction.MagicJunctions[1] == stock.SpellId ||
                !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[rinoa], stock.SpellId)))
            .MaxBy(stock => magic[stock.SpellId][24] * stock.Count)?.SpellId ?? 0;
        if (SetJunction(rinoa, 1, strength) || Equip(rinoa, 55, 0) || Equip(squall, 44, 40))
        {
            return true;
        }
        if (Refine(104, 68, ultima, squall, magicOutput: true))
        {
            return true;
        }
        if (vitals.GetMagicCount(squall, ultima) > 1)
        {
            foreach (int row in active.Where(row => row != squall && vitals.GetMagicCount(row, ultima) == 0))
            {
                if (MakeRoom(row, ultima) || vitals.GetMagicCapacity(row, ultima) == 0 &&
                    Apply(new(PlayerActionKind.TransferMagic, 1, Text: FormattableString.Invariant($"{squall}:{ultima}:{row}"))).Accepted)
                {
                    return true;
                }
            }
        }
        return false;

        bool MakeRoom(int row, int spell) => vitals.GetMagicCapacity(row, spell) == 2 &&
            TryMakeRoomForStrategicMagic(vitals, row, active, reserves, PrisonLoadoutSpells, allowSplit: true);

        bool Refine(int ability, int ingredient, int output, int row, bool magicOutput)
        {
            if (magicOutput && !economy.Items.Any(item => item.ItemId == ingredient && item.Count > 0))
            {
                return false;
            }
            int recipe = definitions.FindRecipeIndex(ability, ingredient);
            if (recipe < 0 || definitions.Recipe(ability, recipe)?.Output != output)
            {
                return false;
            }
            if (magicOutput && MakeRoom(row, output))
            {
                return true;
            }
            int batches = definitions.MaximumBatches(vitals, economy, session.State.CardInventory, ability, recipe, row);
            return batches > 0 && Apply(new(PlayerActionKind.RefineItems, ability, Text: FormattableString.Invariant($"{recipe}:{row}"), Quantity: batches)).Accepted;
        }

        bool SetJunction(int row, int slot, int spell) =>
            spell > 0 && vitals.JunctionMagicSlotAvailable(row, slot) && vitals.Records[row].Junction.MagicJunctions[slot] != spell &&
            Apply(new(PlayerActionKind.ReassignJunctionMagic, row, Text: FormattableString.Invariant($"{spell}"), Quantity: slot)).Accepted;

        bool Equip(int row, int ability, int replace)
        {
            if (!vitals.JunctionLearnedAbilities(row).Contains(ability))
            {
                return false;
            }
            uint equipped = vitals.Records[row].Junction.Abilities;
            int[] slots = Enumerable.Range(0, vitals.JunctionAbilitySlots(row)).ToArray();
            if (slots.Any(slot => (byte)(equipped >> (slot * 8)) == ability))
            {
                return false;
            }
            int destination = slots.FirstOrDefault(slot => (byte)(equipped >> (slot * 8)) == replace, -1);
            return destination >= 0 && Apply(new(PlayerActionKind.SetJunctionAbility, row, Text: FormattableString.Invariant($"{ability}"), Quantity: destination)).Accepted;
        }
    }
}
