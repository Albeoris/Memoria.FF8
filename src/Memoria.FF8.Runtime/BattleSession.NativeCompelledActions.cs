namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private sealed record NativeCompelledCommand(byte Command, ushort ActionId, BattleTargetRequest Targets, bool FreeMagic)
    {
        public BattleGuardianFormActionBinding? GuardianFormBinding { get; init; }
    }

    private static bool RequiresNativeCompelledCommand(BattleCombatant actor)
    {
        return actor.IsPlayer && ((NativeSavedStatusBits(actor) & 0x20) != 0 || (NativeBattleStatusBits(actor) & 0x4000) != 0 || HasNativeAngelWing(actor));
    }

    private static bool HasNativeAngelWing(BattleCombatant actor)
    {
        return (NativeBattleStatusBits(actor) & 0x2000000) != 0;
    }

    private void DispatchNativeCompelledActors()
    {
            if (!ExpandedTimedLimitOwnsInput)
            {
                DispatchExpandedAngelWingActors();
                foreach (BattleCombatant actor in allies.Where(actor => actor.IsReady && CanNativeBattleActorAct(actor) && RequiresNativeCompelledCommand(actor) && !HasNativeAngelWing(actor) && GetGuardianForm(actor.Id) is not { Phase: BattleGuardianFormPhase.Active }))
                {
                    BattleAttackCommand? command = PrepareExpandedCompelledCommand(actor);
                    if (command is not null)
                    {
                        actions.Enqueue(command);
                    }
                }
            }
            return;
    }

    private BattleAttackCommand PrepareNativeQueuedCommand(BattleCombatant actor, BattleAttackCommand original)
    {
        original = RevalidateSmartAttack(actor, original);
        if (original.NativePlayerReaction is not null)
        {
            return original;
        }
        if (RequiresNativeCompelledCommand(actor))
        {
            ReleaseMagicReservation(original.MagicReservationId);
        }
        NativeCompelledCommand? prepared = PrepareNativeCompelledCommand(actor);
        if (prepared is null)
        {
            return original;
        }
        ReleaseMagicReservation(original.MagicReservationId);
        int? reserved = prepared.Command == 4 ? ConsumeNativeItem(prepared.ActionId) : null;
        if (original.ReservedNativeItemSlot is int previousSlot)
        {
            RefundNativeReservedItem(previousSlot, original.NativeAction?.ActionId ?? original.ActionId);
        }
        BattleCombatant target = ResolveBattleTargets(prepared.Targets, sampleRandom: false).FirstOrDefault() ?? actor;
        BattleNativeAction? native = prepared.GuardianFormBinding is { } formBinding && GetGuardianForm(actor.Id) is { } form
            ? ResolveGuardianFormAction(form, formBinding).NativeAction
            : prepared.Command == 1 ? actor.NativeAttack : FindNativeCommandAction(actor, prepared.Command, prepared.ActionId);
        BattleAbility ability = prepared.GuardianFormBinding?.Source == BattleGuardianFormActionSource.Magic ? BattleAbility.Magic : prepared.Command is 1 or 12 ? BattleAbility.Attack : BattleAbility.EnemyAbility;
        return new BattleAttackCommand(actor.Id, target.Id, prepared.Targets, ability, prepared.ActionId)
        {
            GuardianFormAction = prepared.GuardianFormBinding?.Action,
            NativeSequence = prepared.GuardianFormBinding?.Sequence,
            NativeLimitCallback = original.NativeLimitCallback,
            NativeAction = native,
            NativeQueuedCommand = prepared.Command,
            FreeNativeMagic = prepared.FreeMagic,
            ReservedNativeItemSlot = reserved
        };
    }

    private NativeCompelledCommand? PrepareNativeCompelledCommand(BattleCombatant actor)
    {
        if (!actor.IsPlayer)
        {
            return null;
        }
        uint battleStatus = NativeBattleStatusBits(actor);
        if (GetGuardianForm(actor.Id) is { Phase: BattleGuardianFormPhase.Active, RemainingTicks: > 0 } form && RequiresNativeCompelledCommand(actor))
        {
            BattleGuardianFormActionBinding? binding = (battleStatus & 0x2000000) != 0 ? GetGuardianFormSpellBinding(form) : GetGuardianFormPhysicalBinding(form);
            if (binding is null)
            {
                return null;
            }
            BattleNativeAction native = ResolveGuardianFormAction(form, binding).NativeAction!;
            BattleTargetRequest formTargets = binding.Target == BattleGuardianFormTarget.SingleEnemy || binding.Source == BattleGuardianFormActionSource.Physical ? PickAiSide((battleStatus & 0x4000) != 0 ? BattleSide.Allies : BattleSide.Enemies).Request : SelectNativeCompelledTargets(native.TargetFlags ?? throw new InvalidDataException("GF compelled spell lacks its installed targeting flags."), true);
            return new(native.Command, native.ActionId, formTargets, binding.Cost == BattleGuardianFormActionCost.Innate) { GuardianFormBinding = binding };
        }
        if (HasNativeAngelWing(actor))
        {
            return SelectNativeAngelWingSpell(actor) is byte spell
                ? new(2, spell, SelectNativeCompelledTargets(RequiredNativeSpellFlags(spell), true), true)
                : new(1, 0, PickAiSide(BattleSide.Enemies).Request, false);
        }
        if ((NativeSavedStatusBits(actor) & 0x20) != 0)
        {
            return new(1, 0, PickAiSide((battleStatus & 0x4000) != 0 ? BattleSide.Allies : BattleSide.Enemies).Request, false);
        }
        if ((battleStatus & 0x4000) == 0)
        {
            return null;
        }
        var selection = SelectNativeConfuseCommand(actor);
        BattleTargetRequest targets = selection.TargetFlags is byte flags
            ? SelectNativeCompelledTargets(flags, selection.OppositeSide)
            : PickAiSide(selection.OppositeSide ? BattleSide.Enemies : BattleSide.Allies).Request;
        return new(selection.Command, selection.ActionId, targets, false);
    }

    private (byte Command, ushort ActionId, byte? TargetFlags, bool OppositeSide) SelectNativeConfuseCommand(BattleCombatant actor)
    {
        if (actor.NativeCommandSlots.Length != 4)
        {
            throw new NotSupportedException("Native Confuse requires all four original physical command slots.");
        }
        byte rules = definition.NativeFieldBattleRules ?? throw new NotSupportedException("Native Confuse requires the current field battle prohibition byte.");
        int commandSlot = NextRandomByte() & 3;
        for (int visited = 0; visited < 4; visited++)
        {
            int side = NextRandomByte() % 3;
            byte command = actor.NativeCommandSlots[commandSlot];
            switch (command)
            {
                case 1:
                case 12:
                    return (command, 0, null, side == 0);
                case 2:
                    if ((rules & 2) == 0 && !ExcludesCompelledCommand(actor, CompelledCommandKind.Magic))
                    {
                        NativeCharacterVitals? stockOwner = actor.MagicOwner?.Invoke();
                        bool logicalStock = stockOwner is not null && actor.MagicRecordId is int record && (stockOwner.MagicSystem.SharedMagicStock || stockOwner.MagicSystem.InfiniteMagic || stockOwner.MagicSystem.UnlimitedMagic || record == 0 && stockOwner.MagicSystem.RecordZeroExtension.Length != 0);
                        NativeMagicStock[] candidates = logicalStock ? actor.MagicStocks.Where(stock => MagicCastingService.Quote(stockOwner!, actor.MagicRecordId!.Value, stock.Id, MagicCastContext.Battle).Allowed).Select(stock => new NativeMagicStock((byte)stock.Id, (byte)stock.Count)).ToArray() : actor.NativeMagicInventory;
                        int occupied = candidates.Count(stock => stock.SpellId != 0);
                        if (occupied != 0)
                        {
                            int slot = NextRandomByte() % occupied;
                            while (candidates[slot].SpellId == 0)
                            {
                                slot = (slot + 1) % candidates.Length;
                            }
                            byte spell = candidates[slot].SpellId;
                            return (2, spell, RequiredNativeSpellFlags(spell), side == 0);
                        }
                    }
                    break;
                case 4:
                    if ((rules & 1) == 0 && !ExcludesCompelledCommand(actor, CompelledCommandKind.Item))
                    {
                        if (SelectNativeConfuseItem() is { } action)
                        {
                            byte flags = action.TargetFlags ?? throw new InvalidDataException("Native Confuse item lacks original target flags.");
                            return (4, action.ActionId, flags, side == 0);
                        }
                    }
                    break;
            }
            commandSlot = (commandSlot + 1) & 3;
        }
        throw new NotSupportedException("Native Confuse command rejection has no supported available physical command and would not terminate.");
    }

    private bool ExcludesCompelledCommand(BattleCombatant actor, CompelledCommandKind command)
    {
        ulong statuses = ((ulong)NativeBattleStatusBits(actor) << 16) | NativeSavedStatusBits(actor);
        return definition.CompelledCommandExclusions.Any(rule => rule.Command == command && (statuses & (1UL << (int)rule.Status)) != 0);
    }

    private bool RequiresExpandedCompelledReplacement(BattleCombatant actor, BattleAttackCommand command)
    {
        return RequiresNativeCompelledCommand(actor) && !HasNativeAngelWing(actor) && command.NativePlayerReaction is null &&
            command.NativeLimitCallback is null && command.TargetRequest.Eligibility != BattleTargetEligibility.CompelledAction &&
            GetGuardianForm(actor.Id) is not { Phase: BattleGuardianFormPhase.Active };
    }

    private BattleAttackCommand? PrepareExpandedCompelledCommand(BattleCombatant actor, BattleAttackCommand? previous = null)
    {
        NativeBattleRandomState savedRandom = random;
        NativeCharacterVitals? savedMagic = magicVitals;
        ChocoboRewardLedger savedRewards = chocoboRewards;
        NativeItemStock[]? savedItems = previous?.ReservedNativeItemSlot is not null || (NativeBattleStatusBits(actor) & 0x4000) != 0
            ? (NativeItemStock[])nativeItems.Clone()
            : null;
        try
        {
            if (previous is not null)
            {
                // The cancellation can make its reserved stock eligible for the replacement selection.
                RefundCancelledNativeItem(previous);
            }
            return SelectExpandedCompelledCommand(actor);
        }
        catch
        {
            random = savedRandom;
            magicVitals = savedMagic;
            chocoboRewards = savedRewards;
            if (savedItems is not null)
            {
                Array.Copy(savedItems, nativeItems, nativeItems.Length);
            }
            throw;
        }
    }

    private BattleAttackCommand? SelectExpandedCompelledCommand(BattleCombatant actor)
    {
        bool confused = (NativeBattleStatusBits(actor) & 0x4000) != 0;
        var selection = (NativeSavedStatusBits(actor) & 0x20) != 0
            ? (Command: (byte)1, ActionId: (ushort)0, TargetFlags: (byte?)null, OppositeSide: !confused)
            : SelectNativeConfuseCommand(actor);
        (BattleTargetRequest request, BattleCombatant? first) = SelectExpandedCompelledTargets(selection.TargetFlags, selection.OppositeSide);
        if (first is null)
        {
            actor.Atb = 0;
            actor.IsBusy = false;
            return null;
        }

        string targetId = first.Id;
        BattleAbility ability = selection.Command switch
        {
            2 => BattleAbility.Magic,
            4 => BattleAbility.Item,
            _ => BattleAbility.Attack
        };
        BattleNativeAction? native = selection.Command == 1 && actor.NativeAttack is null ? null : FindNativeCommandAction(actor, selection.Command, selection.ActionId);
        if (ability is BattleAbility.Magic or BattleAbility.Item && !ExpandedBattleActionRules.SupportsCompelledAction(ability, native!))
        {
            throw new NotSupportedException($"Compelled command {selection.Command}/{selection.ActionId} has no expanded contact contract.");
        }
        if (selection.Command == 12 && GetActor(targetId) is { IsPlayer: false, NativeMug: null })
        {
            throw new NotSupportedException("Expanded Confuse Mug requires the recipient's installed steal table.");
        }
        byte? sequence = native is null ? null : NativeBattleActionGraphics.ResolvePlayerSequence(selection.Command, 0, selection.ActionId, definition.NativeCommandSequences);
        if (native is not null)
        {
            ValidateNativeActionContract(native);
        }
        BattleAttackCommand command = new(actor.Id, targetId, request, ability, selection.ActionId) { NativeQueuedCommand = selection.Command, NativeAction = native, NativeSequence = sequence };
        command = EnsureMagicReservation(actor, command);
        if (ability == BattleAbility.Item)
        {
            command = command with { ReservedNativeItemSlot = ConsumeNativeItem(selection.ActionId) };
        }
        OnNativePlayerCommandSubmitted(actor, selection.Command);
        actor.Atb = 0;
        actor.IsBusy = true;
        nativeLimitLevels.Remove(actor.Id);
        Log("Queued", actor.Id, targetId, 0, $"{actor.Name}: {native?.Name ?? ActionName(ability, selection.ActionId)} queued.");
        return command;
    }

    private (BattleTargetRequest Request, BattleCombatant? First) SelectExpandedCompelledTargets(byte? targetFlags, bool oppositeSide)
    {
        (bool selectsSingle, bool selectsBothSides, bool randomizes, bool allowsKnockedOutAllies) = ReadExpandedCompelledTargetFlags(targetFlags);
        bool targetsAllies = targetFlags is byte flags ? ((flags & 0x40) != 0) != oppositeSide : !oppositeSide;
        BattleSide side = targetsAllies ? BattleSide.Allies : BattleSide.Enemies;
        if (selectsBothSides && randomizes)
        {
            side = BattleSide.Enemies;
        }
        IEnumerable<BattleCombatant> roster = selectsBothSides && !randomizes ? combatants : Roster(side);
        BattleCombatant? first;
        BattleTargetSelection selection;
        if (selectsSingle)
        {
            BattleCombatant[] available = roster.Where(IsExpandedAiTarget).ToArray();
            first = available.Length == 0 ? null : available[NextRandomByte() % available.Length];
            selection = first is null ? new BattleTargetSelection.None() : new BattleTargetSelection.Explicit([TargetActorReference(first)]);
        }
        else
        {
            first = roster.FirstOrDefault(candidate => IsExpandedCompelledTarget(candidate, allowsKnockedOutAllies));
            BattleTargetSide selectedSide = selectsBothSides && !randomizes ? BattleTargetSide.Both : side == BattleSide.Allies ? BattleTargetSide.Allies : BattleTargetSide.Enemies;
            selection = new BattleTargetSelection.SideGroup(selectedSide);
        }
        if (first is not null && randomizes)
        {
            selection = new BattleTargetSelection.RandomOnSide(side);
        }
        return (new(selection, BattleTargetEligibility.CompelledAction, allowsKnockedOutAllies, BattleTargetReplacement.None), first);
    }

    private static (bool Single, bool Both, bool Random, bool AllowsKnockedOutAllies) ReadExpandedCompelledTargetFlags(byte? targetFlags)
    {
        byte flags = targetFlags.GetValueOrDefault();
        return (targetFlags is null || (flags & 0x30) == 0x10, (flags & 0x30) == 0x20, (flags & 2) != 0, (flags & 1) != 0);
    }

    private static bool MatchesExpandedCompelledTargets(BattleTargetRequest request, BattleCombatant anchor, byte? targetFlags)
    {
        (bool selectsSingle, bool selectsBothSides, bool randomizes, bool allowsKnockedOutAllies) = ReadExpandedCompelledTargetFlags(targetFlags);
        if (request.AllowsKnockedOutAllies != allowsKnockedOutAllies || request.Replacement != BattleTargetReplacement.None || request.OriginalProjection is not null)
        {
            return false;
        }

        // The anchor is retained from admission. Resolve current recipients only when executing the command.
        BattleTargetSide anchorSide = anchor.Side == BattleSide.Allies ? BattleTargetSide.Allies : BattleTargetSide.Enemies;
        return request.Selection switch
        {
            BattleTargetSelection.RandomOnSide { SamplesOriginalSlots: false } selection => randomizes && selection.Side == anchor.Side && (!selectsBothSides || selection.Side == BattleSide.Enemies),
            BattleTargetSelection.Explicit selection => !randomizes && selectsSingle && selection.Actors.Length == 1 && selection.Actors[0] == TargetActorReference(anchor),
            BattleTargetSelection.SideGroup selection => !randomizes && !selectsSingle && selection.Side == (selectsBothSides ? BattleTargetSide.Both : anchorSide),
            _ => false
        };
    }

    private static bool IsExpandedCompelledTarget(BattleCombatant actor, bool allowsKnockedOutAllies)
    {
        return actor.IsActive && !actor.Untargetable && !actor.IsEjected && (actor.IsAlive || allowsKnockedOutAllies && actor.IsPlayer);
    }

    private byte? SelectNativeAngelWingSpell(BattleCombatant actor)
    {
        if (definition.AngelWingWeaponPolicy is { } policy)
        {
            AngelWingWeaponTable table = policy.ForWeapon(actor.WeaponId) ?? throw new NotSupportedException("The selected weapon has no Angel Wing spell table.");
            return table.Select((byte)NextRandomByte());
        }
        //483D60 scans the stocked spells from RNG & 31. Logical stock calls use their own bounded bank.
        (NativeMagicStock[] inventory, bool logical, NativeCharacterVitals? owner) = NativeAngelWingInventory(actor);
        bool Eligible(NativeMagicStock stock) => IsNativeAngelWingSpell(actor, stock.SpellId, owner);
        if (!inventory.Any(Eligible))
        {
            return null;
        }
        int slot = logical ? NextRandomByte() % inventory.Length : NextRandomByte() & 31;
        while (!Eligible(inventory[slot]))
        {
            slot = (slot + 1) % inventory.Length;
        }
        return inventory[slot].SpellId;
    }

    private static (NativeMagicStock[] Inventory, bool Logical, NativeCharacterVitals? Owner) NativeAngelWingInventory(BattleCombatant actor)
    {
        NativeCharacterVitals? owner = actor.MagicOwner?.Invoke();
        bool logical = owner is not null && (owner.MagicSystem.SharedMagicStock || owner.MagicSystem.RecordZeroExtension.Length != 0 && actor.MagicRecordId == 0);
        return (logical ? actor.MagicStocks.Select(stock => new NativeMagicStock((byte)stock.Id, (byte)stock.Count)).ToArray() : actor.NativeMagicInventory, logical, owner);
    }

    private bool IsNativeAngelWingSpell(BattleCombatant actor, byte spell, NativeCharacterVitals? owner)
    {
        return spell != 0 && (RequiredNativeSpellFlags(spell) & 0x40) != 0 && (owner is null || actor.MagicRecordId is not int row || MagicJunctionPolicy.CanAccess(owner, row, spell));
    }

    private BattleNativeAction? SelectNativeConfuseItem()
    {
        const int battleItemCount = 32;
        var order = definition.NativeBattleItemOrder;
        if (!order.IsDefaultOrEmpty && (order.Length != battleItemCount || order.Any(rank => rank >= battleItemCount) || order.Distinct().Count() != battleItemCount))
        {
            throw new InvalidDataException("Native battle item order must be a permutation of its 32 slots.");
        }

        // Confuse scans the battle item slots, which the original fills from saved ranks.
        // Battles without saved ranks use item ID order. Debits still use the shared inventory.
        BattleNativeAction?[] eligible = new BattleNativeAction?[battleItemCount];
        int count = 0;
        foreach (NativeItemStock stock in nativeItems)
        {
            if (stock.ItemId is 0 or > battleItemCount || stock.Count == 0)
            {
                continue;
            }
            BattleNativeAction action = FindInstalledNativeAction(4, stock.ItemId);
            if (action.RawRecord.Length != 24)
            {
                throw new NotSupportedException("Native Confuse item eligibility requires the original24-byte kernel record.");
            }
            if ((action.RawRecord[21] & 1) != 0 && !IsGuardianCommandBlocked(action))
            {
                int idIndex = stock.ItemId - 1;
                int rank = order.IsDefaultOrEmpty ? idIndex : order[idIndex];
                eligible[rank] = action;
                count++;
            }
        }
        if (count == 0)
        {
            return null;
        }
        int index = NextRandomByte() % count;
        while (eligible[index] is null)
        {
            index = (index + 1) % battleItemCount;
        }
        return eligible[index];
    }

    private byte RequiredNativeSpellFlags(int spell)
    {
        return FindInstalledNativeAction(2, (ushort)spell).TargetFlags ?? throw new InvalidDataException("Native compelled spell lacks original target flags.");
    }

    private BattleTargetRequest SelectNativeCompelledTargets(byte flags, bool invertSide)
    {
        BattleSide side = ((flags & 0x40) != 0) != invertSide ? BattleSide.Allies : BattleSide.Enemies;
        AiTargetSelection selected = (flags & 0x30) switch
        {
            0 => SelectAiGroup(NativeBattleTargetRequestAdapter.ToTargetSide(side)),
            0x10 => PickAiSide(side),
            0x20 => SelectAiGroup(BattleTargetSide.Both),
            _ => throw new NotSupportedException("Native compelled action target flags depend on an uninitialized native temporary.")
        };
        return ApplyOriginalAiTargetFlags(selected, flags);
    }
}
