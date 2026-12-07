using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private const int LightMagicRefinement = 100;
    private static readonly IReadOnlySet<int> ArmoryAttackSpells = new HashSet<int> { 3, 6, 9, 14, 15, 18, 49 };

    internal bool CanTrainStrategicArmoryMagic()
    {
        return session.State.CharacterVitals is { } vitals && (vitals.GuardianForces[3].Flags & 1) != 0 &&
            vitals.GuardianForceAbilities(3).Any(ability => ability.Ability == LightMagicRefinement) &&
            session.State.Economy?.Items.Any(stock => stock.ItemId == 150 && stock.Count >= 3) == true;
    }

    internal bool TryRestoreStrategicArmoryParty()
    {
        if (session.State.Scene != SceneKind.WorldMap || HasPendingBattle || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None ||
            session.State.CharacterVitals is not { } vitals || vitals.GuardianForces.Count(guardian => (guardian.Flags & 1) != 0 && guardian.HitPoints == 0) < 2 ||
            session.State.Economy?.Items.Any(stock => stock.ItemId == 35 && stock.Count > 0) != true ||
            FieldItemCatalog.FieldItem(35) is not { SupportsRestUse: true, Type: 6, TargetFlags: 55 })
        {
            return false;
        }
        return Apply(new(PlayerActionKind.UseFieldItem, 35, Quantity: 0)).Accepted;
    }

    internal bool TryPrepareStrategicArmoryMagic(bool preparePrisonDefense = false)
    {
        if (HasPendingBattle || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None ||
            session.State.CharacterVitals is not { } vitals || session.State.Economy is not { } economy ||
            !vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Order().SequenceEqual((byte[])[0, 1, 2]))
        {
            return false;
        }
        const int zell = 1;
        const int siren = 3;
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        int[] reserves = Enumerable.Range(0, vitals.Records.Length).Where(row => IsFinalReserve(vitals, row, active)).ToArray();
        int sirenOwner = reserves.FirstOrDefault(row => (vitals.Records[row].Junction.GuardianForces & 1 << siren) != 0, -1);
        bool canTeachSpeed = preparePrisonDefense && economy.Items.Any(item => item.ItemId == 90 && item.Count > 0) &&
            FieldItemCatalog.FieldItem(90) is { SupportsGuardianForceUse: true, Type: 17, Power: 55 };
        if (sirenOwner >= 0 && (vitals.GuardianForces[siren].HasLearnedAbility(55) || canTeachSpeed) &&
            Apply(new(PlayerActionKind.ReassignGuardianForce, zell, Text: FormattableString.Invariant($"{siren}"), Quantity: sirenOwner)).Accepted)
        {
            return true;
        }
        if (TryPrepareStrategicChandelierGuardianLoadout(preferSpeed: true))
        {
            return true;
        }

        const int irvine = 2;
        const int hpPassive = 39;
        const int magicPassive = 49;
        const int speedPassive = 55;
        const int holy = 14;
        int slots = vitals.JunctionAbilitySlots(irvine);
        IReadOnlySet<int> learned = vitals.JunctionLearnedAbilities(irvine);
        int supportPassive = preparePrisonDefense && learned.Contains(speedPassive) ? speedPassive : magicPassive;
        bool armorPrepared = preparePrisonDefense && slots >= 3 && learned.Contains(46) && learned.Contains(47);
        (int Slot, int Ability)[] supportPassives = armorPrepared ? [(0, 47), (1, supportPassive), (2, 46)] :
            slots >= 2 && learned.Contains(hpPassive) && learned.Contains(supportPassive) ? [(0, hpPassive), (1, supportPassive)] : [];
        foreach ((int slot, int passive) in supportPassives)
        {
            if (slot < slots && learned.Contains(passive) && (byte)(vitals.Records[irvine].Junction.Abilities >> (slot * 8)) != passive &&
                Apply(new(PlayerActionKind.SetJunctionAbility, irvine, Text: FormattableString.Invariant($"{passive}"), Quantity: slot)).Accepted)
            {
                return true;
            }
        }

        var definitions = assets.ReadNativeRefinementDefinitions();
        if (TryRefine(LightMagicRefinement, 150, holy, 0, 4) || TryRefine(LightMagicRefinement, 74, 25, 3, 4) ||
            TryRefine(LightMagicRefinement, 74, 25, 2, 1) || TryRefine(LightMagicRefinement, 111, 23, preparePrisonDefense ? zell : irvine, 7))
        {
            return true;
        }
        foreach (byte row in active)
        {
            if (vitals.GetMagicCount(row, 15) == 0 && TryRefine(99, 27, 15, row, 1))
            {
                return true;
            }
        }
        foreach (int spell in new[] { holy, 6, 9, 18, 29 })
        {
            int donor = (spell == holy ? [0] : reserves).FirstOrDefault(row => vitals.GetMagicCount(row, spell) > 1 &&
                !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[row], spell), -1);
            if (donor < 0)
            {
                continue;
            }
            foreach (byte row in active.Where(row => vitals.GetMagicCount(row, spell) == 0))
            {
                if (TryMakeRoom(row, spell) || vitals.GetMagicCapacity(row, spell) == 0 &&
                    Apply(new(PlayerActionKind.TransferMagic, 1, Text: FormattableString.Invariant($"{donor}:{spell}:{row}"))).Accepted)
                {
                    return true;
                }
            }
        }
        return false;

        bool TryRefine(int ability, int ingredient, int spell, int row, int maximum)
        {
            if (!economy.Items.Any(stock => stock.ItemId == ingredient && stock.Count > 0) || !definitions.LearnedAbilities(vitals).Contains(ability))
            {
                return false;
            }
            int recipe = definitions.FindRecipeIndex(ability, ingredient);
            if (recipe < 0 || definitions.Recipe(ability, recipe) is not { } conversion || conversion.Output != spell)
            {
                return false;
            }
            if (TryMakeRoom(row, spell))
            {
                return true;
            }
            int existing = vitals.GetMagicCount(row, spell);
            int batches = Math.Min(Math.Min(maximum, (100 - existing) / conversion.OutputCount), definitions.MaximumBatches(vitals, economy, session.State.CardInventory, ability, recipe, row, requireLearnedGuardianLevel: GameplayPolicy.MenuRules.RequireLearnedGuardianRefinementLevel));
            return batches > 0 && Apply(new(PlayerActionKind.RefineItems, ability, Text: FormattableString.Invariant($"{recipe}:{row}"), Quantity: batches)).Accepted;
        }

        bool TryMakeRoom(int row, int spell) => active.Contains((byte)row) && vitals.GetMagicCapacity(row, spell) == 2 &&
            TryMakeRoomForStrategicMagic(vitals, row, active, reserves, ArmoryAttackSpells);
    }
}
