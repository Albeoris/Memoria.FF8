namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private NativeCharacterVitals? magicVitals;
    public NativeCharacterVitals? MagicVitals => magicVitals?.DeepCopy();
    public bool InfiniteMagic => magicVitals?.MagicSystem.InfiniteMagic == true && !UnlimitedMagic;
    public bool UnlimitedMagic => magicVitals?.MagicSystem.UnlimitedMagic ?? definition.Tuning.UnlimitedMagic;

    public int GetMagicStockCapacity(string actorId, int spellId)
    {
        BattleCombatant actor = GetActor(actorId);
        if (actor.MagicPoints is not null)
        {
            return 0;
        }
        if (magicVitals is not null && actor.LoadoutRow is int row)
        {
            return magicVitals.RemainingMagicStock(row, spellId);
        }
        bool hasEmptySlot = false;
        foreach (NativeMagicStock entry in actor.NativeMagicInventory)
        {
            if (entry.SpellId == spellId)
            {
                return Math.Max(0, 100 - entry.Count);
            }
            hasEmptySlot |= entry.SpellId == 0;
        }
        return hasEmptySlot ? 100 : 0;
    }

    public int? GetSharedMagicJunctionOwnerCharacterId(string actorId, int spellId)
    {
        if (magicVitals?.MagicSystem.SharedMagicStock != true)
        {
            return null;
        }
        int? owner = GetMagicJunctionOwner(actorId, spellId);
        return owner is int row ? magicVitals.Records[row].CharacterId : null;
    }

    public int? GetMagicJunctionOwner(string actorId, int spellId)
    {
        if (magicVitals is null || GetActor(actorId).LoadoutRow is not int owner)
        {
            return null;
        }
        if (magicVitals.MagicSystem.SharedMagicStock)
        {
            return MagicJunctionPolicy.GetOwner(magicVitals, spellId);
        }
        return Enumerable.Range(0, 19).Any(slot => magicVitals.Records[owner].Junction.MagicJunctions[slot] == spellId && magicVitals.JunctionMagicSlotAvailable(owner, slot)) ? owner : null;
    }

    private void InitializeBattleMagic(NativeCharacterVitals? source, bool newEncounter, bool alreadyOwned = false)
    {
        magicVitals = alreadyOwned ? source : source?.DeepCopy();
        if (magicVitals is null)
        {
            return;
        }
        magicVitals.ValidateWithMagicSystemConsistency();
        if (newEncounter)
        {
            magicVitals = MagicCastingService.BeginEncounter(magicVitals, Guid.NewGuid().ToString("N"));
        }
        foreach (BattleCombatant actor in combatants.Where(actor => actor.IsPlayer && actor.MagicRecordId is not null))
        {
            BindBattleMagicOwner(actor);
        }
    }

    private void BindBattleMagicOwner(BattleCombatant actor)
    {
        if (actor.MagicPoints is not null)
        {
            return;
        }
        actor.MagicOwner = () => magicVitals!;
        actor.SetMagicOwner = next =>
        {
            magicVitals = next;
            foreach (BattleCombatant player in allies)
            {
                ReprojectNativePlayerStatistics(player);
            }
        };
    }

    public MagicCastQuote QuoteMagic(string actorId, int spellId)
    {
        return QuoteMagic(GetActor(actorId), spellId, null);
    }

    private MagicCastQuote QuoteMagic(BattleCombatant actor, int spellId, string? actionId)
    {
        if (actor.MagicPoints is { } pool)
        {
            return pool.Quote(spellId);
        }
        bool freeStock = HasStockPreservingAbility(actor);
        MagicCastQuote quote;
        if (magicVitals is not null && actor.MagicRecordId is int row && magicVitals.SupportsStockedSpell(spellId))
        {
            quote = UsesBloodMagic(actor.Id) ? BattleBloodMagic.Quote(magicVitals, row, spellId) : MagicCastingService.Quote(magicVitals, row, spellId, MagicCastContext.Battle, actionId, preservesStock: freeStock);
        }
        else
        {
            int stock = actor.MagicStocks.FirstOrDefault(stock => stock.Id == spellId)?.Count ?? 0;
            quote = new(actor.IsPlayer && (UnlimitedMagic || freeStock) && stock > 0 ? int.MaxValue : stock, stock, stock > 0);
        }
        if (quote.Allowed && actor.IsPlayer && actor.Magic > 0 && definition.DrawPolicy is { RequireBattleMagicForSpell: true } policy)
        {
            int? resistance = installedActions.Find(BattleAbility.Magic, spellId)?.DrawResist;
            return policy.ApplyStockedSpellRequirement(quote, actor.Magic, resistance);
        }
        return quote;
    }

    public int GetAvailableMagicCasts(string actorId, int spellId, string? actionId = null)
    {
        return QuoteMagic(GetActor(actorId), spellId, actionId).Available;
    }

    private bool HasStockPreservingAbility(BattleCombatant actor)
    {
        return actor.IsPlayer && definition.DrawPolicy?.PreservesStock(actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? 0) == true;
    }

    private static int MagicCost(BattleCombatant actor, BattleAttackCommand command)
    {
        return NativeBattleMagicRepetition.Cost(Math.Max(1, command.MagicCasts.Length), actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? 0);
    }

    private BattleAttackCommand EnsureMagicReservation(BattleCombatant actor, BattleAttackCommand command)
    {
        if (magicVitals is null || actor.MagicRecordId is not int row || !actor.IsPlayer || command.FreeNativeMagic || command.Ability == BattleAbility.Draw || command.MagicReservationId is not null || command.Ability != BattleAbility.Magic && command.NativeAction?.Command != 2)
        {
            return command;
        }
        int spell = command.NativeAction?.ActionId ?? command.ActionId;
        if (spell is < 1 or > NativeMagicStock.MaximumSpellId)
        {
            throw new InvalidOperationException("Inventory magic requires a supported stock identity.");
        }
        if (actor.MagicPoints is not null || command.Ability == BattleAbility.Magic && UsesBloodMagic(actor.Id))
        {
            return command;
        }
        string identity = Guid.NewGuid().ToString("N");
        int count = Math.Min(MagicCost(actor, command), GetAvailableMagicCasts(actor.Id, spell));
        if (count == 0)
        {
            throw new InvalidOperationException(QuoteMagic(actor, spell, null).Reason ?? "No available magic casts remain.");
        }
        magicVitals = MagicCastingService.Reserve(magicVitals, row, spell, MagicCastContext.Battle, identity, count, preservesStock: HasStockPreservingAbility(actor));
        return command with { MagicReservationId = identity };
    }

    private void CommitMagicReservation(string? identity, int performedCount = 1)
    {
        if (identity is not null && magicVitals is not null)
        {
            magicVitals = MagicCastingService.Commit(magicVitals, identity, performedCount);
            foreach (BattleCombatant player in combatants.Where(candidate => candidate.IsPlayer))
            {
                ReprojectNativePlayerStatistics(player);
            }
        }
    }

    private void ReleaseMagicReservation(string? identity)
    {
        if (identity is not null && magicVitals is not null)
        {
            magicVitals = MagicCastingService.Release(magicVitals, identity);
        }
    }

    private void ValidateRestoredMagicActions(BattleActionPresentation? settledHostedRecovery, string? hostedReservation)
    {
        if (magicVitals is null)
        {
            return;
        }
        MagicSystemState current = magicVitals.MagicSystem;
        if (string.IsNullOrWhiteSpace(current.EncounterId))
        {
            throw new InvalidDataException("A saved battle magic ledger requires its genuine encounter identity.");
        }
        if (definition.MagicVitals is { } initial)
        {
            MagicSystemState before = initial.MagicSystem;
            if (before.SharedMagicStock != current.SharedMagicStock || before.InfiniteMagic != current.InfiniteMagic || before.UnlimitedMagic != current.UnlimitedMagic || before.HistoriesInitialized != current.HistoriesInitialized || !before.AttackModes.SequenceEqual(current.AttackModes) || !before.SharedFieldMasks.SequenceEqual(current.SharedFieldMasks) || !before.PersonalFieldMasks.Zip(current.PersonalFieldMasks).All(pair => pair.First.SequenceEqual(pair.Second)))
            {
                throw new InvalidDataException("A battle checkpoint cannot change its saved magic rules or field histories.");
            }
            if (definition.Combatants.Any(actor => actor.MagicRecordId is int row && initial.Records[row].CharacterId != magicVitals.Records[row].CharacterId))
            {
                throw new InvalidDataException("A saved magic bank cannot change the current caster identity or profile.");
            }
        }
        if (hostedReservation is not null && FindReservation(hostedReservation) is not null)
        {
            throw new InvalidDataException("A hosted completion cannot carry an unsettled magic reservation.");
        }
        List<(string Identity, string Actor, int Spell)>? references = null;
        foreach (BattleAttackCommand command in actions)
        {
            CheckReference(command.MagicReservationId, command.ActorId, command.Ability, command.ActionId, command.NativeAction, command.FreeNativeMagic, command.GuardianFormAction, settled: false);
            if (command.MagicReservationId is not string identity)
            {
                continue;
            }
            BattleCombatant caster = GetActor(command.ActorId);
            MagicCastReservation? reservation = FindReservation(identity);
            int cost = Math.Min(MagicCost(caster, command), GetAvailableMagicCasts(command.ActorId, command.ActionId, identity));
            if (reservation is null || reservation.Count != cost || reservation.PreservesStock != (!current.InfiniteMagic && !current.UnlimitedMagic && HasStockPreservingAbility(caster)))
            {
                throw new InvalidDataException("A saved repeated spell requires its complete quoted cast reservation.");
            }
        }
        if (ActiveAction is { } active)
        {
            bool settled = hostedReservation is not null && ReferenceEquals(active, settledHostedRecovery) && active is { Phase: BattleActionPhase.Recovery, MagicReservationId: null };
            CheckReference(active.MagicReservationId, active.ActorId, active.Ability, active.ActionId, active.NativeAction, active.FreeNativeMagic, active.GuardianFormAction, settled);
        }
        if (nativeTimedAction is { } timed)
        {
            BattleActionPresentation action = timed.Command;
            CheckReference(action.MagicReservationId, action.ActorId, action.Ability, action.ActionId, action.NativeAction, action.FreeNativeMagic, action.GuardianFormAction, settled: false);
        }
        foreach (MagicCastReservation reservation in current.Reservations)
        {
            if (reservation.Context != MagicCastContext.Battle || !HasReservationOwner(reservation))
            {
                throw new InvalidDataException("A saved battle reservation lacks its exact queued spell and physical actor record.");
            }
        }
        if (references is not null)
        {
            foreach (var reference in references)
            {
                if (FindReservation(reference.Identity) is null && Array.IndexOf(current.CommittedActionIds, reference.Identity) < 0)
                {
                    throw new InvalidDataException("A queued spell lost its saved resource identity.");
                }
            }
        }

        void CheckReference(string? identity, string actor, BattleAbility ability, int actionId, BattleNativeAction? native, bool free, BattleGuardianFormAction? formAction, bool settled)
        {
            bool innate = formAction is { } binding && GetGuardianForm(actor) is { EntryCompleted: true } form && ReadGuardianFormBinding(form, binding).Cost == BattleGuardianFormActionCost.Innate;
            if (free && !(innate && ability == BattleAbility.Magic && native?.Command == 2 || ability == BattleAbility.Magic && native?.Command == 247 || ability == BattleAbility.EnemyAbility && native?.Command == 2 && (NativeBattleStatusBits(GetActor(actor)) & 0x2000000) != 0))
            {
                throw new InvalidDataException("A saved free spell requires its original reflected or Angel Wing source.");
            }
            bool bloodMagic = ability == BattleAbility.Magic && formAction is null && UsesBloodMagic(actor);
            bool required = !free && !bloodMagic && ability != BattleAbility.Draw && GetActor(actor) is { MagicRecordId: not null, MagicPoints: null } && (ability == BattleAbility.Magic || native?.Command == 2);
            if (identity is not null)
            {
                (references ??= []).Add((identity, actor, native?.ActionId ?? actionId));
            }
            else if (required && !settled)
            {
                throw new InvalidDataException("A saved ordinary spell requires its original cast reservation identity.");
            }
        }

        MagicCastReservation? FindReservation(string identity)
        {
            foreach (MagicCastReservation reservation in current.Reservations)
            {
                if (reservation.ActionId == identity)
                {
                    return reservation;
                }
            }
            return null;
        }

        bool HasReservationOwner(MagicCastReservation reservation)
        {
            if (references is not null)
            {
                foreach (var reference in references)
                {
                    if (reference.Identity == reservation.ActionId && reference.Spell == reservation.SpellId && GetActor(reference.Actor).MagicRecordId == reservation.ActorRow)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    private bool CanExecuteMagicReservation(BattleCombatant actor, BattleAttackCommand command, bool admitSilencedInvocation = false)
    {
        if (command.Ability == BattleAbility.Magic && !command.FreeNativeMagic && (actor.MagicPoints is not null || UsesBloodMagic(actor.Id)))
        {
            return actor.Abilities.Contains(BattleAbility.Magic) && (admitSilencedInvocation && command.MagicCasts.IsDefaultOrEmpty || (NativeSavedStatusBits(actor) & 0x10) == 0) && QuoteMagic(actor, command.ActionId, null).Allowed;
        }
        if (command.MagicReservationId is null || magicVitals is null || actor.MagicRecordId is not int row)
        {
            return true;
        }
        MagicCastReservation? reservation = magicVitals.MagicSystem.Reservations.FirstOrDefault(candidate => candidate.ActionId == command.MagicReservationId);
        if (reservation is null)
        {
            return false;
        }
        if (command.MagicCasts.Length > 1)
        {
            return GetAvailableMagicCasts(actor.Id, command.ActionId, reservation.ActionId) > 0 && (NativeSavedStatusBits(actor) & 0x10) == 0 && actor.Abilities.Contains(BattleAbility.Magic);
        }
        MagicCastQuote quote = QuoteMagic(actor, reservation.SpellId, reservation.ActionId);
        return quote.Available > 0 && (command.Ability != BattleAbility.Magic || (admitSilencedInvocation || (NativeSavedStatusBits(actor) & 0x10) == 0) && (command.GuardianFormAction.HasValue || actor.Abilities.Contains(BattleAbility.Magic) || HasRetainedReservedCommand(actor, command.Ability, command.NativeQueuedCommand)));
    }

    private BattleAttackCommand RevalidateSmartAttack(BattleCombatant actor, BattleAttackCommand command)
    {
        if (command.SmartAttack is not { } confirmed)
        {
            return command;
        }
        BattleCombatant target = GetActor(confirmed.TargetId);
        BattleSmartAttackPreview now = SelectSmartAttack(actor, target, confirmed.ForcePhysical, command.MagicReservationId);
        bool targetAvailable = IsEligibleDrawOpponent(actor, target);
        bool same = now.TargetSlot == confirmed.TargetSlot && targetAvailable && now.Ability == confirmed.Ability && now.Ability is BattleAbility.Magic or BattleAbility.Draw && now.ActionId == confirmed.ActionId && now.CastCount == confirmed.CastCount && now.DrawSourceId == confirmed.DrawSourceId && now.DrawSourceIndex == confirmed.DrawSourceIndex && now.DrawSourceSlot == confirmed.DrawSourceSlot;
        if (same)
        {
            return command;
        }
        ReleaseMagicReservation(command.MagicReservationId);
        BattleCombatant physicalTarget = targetAvailable ? target : enemies.FirstOrDefault(candidate => IsEligibleDrawOpponent(actor, candidate)) ?? target;
        byte physical = PhysicalCommand(actor);
        return new(actor.Id, physicalTarget.Id, SelectBattleTarget(physicalTarget)) { NativeQueuedCommand = physical, NativeAction = physical == 12 ? FindNativeCommandAction(actor, 12, 0) : null };
    }
}
