using System.Globalization;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class StrategicStatusCurePreparationInputs
{
    private NativeCharacterVitals? vitals;
    private NativeEconomy? economy;
    private NativeWorldControlState? controls;
    private NativeCommandSeal seals;
    private long catalogGeneration;
    private byte[] party = [];
    private byte[] additionalParty = [];
    private NativeItemStock[] items = [];
    private NativeCharacterVital[] characters = [];
    private NativeGuardianForceVital[] guardianForces = [];
    private int allyCount;

    internal bool NeedsCheck(NativeCharacterVitals current, NativeEconomy? currentEconomy, NativeWorldControlState? currentControls, NativeCommandSeal currentSeals, long currentGeneration, bool menuAvailable, int currentAllyCount = 3)
    {
        if (!menuAvailable)
        {
            Clear();
            return false;
        }
        if (ReferenceEquals(vitals, current) && ReferenceEquals(economy, currentEconomy) && ReferenceEquals(controls, currentControls) && seals == currentSeals && catalogGeneration == currentGeneration && party.AsSpan().SequenceEqual(current.CombatParty) && additionalParty.AsSpan().SequenceEqual(current.AdditionalCombatParty ?? []) && allyCount == currentAllyCount && SameMutableInputs(current, currentEconomy))
        {
            return false;
        }
        vitals = current;
        economy = currentEconomy;
        controls = currentControls;
        seals = currentSeals;
        catalogGeneration = currentGeneration;
        party = current.CombatParty.ToArray();
        additionalParty = current.AdditionalCombatParty?.ToArray() ?? [];
        allyCount = currentAllyCount;
        items = currentEconomy?.Items.ToArray() ?? [];
        characters = current.Records.Select(character => character with { Junction = character.Junction with { MagicJunctions = character.Junction.MagicJunctions.ToArray() }, MagicInventory = character.MagicInventory.ToArray() }).ToArray();
        guardianForces = current.GuardianForces.ToArray();
        return true;
    }

    private bool SameMutableInputs(NativeCharacterVitals current, NativeEconomy? currentEconomy)
    {
        if (!items.AsSpan().SequenceEqual(currentEconomy?.Items ?? []) || characters.Length != current.Records.Length || !guardianForces.AsSpan().SequenceEqual(current.GuardianForces))
        {
            return false;
        }
        for (int row = 0; row < characters.Length; row++)
        {
            NativeCharacterVital previous = characters[row];
            NativeCharacterVital next = current.Records[row];
            if (previous.CharacterId != next.CharacterId || previous.HitPoints != next.HitPoints || previous.Status != next.Status || previous.MemberFlags != next.MemberFlags || previous.Junction != next.Junction || !previous.MagicInventory.AsSpan().SequenceEqual(next.MagicInventory))
            {
                return false;
            }
        }
        return true;
    }

    internal void Clear()
    {
        vitals = null;
        economy = null;
        controls = null;
        party = [];
        additionalParty = [];
        items = [];
        characters = [];
        guardianForces = [];
    }
}

internal sealed partial class GameWorld
{
    private readonly StrategicStatusCurePreparationInputs statusCurePreparationInputs = new();
}

internal static partial class StrategicAutoPlayParty
{
    internal static PlayerAction? PlanStatusDefenseCureTransfer(NativeCharacterVitals vitals, IReadOnlyList<byte> active, IReadOnlyList<BattleActionDefinition> actions, Func<int, bool> available, Func<int, bool> protectedFromPetrify, Func<int, bool> hasInventoryCure)
    {
        if (vitals.MagicSystem.SharedMagicStock || vitals.MagicSystem.Reservations.Length != 0)
        {
            return null;
        }
        int magicAbility = ResolveCommandAbility(vitals, 2);
        int itemAbility = ResolveCommandAbility(vitals, 4);
        bool Equipped(int row, int ability) => ability != 0 && vitals.JunctionLearnedAbilities(row).Contains(ability) && Enumerable.Range(0, NativeCharacterJunction.EquippedCommandCount).Any(slot => (byte)(vitals.Records[row].Junction.Commands >> (8 * slot)) == ability);
        BattleActionDefinition[] cures = actions.Where(action => action.Available && action.Ability == BattleAbility.Magic && action.Allies && action.Id is >= 1 and <= 56 &&
            action.NativeAction is { Command: 2, KernelSection: 1, AttackType: 3, TargetFlags: byte flags, Statuses0: ushort statuses } native && native.ActionId == action.Id && (flags & 0x40) == 0 && (statuses & (1 << (int)NativeStatusId.Petrify)) != 0).ToArray();
        foreach (byte target in active)
        {
            if (!available(target) || !vitals.Records[target].HitPoints.IsPositive || (vitals.Records[target].Status & 0x35) != 0 || !Equipped(target, magicAbility) ||
                Equipped(target, itemAbility) && hasInventoryCure(target) || cures.Any(cure => MagicCastingService.Quote(vitals, target, cure.Id, MagicCastContext.Battle).Allowed) || !protectedFromPetrify(target))
            {
                continue;
            }
            foreach (BattleActionDefinition cure in cures)
            {
                if (vitals.GetMagicCount(target, cure.Id) != 0 || vitals.GetMagicCapacity(target, cure.Id) != 0)
                {
                    continue;
                }
                int donor = Enumerable.Range(0, vitals.Records.Length).Where(row => row != target && available(row) && vitals.GetMagicCount(row, cure.Id) > 1 &&
                    !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[row], cure.Id) && MagicJunctionPolicy.CanAccess(vitals, row, cure.Id)).OrderByDescending(row => vitals.GetMagicCount(row, cure.Id)).FirstOrDefault(-1);
                if (donor < 0)
                {
                    continue;
                }
                int amount = vitals.GetMagicCount(donor, cure.Id) / 2;
                NativeCharacterVitals candidate = vitals.TransferMagicStock(donor, target, cure.Id, amount, out MagicStockMutation mutation);
                if (mutation.Accepted == amount && MagicCastingService.Quote(candidate, target, cure.Id, MagicCastContext.Battle).Allowed)
                {
                    return new(PlayerActionKind.TransferMagic, amount, string.Create(CultureInfo.InvariantCulture, $"{donor}:{cure.Id}:{target}"));
                }
            }
        }
        return null;
    }
}
