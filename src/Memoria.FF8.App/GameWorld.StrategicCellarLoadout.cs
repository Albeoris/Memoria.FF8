using System.Buffers.Binary;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    internal bool CanPrepareStrategicCellarLoadout()
    {
        if (session.State.CharacterVitals is not { } vitals || session.State.Economy is not { } economy ||
            !vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Order().SequenceEqual((byte[])[0, 1, 2]) ||
            new[] { 0, 1, 2, 3, 6, 7, 8, 10 }.Any(id => (vitals.GuardianForces[id].Flags & 1) == 0))
        {
            return false;
        }
        bool HasStock(int item, int count) => economy.Items.Any(entry => entry.ItemId == item && entry.Count >= count);
        return HasStock(146, 7) && HasStock(152, 2) && HasStock(75, 1) && HasStock(77, 1) && HasStock(78, 1) &&
            vitals.GetMagicCount(4, 3) + vitals.GetMagicCount(0, 3) >= 99 &&
            vitals.GetMagicCount(4, 9) >= 100 && vitals.GetMagicCount(3, 9) >= 60 &&
            vitals.GetMagicCount(1, 6) == 100 && vitals.GetMagicCount(2, 18) >= 29 &&
            assets.ReadNativeRefinementDefinitions().LearnedAbilities(vitals).Contains(97);
    }

    internal bool TryPrepareStrategicCellarLoadout()
    {
        NativeCharacterVitals vitals = session.State.CharacterVitals ?? throw new InvalidOperationException("Castle preparation requires the current character menu owners.");
        NativeEconomy economy = session.State.Economy ?? throw new InvalidOperationException("Castle preparation requires the current inventory.");
        (int Donor, int Target, int Spell, int Minimum)[] transfers = [(4, 0, 3, 99), (4, 0, 9, 80), (4, 1, 9, 20), (3, 1, 9, 80), (3, 0, 23, 67), (2, 1, 18, 29)];
        foreach (var transfer in transfers)
        {
            int amount = transfer.Minimum - vitals.GetMagicCount(transfer.Target, transfer.Spell);
            if (amount <= 0)
            {
                continue;
            }
            RequireAccepted(new(PlayerActionKind.TransferMagic, amount, Text: FormattableString.Invariant($"{transfer.Donor}:{transfer.Spell}:{transfer.Target}")));
            return true;
        }

        foreach ((int item, int guardian, int ability) in new[] { (78, 8, 43), (75, 2, 40), (77, 10, 42) })
        {
            if (vitals.GuardianForces[guardian].HasLearnedAbility(ability))
            {
                continue;
            }
            if (FieldItemCatalog.FieldItem(item) is not { SupportsGuardianForceUse: true, Type: 17 } teaching || teaching.Power != ability)
            {
                throw new NotSupportedException("The selected guardian teaching item changed.");
            }
            RequireAccepted(new(PlayerActionKind.UseFieldItem, item, Quantity: 16 + guardian));
            return true;
        }

        foreach ((int row, int ingredient, int spell, int target) in new[] { (0, 146, 9, 100), (1, 146, 9, 100), (2, 146, 9, 100), (1, 152, 18, 69) })
        {
            if (vitals.GetMagicCount(row, spell) >= target)
            {
                continue;
            }
            const int thunderRefinement = 97;
            NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
            int recipe = definitions.FindRecipeIndex(thunderRefinement, ingredient);
            if (recipe < 0 || definitions.Recipe(thunderRefinement, recipe) is not { OutputCount: 20, IngredientCount: 1 } conversion || conversion.Output != spell)
            {
                throw new NotSupportedException("The selected elemental refinement recipe changed.");
            }
            int batches = (target - vitals.GetMagicCount(row, spell) + conversion.OutputCount - 1) / conversion.OutputCount;
            if (definitions.MaximumBatches(vitals, economy, session.State.CardInventory, thunderRefinement, recipe, row, requireLearnedGuardianLevel: GameplayPolicy.MenuRules.RequireLearnedGuardianRefinementLevel) < batches)
            {
                throw new NotSupportedException("The selected castle preparation no longer has the required elemental materials.");
            }
            RequireAccepted(new(PlayerActionKind.RefineItems, thunderRefinement, Text: FormattableString.Invariant($"{recipe}:{row}"), Quantity: batches));
            return true;
        }

        strategicAutoPlayJunctionKernel ??= assets.ReadResource(new ResourceKey("main/kernel.bin"));
        NativeCharacterVitals prepared = StrategicCellarLoadout(vitals, strategicAutoPlayJunctionKernel);
        if (!prepared.Records.Select(record => record.Junction).Zip(vitals.Records.Select(record => record.Junction)).All(pair =>
            pair.First.GuardianForces == pair.Second.GuardianForces && pair.First.Abilities == pair.Second.Abilities &&
            pair.First.MagicJunctions.AsSpan().SequenceEqual(pair.Second.MagicJunctions)))
        {
            session.SetCharacterVitals(prepared, updateFieldCheckpoints: true);
            return true;
        }
        int[] partyRows = prepared.GetBattlePartyRows(EffectiveBattleAllyCount).Select(row => (int)row).ToArray();
        foreach (int row in partyRows)
        {
            if (prepared.Records[row].HitPoints.Minimum >= prepared.GetMagicMaximumHitPoints(row))
            {
                continue;
            }
            int caster = partyRows.FirstOrDefault(candidate =>
                prepared.Records[candidate] is { HitPoints.IsPositive: true } character && (character.Status & 0x15) == 0 &&
                MagicCastingService.Quote(prepared, candidate, 22, MagicCastContext.Field).Allowed, -1);
            if (caster >= 0 && Apply(new(PlayerActionKind.UseFieldMagic, 1, Text: FormattableString.Invariant($"{caster}:22:{row}"))).Accepted)
            {
                return true;
            }
        }
        return TryApplyStrategicFieldRecovery(99);

        void RequireAccepted(PlayerAction action)
        {
            if (!Apply(action).Accepted)
            {
                throw new NotSupportedException("The native field menu refused its requested castle preparation.");
            }
        }
    }

    internal static NativeCharacterVitals StrategicCellarLoadout(NativeCharacterVitals vitals, byte[] kernel)
    {
        // Keep the gunblade and glove users on opposite elements, with an independent fire backup.
        // Junction each attacker's learned Strength and elemental slots before assigning the remaining stock.
        foreach ((int row, int guardian) in new[] { (0, 0), (0, 3), (2, 1), (1, 7), (1, 6), (0, 2), (0, 10), (1, 8) })
        {
            int owner = Array.FindIndex(vitals.Records, record => (record.Junction.GuardianForces & (1 << guardian)) != 0);
            if (owner >= 0 && owner != row)
            {
                vitals = vitals.ReassignGuardianForceJunction(row, guardian, owner);
            }
        }
        int magicStart = BinaryPrimitives.ReadInt32LittleEndian(kernel.AsSpan(8));
        foreach ((int row, int attack) in new[] { (0, 3), (1, 6), (2, 2) })
        {
            vitals = NativeTutorialCatalog.AutoJunctionAttack(vitals, row, kernel, StrategicAutoPlayParty.ScanSpell);
            vitals = MagicJunctionPolicy.Assign(vitals, row, 9, attack);
            vitals = MagicJunctionPolicy.Assign(vitals, row, 11, 9);
            vitals = MagicJunctionPolicy.Assign(vitals, row, 12, 8);
            int strength = vitals.GetMagicInventory(row)
                .Where(stock => stock.SpellId is > 0 and < StrategicAutoPlayParty.ScanSpell && !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[row], stock.SpellId))
                .OrderByDescending(stock => kernel[magicStart + stock.SpellId * 60 + 24] * stock.Count)
                .First().SpellId;
            vitals = MagicJunctionPolicy.Assign(vitals, row, 1, strength);
        }
        return vitals.SetJunctionAbility(0, 0, 43, command: false).SetJunctionAbility(0, 1, 40, command: false)
            .SetJunctionAbility(0, 2, 42, command: false).SetJunctionAbility(1, 0, 43, command: false);
    }
}
