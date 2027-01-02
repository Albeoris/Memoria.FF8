namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    public static bool IsAvailableDrawSource(BattleCombatant source) => source.IsAlive && !source.IsEjected && !source.Untargetable;

    private static bool IsEligibleDrawOpponent(BattleCombatant actor, BattleCombatant source)
        => IsAvailableDrawSource(source) && source.IsPlayer != actor.IsPlayer;

    private (string SourceId, BattleTargetRequest Request) ResolvePlayerDrawTarget(BattleCombatant actor, BattleCombatant source, BattleTargetRequest request, int selection, bool cast)
    {
        if ((NativeSavedStatusBits(source) & 1) == 0)
        {
            return (source.Id, request);
        }

        // A queued Stock command can still resolve if another action fills the stock first.
        int capacity = cast ? 100 : Math.Max(1, GetMagicStockCapacity(actor.Id, selection));
        BattleCombatant? replacement = null;
        int bestScore = 0;
        foreach (BattleCombatant candidate in combatants.Where(candidate => IsEligibleDrawOpponent(actor, candidate) && candidate.NativeDrawSlots.Any(slot => slot.Id == selection)))
        {
            int score = NativeBattleDrawRules.SourceScore(capacity, cast, random => PreviewDrawQuantity(actor, candidate, selection, random));
            if (score > bestScore)
            {
                replacement = candidate;
                bestScore = score;
            }
        }
        return replacement is null ? (source.Id, request) : (replacement.Id, cast ? request : SelectBattleTarget(replacement));
    }

    private void QueuePlayerDraw(string actorId, string sourceId, int selection, bool cast, string? castTargetId, bool strategicEmergencyCure, bool strategicRecovery)
    {
        BattleCombatant actor = GetActor(actorId);
        RequireUnsealedPlayerCommand(actor, 6);
        BattleCombatant source = GetActor(sourceId);
        if (Outcome != BattleOutcome.Active || !IsReadyForCommand(actor) || RequiresNativeCompelledCommand(actor) || !actor.Abilities.Contains(BattleAbility.Draw) || HasStatus(actor, BattleStatusKind.Silence) || !IsEligibleDrawOpponent(actor, source) || selection is < 1 or >= 80 || !source.NativeDrawSlots.Any(slot => slot.Id == selection) || cast && selection >= 64 || !cast && castTargetId is not null)
        {
            throw new InvalidOperationException("Draw requires an available source entry, a ready caster and a valid Stock/Cast selection.");
        }
        if (selection < 64 && FindAction(BattleAbility.Magic, selection).NativeAction is not null && nativeKnownMagic is null)
        {
            throw new NotSupportedException("Native Draw requires its saved known magic bank; migrate the unknown owner explicitly.");
        }
        BattleTargetRequest request = SelectBattleTarget(source);
        ushort effect = NativeDrawStockEffect;
        if (cast)
        {
            BattleActionDefinition spell = FindAction(BattleAbility.Magic, selection);
            effect = spell.NativeAction?.MagicId ?? 0;
            BattleCombatant recipient = ValidatePlayerDrawCastTarget(actor, spell, castTargetId);
            request = spell.NativeAction?.TargetFlags is byte flags
                ? CreatePlayerTargetRequest(actor, recipient, flags)
                : SelectBattleTarget(recipient, IsNativeRevive(spell), BattleTargetEligibility.DrawnMagic);
            RequireExpandedAction(spell);
            if (strategicRecovery)
            {
                RequireStrategicRecoveryAllowance(actor, spell, request, 1);
            }
        }
        BattleAttackCommand queued = new(actorId, sourceId, request, BattleAbility.Draw, selection, cast) { NativeQueuedCommand = 6, DrawCastTargetId = castTargetId, SmartAttack = pendingSmartAttack, StrategicEmergencyCure = strategicEmergencyCure };
        OnNativePlayerCommandSubmitted(actor, 6);
        actions.Enqueue(queued);
        PrepareQueuedEffectResources(effect);
        actor.Atb = 0;
        actor.IsBusy = true;
        nativeLimitLevels.Remove(actor.Id);
        Log("Queued", actorId, sourceId, 0, $"{actor.Name}: {ActionName(BattleAbility.Draw, selection)} queued.");
    }

    private BattleCombatant ValidatePlayerDrawCastTarget(BattleCombatant actor, BattleActionDefinition spell, string? targetId)
    {
        if (targetId is null)
        {
            throw new InvalidOperationException("Draw Cast requires its separately selected spell recipient.");
        }
        BattleCombatant recipient = GetActor(targetId);
        if (!IsValidSelectedActionTarget(actor, spell, recipient))
        {
            throw new InvalidOperationException("Draw Cast recipient does not satisfy the selected spell's target contract.");
        }
        return recipient;
    }

    private BattleAttackCommand PrepareNativeDrawCommand(BattleCombatant actor, BattleAttackCommand command)
    {
        if (command.Ability != BattleAbility.Draw)
        {
            return command;
        }
        if (command.NativeDraw is not null)
        {
            throw new InvalidDataException("Queued Draw cannot already own a dispatched result.");
        }
        BattleCombatant source = GetActor(command.TargetId);
        bool available = IsEligibleDrawOpponent(actor, source) && source.NativeDrawSlots.Any(slot => slot.Id == command.ActionId) && !HasStatus(actor, BattleStatusKind.Silence);
        bool failed = !available;
        int quantity = 0;
        int added = 0;
        BattleNativeAction? native = null;
        if (command.ActionId >= 64)
        {
            int id = command.ActionId - 64;
            BattleGuardianForceVital gf = guardianForces.GetValueOrDefault(id) ?? throw new NotSupportedException("GF Draw requires its canonical saved GF owner.");
            failed |= gf.Acquired;
            if (!failed)
            {
                AcquireNativeGuardianForce(checked((byte)id));
            }
        }
        else
        {
            BattleActionDefinition spell = FindAction(BattleAbility.Magic, command.ActionId);
            if (available)
            {
                quantity = PreviewDrawQuantity(actor, source, command.ActionId, NextRandomByte());
                failed = quantity == 0;
                if (!command.DrawCast)
                {
                    added = actor.AddMagic(command.ActionId, quantity);
                    if (added > 0 && nativeKnownMagic is not null)
                    {
                        DiscoverNativeMagic(command.ActionId);
                    }
                }
                if (!failed && (command.DrawCast || added > 0) && definition.DrawOncePerSpell)
                {
                    source.ConsumeDrawMagic(checked((byte)command.ActionId));
                }
            }
            if (command.DrawCast && !failed)
            {
                _ = GetActor(command.DrawCastTargetId ?? throw new InvalidDataException("Draw Cast lacks its selected recipient."));
                if (nativeKnownMagic is not null || spell.NativeAction is not null)
                {
                    DiscoverNativeMagic(command.ActionId);
                }
                native = spell.NativeAction;
            }
        }
        BattleNativeDrawContext result = new(checked((byte)command.ActionId), checked((byte)quantity), checked((byte)added), failed);
        RecordOriginalStockDraw(actor, command, result);
        return command with { NativeDraw = result, NativeAction = native, TargetRequest = failed ? BattleTargetRequest.None : command.TargetRequest };
    }

    public int ReadDrawSourceScore(BattleCombatant? actor, BattleCombatant source, int selection, bool cast, bool rank)
    {
        if (selection >= 64)
        {
            return guardianForces.GetValueOrDefault(selection - 64) is { Acquired: false } ? 1 : 0;
        }
        if (actor is null || installedActions.Find(BattleAbility.Magic, selection) is not { Available: true } spell)
        {
            return 0;
        }
        int capacity = cast ? 100 : GetMagicStockCapacity(actor.Id, selection);
        if (capacity <= 0 || cast && (!SupportsExpandedAction(spell) || !HasDrawCastTarget(actor, spell)))
        {
            return 0;
        }
        if (rank)
        {
            return RankDrawSource(actor, source, selection, capacity, cast);
        }
        // The quantity rule is nondecreasing across the original 32 rolls.
        return PreviewDrawQuantity(actor, source, selection, 31) > 0 ? 1 : 0;
    }

    private bool HasDrawCastTarget(BattleCombatant actor, BattleActionDefinition spell)
    {
        foreach (BattleCombatant target in combatants)
        {
            if (IsValidSelectedActionTarget(actor, spell, target))
            {
                return true;
            }
        }
        return false;
    }

    private int RankDrawSource(BattleCombatant actor, BattleCombatant source, int selection, int capacity, bool cast)
    {
        return NativeBattleDrawRules.SourceScore(capacity, cast, random => PreviewDrawQuantity(actor, source, selection, random));
    }

    public int PreviewDrawQuantity(BattleCombatant actor, BattleCombatant source, int selection, int random)
    {
        BattleActionDefinition spell = FindAction(BattleAbility.Magic, selection);
        NativeBattleDrawSlot? entry = null;
        IReadOnlyList<NativeBattleDrawSlot> slots = source.NativeDrawSlots;
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Id == selection)
            {
                entry = slots[i];
                break;
            }
        }
        if (entry is null)
        {
            throw new InvalidOperationException("The selected Draw spell is absent from the source.");
        }
        BattleDrawQuantityRule? rule = definition.DrawPolicy?.Quantity;
        bool assignedGuardianForce = rule?.AssignedGuardianForce is int gf && actor.LoadoutRow is int row
            && actor.MagicOwner?.Invoke().Records[row].Junction.GuardianForceAssignments.Contains(gf) == true;
        int quantity = NativeBattleDrawRules.Quantity(actor.Level, source.Level, actor.Magic, spell.DrawResist, entry.Resistance, random, rule, assignedGuardianForce);
        return quantity > 0 ? Math.Min(100, quantity + definition.Tuning.DrawBonus) : 0;
    }

    private void PresentNativeDrawResult(BattleCombatant actor, BattleCombatant source, BattleNativeDrawContext result, bool cast)
    {
        string text = NativeDrawResultText(actor, result, cast);
        if (definition.NativeGlobalMessages.Length != 0)
        {
            int duration = 8 * (definition.NativeMessageSpeed ?? throw new NotSupportedException("Native Draw text requires its saved message-speed byte.")) + 8;
            QueueNativeDescriptorMessage(new BattleEvent(Frame, "NativeText", actor.Id, source.Id, duration, text) { NativeMessageMode = 3 });
        }
        Log("Draw", actor.Id, source.Id, result.Added, text, drawnMagicId: !result.Failed && (cast || result.Added > 0) && result.Selection is > 0 and < 64 ? result.Selection : null);
    }

    private string NativeDrawResultText(BattleCombatant actor, BattleNativeDrawContext result, bool cast)
    {
        string name = result.Selection >= 64 ? $"{{Name {GameNames.DefaultName(GameNames.GuardianForceSubject(result.Selection - 64))}}}" : FindAction(BattleAbility.Magic, result.Selection).Name;
        int total = !result.Failed && result.Selection < 64 && !cast ? actor.MagicStocks.FirstOrDefault(stock => stock.Id == result.Selection)?.Count ?? 0 : 0;
        string stockTotal = $" ({total.ToString(System.Globalization.CultureInfo.InvariantCulture)}/100)";
        string text = result.Failed ? "Draw failed." : result.Selection >= 64 ? $"Acquired {name}." : cast ? $"Cast {name}." : $"{actor.Name} stocks {result.Added}{stockTotal} {name}.";
        if (definition.NativeGlobalMessages.Length != 0)
        {
            string digits = NativeBattleGlobalText(11);
            if (digits.Length < 11)
            {
                throw new InvalidDataException("Native Draw numeric text requires its separator and ten native digits.");
            }
            string quantity = string.Concat(result.Added.ToString(System.Globalization.CultureInfo.InvariantCulture).Select(digit => digits[digit - '0' + 1]));
            string castName = cast && !result.Failed ? definition.NativeCommandNames.ElementAtOrDefault(9) ?? throw new NotSupportedException("Draw Cast text requires the original kernel command9 name.") : "";
            text = result.Failed ? NativeBattleGlobalText(5) : result.Selection >= 64 ? NativeBattleGlobalText(51) + digits[0] + name + NativeBattleGlobalText(118) : cast ? castName + digits[0] + name : NativeBattleGlobalText(9) + digits[0] + quantity + stockTotal + digits[0] + name + NativeBattleGlobalText(result.Added == 1 ? 118 : 8);
        }
        return text;
    }

    private NativeBattleDrawSlot FilterGuardianDrawSlot(NativeBattleDrawSlot slot)
    {
        int id = slot.Id - 64;
        if (id >= 0 && (definition.MagicVitals?.IsGuardianRemoved(id) == true || guardianForces.TryGetValue(id, out BattleGuardianForceVital? gf) && gf.Acquired))
        {
            return slot with { Id = 0 };
        }
        return slot;
    }

    private void ResetNativeDrawAllocation(BattleCombatant actor)
    {
        if (actor.NativeTemplate?.NativeDrawTables is not { } tables)
        {
            actor.RestoreDrawSlots(actor.NativeDrawSlots.Select(FilterGuardianDrawSlot).ToArray());
            return;
        }
        if (tables.Length != 3 || actor.NativeAi is null)
        {
            throw new InvalidDataException("Native enemy Draw refresh requires three original DAT banks and its current level band.");
        }
        NativeBattleDrawSlot[] slots = tables[actor.NativeAi.LevelBand].Select(FilterGuardianDrawSlot).ToArray();
        actor.RestoreDrawSlots(slots);
    }

    private void RefreshNativeEnemyDrawSlots()
    {
        //47DE70 calls48B8B0/48C7A0 after queuing pending reactions through484720; their later callbacks see the refreshed Draw bank.
        foreach (BattleCombatant actor in combatants.Where(actor => actor.IsActive && !actor.IsPlayer))
        {
            ResetNativeDrawAllocation(actor);
        }
    }

    private void ValidateNativeDrawPacket(BattleAbility ability, int selection, bool cast, string? recipient, BattleNativeDrawContext? result, bool dispatched, BattleNativeAction? native, BattleTargetRequest request)
    {
        if (ability != BattleAbility.Draw)
        {
            if (recipient is not null || result is not null)
            {
                throw new InvalidDataException("Only Draw can own a prepared Draw result or separate recipient.");
            }
            return;
        }
        if (selection is < 1 or >= 80 || cast != (recipient is not null) || cast && selection >= 64 || dispatched != (result is not null))
        {
            throw new InvalidDataException("Saved Draw requires its original source, selection, recipient and dispatch result.");
        }
        if (recipient is not null)
        {
            _ = GetActor(recipient);
            BattleNativeAction? installed = FindAction(BattleAbility.Magic, selection).NativeAction;
            bool hasEffect = dispatched && result is { Failed: false };
            if (hasEffect && installed is not null && (native is null || request.Selection is BattleTargetSelection.None) || !hasEffect && native is not null)
            {
                throw new InvalidDataException("Saved Draw Cast effect disagrees with its prepared native spell and separate recipient.");
            }
        }
        else if (native is not null || dispatched && result is not null && result.Failed != (request.Selection is BattleTargetSelection.None))
        {
            throw new InvalidDataException("Prepared Stock Draw requires its selected source on success and no contacts on failure.");
        }
        if (result is not null && (result.Selection != selection || result.Quantity > NativeBattleDrawRules.MaximumQuantity(definition.DrawPolicy?.Quantity, definition.Tuning.DrawBonus) || result.Added > result.Quantity || cast && result.Added != 0 || selection >= 64 && (result.Quantity != 0 || result.Added != 0) || selection < 64 && result.Failed != (result.Quantity == 0)))
        {
            throw new InvalidDataException("Saved Draw result contradicts its prepared quantity or acquisition.");
        }
    }
}
