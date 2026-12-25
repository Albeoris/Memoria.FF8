using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private const ushort CastleCombatReadinessStatuses = (1 << (int)NativeStatusId.Ko) | (1 << (int)NativeStatusId.Petrify) |
        (1 << (int)NativeStatusId.Blind) | (1 << (int)NativeStatusId.Silence) | (1 << (int)NativeStatusId.Zombie);
    private NativeCharacterVitals? strategicAutoPlayPreparedVitals;
    private byte[]? strategicAutoPlayJunctionKernel;
    private int strategicAutoPlayPreparedBattleCount = -1;
    private int strategicAutoPlayPreparedUses = -1;
    private ushort strategicAutoPlayPreparedStatusAttack;
    internal Func<bool>? ReadStrategicAutoPlayPartyEnabled { get; set; }
    internal bool StrategicAutoPlayPartyEnabled => ReadStrategicAutoPlayPartyEnabled?.Invoke() == true;

    internal bool HasStrategicCastlePartyKnockouts(int minimum = 2)
    {
        return session.State.CharacterVitals is { } vitals && vitals.GetBattlePartyRows(EffectiveBattleAllyCount)
            .Count(row => vitals.Records[row] is { HitPoints.IsZero: true } actor && (actor.Status & 1) != 0) >= minimum;
    }

    internal bool HasStrategicCastlePartyReadinessDeficit()
    {
        return session.State.CharacterVitals is { } vitals && vitals.GetBattlePartyRows(EffectiveBattleAllyCount)
            .Any(row => vitals.Records[row] is var actor && (!actor.HitPoints.IsPositive || (actor.Status & CastleCombatReadinessStatuses) != 0));
    }

    internal void PrepareStrategicCastleRetreat()
    {
        if (session.State.CharacterVitals is not { } vitals || !HasStrategicCastlePartyKnockouts() ||
            vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Where(row => vitals.Records[row] is { HitPoints.IsPositive: true, Status: var status } &&
                (status & 5) == 0).ToArray() is not [byte survivor])
        {
            return;
        }
        NativeCharacterVitals prepared = vitals;
        if (!prepared.JunctionMagicSlotAvailable(survivor, 2))
        {
            int guardian = Enumerable.Range(0, prepared.GuardianForces.Length)
                .Where(id => prepared.CanAssignGuardian(survivor, id) && prepared.GuardianForces[id].HasLearnedAbility(3))
                .OrderByDescending(id => prepared.GuardianForces[id].HasLearnedAbility(46))
                .ThenByDescending(id => prepared.GuardianForces[id].HasLearnedAbility(45))
                .FirstOrDefault(-1);
            if (guardian < 0)
            {
                return;
            }
            int owner = Array.FindIndex(prepared.Records, record => (record.Junction.GuardianForces & (1 << guardian)) != 0);
            prepared = owner < 0 ? prepared.ToggleGuardianForceJunction(survivor, guardian) : prepared.ReassignGuardianForceJunction(survivor, guardian, owner);
        }
        BattleNativePlayerStatRules rules = BattleResources.ReadPlayerNativeStatRules(prepared, survivor);
        int current = prepared.Records[survivor].Junction.MagicJunctions[2];
        int spell = prepared.GetMagicInventory(survivor)
            .Where(stock => stock.Count > 0 && MagicJunctionPolicy.CanAccess(prepared, survivor, stock.SpellId) &&
                (stock.SpellId == current || !NativeCharacterVitals.IsMagicJunctioned(prepared.Records[survivor], stock.SpellId)))
            .OrderByDescending(stock => rules.MagicRecords[stock.SpellId][25] * stock.Count)
            .Select(stock => (int)stock.SpellId).FirstOrDefault(current);
        if (spell != current)
        {
            prepared = MagicJunctionPolicy.Assign(prepared, survivor, 2, spell);
        }
        IReadOnlySet<int> learned = prepared.JunctionLearnedAbilities(survivor);
        uint abilities = prepared.Records[survivor].Junction.Abilities;
        int[] slots = Enumerable.Range(0, prepared.JunctionAbilitySlots(survivor)).ToArray();
        int AbilityAt(int slot) => (byte)(abilities >> (slot * 8));
        int best = learned.Where(ability => ability >= 39 && ability - 39 < rules.PassiveRecords.Length && rules.PassiveRecords[ability - 39][5] == 2)
            .OrderByDescending(ability => rules.PassiveRecords[ability - 39][6]).FirstOrDefault();
        if (best != 0 && !slots.Any(slot => AbilityAt(slot) == best))
        {
            int slot = slots.OrderByDescending(index => AbilityAt(index) == 0).ThenByDescending(index => AbilityAt(index) is >= 42 and <= 44).First();
            prepared = prepared.SetJunctionAbility(survivor, slot, best, command: false);
        }
        if (!ReferenceEquals(prepared, vitals))
        {
            session.SetCharacterVitals(prepared, updateFieldCheckpoints: true);
        }
    }

    internal bool HasStrategicCastlePreparationStock()
    {
        if (session.State.CharacterVitals is not { } vitals)
        {
            return false;
        }
        const ushort petrify = 1 << (int)NativeStatusId.Petrify;
        byte[] party = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        bool needsRevival = party.Any(row => vitals.Records[row] is { HitPoints.IsZero: true } target && (target.Status & 1) != 0);
        bool needsPetrifyCure = party.Any(row => (vitals.Records[row].Status & petrify) != 0);
        bool needsHealing = party.Any(row => vitals.Records[row] is { HitPoints.IsPositive: true } target && (target.Status & 0x45) == 0 &&
            target.HitPoints.Minimum * 2 < vitals.GetMagicMaximumHitPoints(row));
        if (!needsRevival && !needsPetrifyCure && !needsHealing)
        {
            return false;
        }
        return BattleResources.NativeActions.Any(action => action is { Command: 2, KernelSection: 1, ActionId: >= 1 and <= 56, TargetFlags: byte flags } && (flags & 0x40) == 0 &&
            (needsRevival && NativeCharacterVitals.IsFieldResurrectionMagic(action.AttackType) || action.AttackType == 3 && (needsPetrifyCure && (action.Statuses0 & petrify) != 0 || needsHealing && action.Power > 0)) &&
            Enumerable.Range(0, vitals.Records.Length).Any(row => vitals.IsMenuCharacterAvailable(row, session.State.WorldControls) &&
                vitals.Records[row] is { HitPoints.IsPositive: true } caster && (caster.Status & 0x15) == 0 &&
                MagicCastingService.Quote(vitals, row, action.ActionId, MagicCastContext.Field).Allowed));
    }

    internal bool TryRecoverStrategicTrainingGuardian(int guardian)
    {
        if (session.State.Scene != SceneKind.WorldMap || HasPendingBattle || session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.Resurrection) != false ||
            session.State.Economy is not { } economy || session.State.CharacterVitals?.GuardianForces[guardian] is not { HitPoints: 0 })
        {
            return false;
        }
        var recovery = economy.Items.Where(stock => stock.Count > 0)
            .Select(stock => (stock.ItemId, Item: FieldItemCatalog.FieldItem(stock.ItemId)))
            .Where(item => item.Item is { SupportsGuardianForceUse: true, Type: 4 or 5 } || item.Item is { SupportsRestUse: true, TargetFlags: byte flags } && (flags & 4) != 0)
            .OrderBy(item => item.Item!.SupportsRestUse)
            .FirstOrDefault();
        return recovery.Item is not null && Apply(new(PlayerActionKind.UseFieldItem, recovery.ItemId, Quantity: 16 + guardian)).Accepted &&
            session.State.CharacterVitals?.GuardianForces[guardian].HitPoints > 0;
    }

    private bool IsFinalReserve(NativeCharacterVitals vitals, int row, byte[] active)
    {
        return vitals.Records[row].CharacterId < 6 && !active.Contains((byte)row) && vitals.IsMenuCharacterAvailable(row, session.State.WorldControls);
    }

    internal bool HasStrategicFinalReserveDeficit()
    {
        if (session.State.CharacterVitals is not { } vitals)
        {
            return false;
        }
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        return Enumerable.Range(0, vitals.Records.Length).Any(row => IsFinalReserve(vitals, row, active) &&
            (!vitals.Records[row].HitPoints.IsPositive || (vitals.Records[row].Status & CastleCombatReadinessStatuses) != 0));
    }

    internal bool TryApplyStrategicFieldRecovery(int targetHealthPercent = 50, bool restoreCombatReadiness = false, bool includeFinalReserves = false)
    {
        bool menuAvailable = session.State.Scene switch
        {
            SceneKind.Field => Events.CanOpenFieldMenu,
            SceneKind.WorldMap => WorldScene is { CurrentDialogue: null, State.DrawPoint: null },
            _ => false
        };
        if (!menuAvailable || HasPendingBattle || session.State.CharacterVitals is not { } vitals)
        {
            return false;
        }
        byte[] party = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        IEnumerable<int> targets = party.Select(row => (int)row);
        if (includeFinalReserves)
        {
            targets = targets.Concat(Enumerable.Range(0, vitals.Records.Length).Where(row => IsFinalReserve(vitals, row, party)));
        }
        IEnumerable<int> casters = Enumerable.Range(0, vitals.Records.Length).OrderByDescending(caster => party.Contains((byte)caster));
        const ushort petrify = 1 << (int)NativeStatusId.Petrify;
        const ushort recoverableReadinessStatuses = CastleCombatReadinessStatuses & ~(1 << (int)NativeStatusId.Ko);
        ushort statusMask = restoreCombatReadiness ? recoverableReadinessStatuses : petrify;
        foreach (int row in targets)
        {
            NativeCharacterVital target = vitals.Records[row];
            ushort status = (ushort)(target.Status & statusMask);
            if (status == 0 || !target.HitPoints.IsPositive || target.HitPoints.Minimum != target.HitPoints.Maximum)
            {
                continue;
            }
            ushort priority = (ushort)(status & -status);
            if (TryApplyStrategicFieldCureItem(vitals, row, priority) || TryCastStrategicFieldRecovery(vitals, casters, row, priority))
            {
                return true;
            }
        }
        if (session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.Resurrection) != true)
        {
            foreach (int row in targets)
            {
                NativeCharacterVital target = vitals.Records[row];
                if (target.HitPoints.IsZero && (target.Status & 1) != 0 &&
                    (TryApplyStrategicFieldCureItem(vitals, row) || TryCastStrategicFieldRecovery(vitals, casters, row, revive: true)))
                {
                    return true;
                }
            }
        }
        foreach (int row in targets)
        {
            NativeCharacterVital target = vitals.Records[row];
            int hp = target.HitPoints.Minimum;
            if (hp <= 0 || hp != target.HitPoints.Maximum || (target.Status & 0x45) != 0 || hp * 100L > vitals.GetMagicMaximumHitPoints(row) * targetHealthPercent)
            {
                continue;
            }
            if (TryApplyStrategicFieldHealingItem(row, hp) || TryCastStrategicFieldRecovery(vitals, includeFinalReserves ? casters : party.Select(caster => (int)caster), row))
            {
                return true;
            }
        }
        return false;
    }

    private bool TryApplyStrategicFieldHealingItem(int row, int hp)
    {
        if (NativeFieldMenuSeals.Blocks(PlayerActionKind.UseFieldItem, session.InputConfiguration) || session.State.Economy is not { } economy)
        {
            return false;
        }
        int itemId = economy.Items.Where(stock => stock.Count > 0)
            .Select(stock => (stock.ItemId, Item: FieldItemCatalog.FieldItem(stock.ItemId)))
            .Where(candidate => candidate.Item is { Type: 0, SupportsCharacterUse: true, Power: > 0, TargetFlags: var flags } && (flags & 8) == 0)
            .OrderBy(candidate => candidate.Item!.Power)
            .Select(candidate => (int)candidate.ItemId)
            .FirstOrDefault();
        return itemId != 0 && Apply(new(PlayerActionKind.UseFieldItem, itemId, Quantity: row)).Accepted &&
            session.State.CharacterVitals?.Records[row].HitPoints.Minimum > hp;
    }

    private bool TryApplyStrategicFieldCureItem(NativeCharacterVitals vitals, int row, ushort petrify = 0)
    {
        if (NativeFieldMenuSeals.Blocks(PlayerActionKind.UseFieldItem, session.InputConfiguration) ||
            !vitals.IsMenuCharacterAvailable(row, session.State.WorldControls) || session.State.Economy is not { } economy)
        {
            return false;
        }
        IEnumerable<int> items = economy.Items.Where(stock => stock.Count > 0)
            .Select(stock => (stock.ItemId, Item: FieldItemCatalog.FieldItem(stock.ItemId)))
            .Where(candidate => candidate.Item is { SupportsCharacterUse: true } item &&
                (petrify == 0 ? item.IsResurrectionItem : item.Type is 0 or 21 && (item.StatusMask & petrify) != 0))
            .OrderBy(candidate => candidate.Item!.Power)
            .Select(candidate => (int)candidate.ItemId);
        foreach (int id in items)
        {
            if (Apply(new(PlayerActionKind.UseFieldItem, id, Quantity: row)).Accepted && FieldRecoveryApplied(row, vitals.Records[row], petrify))
            {
                return true;
            }
        }
        return false;
    }

    private bool TryCastStrategicFieldRecovery(NativeCharacterVitals vitals, IEnumerable<int> casters, int target, ushort status = 0, bool revive = false)
    {
        if (NativeFieldMenuSeals.Blocks(PlayerActionKind.UseFieldMagic, session.InputConfiguration) ||
            !vitals.IsMenuCharacterAvailable(target, session.State.WorldControls))
        {
            return false;
        }
        IEnumerable<BattleNativeAction> recovery = BattleResources.NativeActions.Where(action => action is { Command: 2, KernelSection: 1, ActionId: >= 1 and <= 56 } &&
            (revive ? NativeCharacterVitals.IsFieldResurrectionMagic(action.AttackType) : action.AttackType == 3 && (status == 0 ? action.Power > 0 : (action.Statuses0 & status) != 0)))
            .OrderBy(action => revive ? action.AttackType : action.Power);
        foreach (BattleNativeAction spell in recovery)
        {
            foreach (int selected in casters)
            {
                int? caster = vitals.ResolveFieldMagicCaster(selected, spell.ActionId, ReadRules, session.State.WorldControls);
                if (caster is not { } source || vitals.Records[source] is not { HitPoints.IsPositive: true } actor ||
                    (actor.Status & 0x15) != 0 || !MagicCastingService.Quote(vitals, source, spell.ActionId, MagicCastContext.Field).Allowed)
                {
                    continue;
                }
                if (Apply(new(PlayerActionKind.UseFieldMagic, 1, Text: FormattableString.Invariant($"{source}:{spell.ActionId}:{target}"))).Accepted &&
                    FieldRecoveryApplied(target, vitals.Records[target], status))
                {
                    return true;
                }
            }
        }
        return false;

        BattleNativePlayerStatRules ReadRules(int row) => BattleResources.ReadPlayerNativeStatRules(vitals, row, session.State.BattleLoadouts?.ResolveWeaponId(vitals.Records[row].CharacterId));
    }

    private bool FieldRecoveryApplied(int row, NativeCharacterVital previous, ushort status)
    {
        return session.State.CharacterVitals?.Records[row] is { } current &&
            (status == 0 ? current.HitPoints.Minimum > previous.HitPoints.Minimum : (current.Status & status) == 0);
    }

    internal bool TryTransferStrategicRecoveryMagic()
    {
        NativeCommandSeal seals = session.InputConfiguration?.CommandSeals ?? NativeCommandSeal.None;
        if (session.State.Scene != SceneKind.Field || !Events.CanOpenFieldMenu || HasPendingBattle || (seals & NativeCommandSeal.Magic) != 0 ||
            session.State.CharacterVitals is not { MagicSystem: { SharedMagicStock: false, Reservations.Length: 0 } } vitals)
        {
            statusCurePreparationInputs.Clear();
            return false;
        }
        int commandIndex = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf(2);
        if (commandIndex < 0)
        {
            return false;
        }
        int magicAbility = commandIndex + 20;
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        if (StrategicAutoPlayPartyEnabled && statusCurePreparationInputs.NeedsCheck(vitals, session.State.Economy, session.State.WorldControls, seals, assets.Resources.CatalogGeneration, menuAvailable: true, EffectiveBattleAllyCount))
        {
            IReadOnlyList<BattleActionDefinition> actions = BattleResources.ActionDefinitions;
            bool Protected(int row) => Enumerable.Range(15, 4).Any(slot => vitals.JunctionMagicSlotAvailable(row, slot) && vitals.Records[row].Junction.MagicJunctions[slot] != 0) &&
                BattleResources.ReadPlayerNativeStatRules(vitals, row).ProjectStatusResistances(vitals.GetMagicInventory(row))[(int)NativeStatusId.Petrify] > 100;
            bool InventoryCure(int row) => (seals & NativeCommandSeal.Item) == 0 && actions.Any(action => action.Available && action.Ability == BattleAbility.Item && action.Allies &&
                action.NativeAction is { Command: 4, KernelSection: 7, AttackType: 4, Statuses0: ushort statuses, TargetFlags: byte flags } native && native.ActionId == action.Id && (statuses & (1 << (int)NativeStatusId.Petrify)) != 0 && (flags & 0x40) == 0 &&
                session.State.Economy?.Items.Any(stock => stock.ItemId == action.Id && stock.Count > 0) == true);
            PlayerAction? transfer = StrategicAutoPlayParty.PlanStatusDefenseCureTransfer(vitals, active, actions, row => vitals.IsMenuCharacterAvailable(row, session.State.WorldControls), Protected, InventoryCure);
            if (transfer is not null && Apply(transfer).Accepted)
            {
                return true;
            }
        }
        int[] reserves = Enumerable.Range(0, vitals.Records.Length).Where(row => !active.Contains((byte)row) && vitals.IsMenuCharacterAvailable(row, session.State.WorldControls)).ToArray();
        if (reserves.Length == 0)
        {
            return false;
        }
        BattleNativeAction[] recovery = BattleResources.NativeActions.Where(action => action is { Command: 2, KernelSection: 1, ActionId: >= 1 and <= 56, TargetFlags: byte flags } &&
            (flags & 0x40) == 0 && (action.AttackType == 3 && action.Power != 0 || action.AttackType is 5 or 6 && (seals & NativeCommandSeal.Resurrection) == 0)).ToArray();
        foreach (int target in active.Where(row => vitals.IsMenuCharacterAvailable(row, session.State.WorldControls)))
        {
            uint commands = vitals.Records[target].Junction.Commands;
            if ((byte)commands != magicAbility && (byte)(commands >> 8) != magicAbility && (byte)(commands >> 16) != magicAbility)
            {
                continue;
            }
            foreach (IGrouping<bool, BattleNativeAction> group in recovery.GroupBy(action => action.AttackType is 5 or 6).OrderByDescending(group => group.Key))
            {
                BattleNativeAction[] known = group.Where(action => MagicJunctionPolicy.CanAccess(vitals, target, action.ActionId)).ToArray();
                if (group.Key && known.Length != 0)
                {
                    continue;
                }
                int strongest = known.Select(action => (int)action.Power).DefaultIfEmpty(0).Max();
                foreach (BattleNativeAction spell in group.Where(action => group.Key || action.Power > strongest).OrderBy(action => known.Length == 0 ? action.Power : -action.Power))
                {
                    int donor = reserves.FirstOrDefault(row => vitals.GetMagicCount(row, spell.ActionId) > 1 && !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[row], spell.ActionId), -1);
                    if (donor < 0)
                    {
                        continue;
                    }
                    int capacity = vitals.GetMagicCapacity(target, spell.ActionId);
                    if (capacity == 0 && Apply(new(PlayerActionKind.TransferMagic, 1, Text: FormattableString.Invariant($"{donor}:{spell.ActionId}:{target}"))).Accepted)
                    {
                        return session.State.CharacterVitals?.GetMagicCount(target, spell.ActionId) > 0;
                    }
                    if (capacity == 2 && !group.Key && strongest > 0 && TryMakeRoomForStrategicMagic(vitals, target, active, reserves))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private bool TryMakeRoomForStrategicMagic(NativeCharacterVitals vitals, int target, byte[] active, int[] reserves, IReadOnlySet<int>? protectedSpells = null, bool allowSplit = false)
    {
        HashSet<int> ordinaryDamage = BattleResources.NativeActions.Where(action => action is { Command: 2, KernelSection: 1, AttackType: 1 or 2, Power: > 0, Statuses0: 0, Statuses1: 0 })
            .Select(action => (int)action.ActionId).ToHashSet();
        foreach (NativeMagicStock spare in vitals.GetMagicInventory(target).Where(stock => ordinaryDamage.Contains(stock.SpellId) && protectedSpells?.Contains(stock.SpellId) != true &&
            !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[target], stock.SpellId) &&
            active.Any(row => row != target && vitals.GetMagicCount(row, stock.SpellId) > 0)).OrderBy(stock => stock.Count))
        {
            int reserve = reserves.FirstOrDefault(row => vitals.GetMagicCapacity(row, spare.SpellId) == 0 && vitals.GetMagicCount(row, spare.SpellId) + spare.Count <= 100, -1);
            int amount = spare.Count;
            if (reserve < 0 && allowSplit)
            {
                int[] partial = reserves.Where(row => vitals.GetMagicCapacity(row, spare.SpellId) == 0 && vitals.GetMagicCount(row, spare.SpellId) < 100).ToArray();
                if (partial.Sum(row => 100 - vitals.GetMagicCount(row, spare.SpellId)) >= spare.Count)
                {
                    reserve = partial[0];
                    amount = 100 - vitals.GetMagicCount(reserve, spare.SpellId);
                }
            }
            if (reserve >= 0 && Apply(new(PlayerActionKind.TransferMagic, amount, Text: FormattableString.Invariant($"{target}:{spare.SpellId}:{reserve}"))).Accepted)
            {
                return session.State.CharacterVitals?.GetMagicCount(target, spare.SpellId) < spare.Count;
            }

        }
        return false;
    }

    internal bool PrepareStrategicAutoPlayParty(bool seedScan, IReadOnlySet<int>? usedActions = null, ushort preferredStatusAttack = 0)
    {
        if (session.State.CharacterVitals is not { } vitals)
        {
            return false;
        }
        int battleCount = session.State.AppliedBattleResultIds.Length;
        int uses = usedActions?.Count ?? 0;
        if (!seedScan && ReferenceEquals(vitals, strategicAutoPlayPreparedVitals) && strategicAutoPlayPreparedBattleCount == battleCount &&
            strategicAutoPlayPreparedUses == uses && strategicAutoPlayPreparedStatusAttack == preferredStatusAttack)
        {
            return true;
        }

        strategicAutoPlayJunctionKernel ??= assets.ReadResource(new ResourceKey("main/kernel.bin"));
        NativeCharacterVitals prepared = StrategicAutoPlayParty.Prepare(vitals, EffectiveBattleAllyCount, strategicAutoPlayJunctionKernel, seedScan, usedActions, battleCount,
            () => BattleResources.ActionDefinitions, row => vitals.IsMenuCharacterAvailable(row, session.State.WorldControls), BattleResources.ReadPlayerNativeStatRules, preferredStatusAttack, BattleResources.NativeDamageStages?.DamageVarianceRadius);
        if (!ReferenceEquals(vitals, prepared))
        {
            session.SetCharacterVitals(prepared, updateFieldCheckpoints: true);
        }
        strategicAutoPlayPreparedVitals = session.State.CharacterVitals;
        strategicAutoPlayPreparedBattleCount = battleCount;
        strategicAutoPlayPreparedUses = uses;
        strategicAutoPlayPreparedStatusAttack = preferredStatusAttack;
        return true;
    }
}

internal static partial class StrategicAutoPlayParty
{
    internal const int ScanSpell = 50;
    private const int StrengthJunction = 2;
    private const int EncNone = 81;
    private static readonly byte[] rotationCommands = [7, 23, 24, 25, 26, 27, 28, 29, 30, 32, 33, 38];

    internal static NativeCharacterVitals Prepare(NativeCharacterVitals original, int partyCapacity, byte[] kernel, bool seedScan, IReadOnlySet<int>? usedActions = null, int completedBattles = 0,
        Func<IReadOnlyList<BattleActionDefinition>>? readActions = null, Func<int, bool>? canEquip = null,
        Func<NativeCharacterVitals, int, int?, BattleNativePlayerStatRules>? readRules = null, ushort preferredStatusAttack = 0, int? damageVarianceRadius = null)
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
        party = SelectStrengthJunctionLearning(party);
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
        TwoSummonerLoadout? summoners = activeRows.Length == 2 && readActions is not null && canEquip is not null
            ? PlanTwoSummonerLoadout(party, activeRows, magicAbility, drawAbility, summonAbility, itemAbility, readActions, canEquip, damageVarianceRadius)
            : null;
        if (summoners is null)
        {
            party = BalanceGuardianForces(party, roster, activeRows.Length, magicAbility, drawAbility);
        }
        else
        {
            party = summoners.Party;
        }
        (int Row, int Spell)? statusDefense = activeRows.Length >= 3 && readRules is not null && canEquip is not null
            ? PrepareStatusDefenseCaster(ref party, activeRows, magicAbility, readRules, canEquip)
            : null;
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
        int[][] commands = roster.Select((row, index) => ReadDesiredCommands(party, row, index % 2 == 0
            ? [magicAbility, drawAbility, summonAbility, itemAbility]
            : [magicAbility, drawAbility, itemAbility, summonAbility])).ToArray();
        if (summoners is null)
        {
            SelectLearnedCommands(party, activeRows, commands, magicAbility, drawAbility, summonAbility, itemAbility, usedActions, completedBattles);
        }
        else
        {
            commands[0] = summoners.FirstCommands;
            commands[1] = summoners.SecondCommands;
        }
        for (int index = 0; index < roster.Length; index++)
        {
            int row = roster[index];
            party = EquipCommands(party, row, commands[index]);
            party = NativeTutorialCatalog.AutoJunctionAttack(party, row, kernel, ScanSpell, preferredStatusAttack);
            if (index < activeRows.Length && readRules is not null)
            {
                party = EquipLearnedStatPassives(party, row, readRules(party, row, null));
            }
            if (statusDefense is { } defense && defense.Row == row && party.Records[row].Junction.MagicJunctions[15] != defense.Spell &&
                MagicJunctionPolicy.CanAccess(party, row, defense.Spell))
            {
                party = MagicJunctionPolicy.Assign(party, row, 15, defense.Spell);
            }
        }
        if (readRules is null || canEquip is null)
        {
            return party;
        }
        party = PreserveFocusedStatusDefenses(original, party, activeRows, readRules, canEquip, statusDefense);
        return activeRows.Length < 3
            ? PrepareSmallPartyDefense(original, party, activeRows, readRules, canEquip, kernel, preferredStatusAttack)
            : party;
    }

    private static NativeCharacterVitals EquipLearnedStatPassives(NativeCharacterVitals party, int row, BattleNativePlayerStatRules rules)
    {
        int slots = party.JunctionAbilitySlots(row);
        IReadOnlySet<int> learned = party.JunctionLearnedAbilities(row);
        uint equipped = party.Records[row].Junction.Abilities;
        int[] priorities = [1, 0, 4, 2];
        foreach (int selector in priorities)
        {
            int free = Enumerable.Range(0, slots).FirstOrDefault(slot => (byte)(equipped >> (8 * slot)) == 0, -1);
            if (free < 0)
            {
                break;
            }
            if (Enumerable.Range(0, slots).Select(slot => (byte)(equipped >> (8 * slot)))
                .Any(ability => ability >= 39 && ability - 39 < rules.PassiveRecords.Length && rules.PassiveRecords[ability - 39][5] == selector))
            {
                continue;
            }
            int best = learned.Where(ability => ability >= 39 && ability - 39 < rules.PassiveRecords.Length &&
                rules.PassiveRecords[ability - 39][5] == selector && rules.PassiveRecords[ability - 39][6] > 0)
                .OrderByDescending(ability => rules.PassiveRecords[ability - 39][6]).ThenBy(ability => ability).FirstOrDefault();
            if (best != 0)
            {
                party = party.SetJunctionAbility(row, free, best, command: false);
                equipped = party.Records[row].Junction.Abilities;
            }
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

    private static NativeCharacterVitals SelectStrengthJunctionLearning(NativeCharacterVitals party)
    {
        for (int id = 0; id < party.GuardianForces.Length; id++)
        {
            NativeGuardianForceVital guardian = party.GuardianForces[id];
            if ((guardian.Flags & 1) != 0 && guardian.Learning != StrengthJunction && !guardian.HasLearnedAbility(StrengthJunction) &&
                party.GuardianForceAbilities(id).Any(ability => ability.Ability == StrengthJunction && !ability.Learned))
            {
                party = party.SelectGuardianForceLearning(id, StrengthJunction);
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
            uint mask = 1u << id;
            int current = Array.FindIndex(party.Records, record => (record.Junction.GuardianForces & mask) != 0);
            bool hasStrength = guardians[id].HasLearnedAbility(StrengthJunction);
            bool hasMagic = magicAbility != 0 && guardians[id].HasLearnedAbility(magicAbility);
            bool hasDraw = drawAbility != 0 && guardians[id].HasLearnedAbility(drawAbility);
            int destination = roster.Where(row => party.CanAssignGuardian(row, id))
                .OrderByDescending(row => counts[row] < capacities[row])
                .ThenByDescending(row => activeRows.Contains(row) && hasMagic && !magic[row])
                .ThenByDescending(row => activeRows.Contains(row) && hasDraw && !draw[row])
                .ThenByDescending(row => activeRows.Contains(row) && hasStrength && !strength[row])
                .ThenBy(row => counts[row])
                .ThenBy(row => row != current)
                .Select(row => (int)row)
                .FirstOrDefault(-1);
            if (destination < 0)
            {
                continue;
            }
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

    private static int[] ReadDesiredCommands(NativeCharacterVitals party, int row, int[] priority)
    {
        IReadOnlySet<int> learned = party.JunctionLearnedAbilities(row);
        uint commands = party.Records[row].Junction.Commands;
        int[] current = [(byte)commands, (byte)(commands >> 8), (byte)(commands >> 16)];
        return priority.Concat(current).Where(ability => ability != 0 && learned.Contains(ability)).Distinct().Concat(Enumerable.Repeat(0, current.Length)).Take(current.Length).ToArray();
    }

    private static void SelectLearnedCommands(NativeCharacterVitals party, byte[] activeRows, int[][] commands, int magic, int draw, int summon, int item, IReadOnlySet<int>? usedActions, int completedBattles)
    {
        int[] available = rotationCommands.Select(command => ResolveCommandAbility(party, command)).Where(ability => ability != 0).ToArray();
        if (available.Length == 0)
        {
            return;
        }
        HashSet<int> usedCommands = usedActions is null ? [] : usedActions.Select(key => key & ~0xFFFF).ToHashSet();
        int first = completedBattles % available.Length;
        int[] ranked = available.Skip(first).Concat(available.Take(first)).OrderBy(ability =>
            usedCommands.Contains(BattleSession.StrategicAutoPlayActionKey(BattleAbility.NativeCommand, party.MenuDefinitions.CommandAbilityCommands[ability - 20] << 16))).ToArray();
        HashSet<int> assigned = [];
        for (int index = 0; index < activeRows.Length; index++)
        {
            IReadOnlySet<int> learned = party.JunctionLearnedAbilities(activeRows[index]);
            int ability = ranked.FirstOrDefault(candidate => learned.Contains(candidate) && !assigned.Contains(candidate));
            if (ability == 0)
            {
                continue;
            }
            int[] own = commands[index];
            if (own.Contains(ability))
            {
                assigned.Add(ability);
                continue;
            }
            int slot = Array.FindLastIndex(own, equipped => equipped == 0 || equipped != magic && equipped != draw &&
                ((equipped != summon && equipped != item) || commands.Take(activeRows.Length).Count(row => row.Contains(equipped)) > 1));
            if (slot >= 0)
            {
                own[slot] = ability;
                assigned.Add(ability);
            }
        }
    }

    private static NativeCharacterVitals EquipCommands(NativeCharacterVitals party, int row, int[] desired)
    {
        for (int slot = 0; slot < desired.Length; slot++)
        {
            int ability = desired[slot];
            if ((byte)(party.Records[row].Junction.Commands >> (8 * slot)) != ability)
            {
                party = party.SetJunctionAbility(row, slot, ability, command: true);
            }
        }
        return party;
    }
}
