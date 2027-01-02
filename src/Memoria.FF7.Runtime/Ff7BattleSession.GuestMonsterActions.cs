using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public enum Ff7GuestMonsterAction
{
    Card,
    Devour
}

public sealed record Ff7GuestMonsterDefeat(int FormationId, int TargetSlot, int SourceSlot, short EnemyId, Ff7EnemyCollectibleCard? Card, byte? DevourEffect);

public sealed partial class Ff7BattleSession
{
    public IReadOnlyList<Ff7GuestMonsterDefeat> GuestMonsterDefeats => Array.AsReadOnly(state.GuestMonsterDefeats ?? []);

    public bool CanResolveGuestMonsterAction(int slot, Ff7GuestMonsterAction action)
    {
        return CanForceRemoveGuestMonster(slot) && MonsterProfile(slot) is { Removal.Disposition: "ordinary" } profile && action switch
        {
            Ff7GuestMonsterAction.Card => profile.Card is not null,
            Ff7GuestMonsterAction.Devour => profile.Devour is not null,
            _ => false
        };
    }

    private Ff7EnemyExtensionDelta? MonsterProfile(int slot) => state.EnemyExtensions?.SingleOrDefault(extension => extension.ActorSlot == slot)?.LevelProfile;

    public bool CanForceRemoveGuestMonster(int slot)
    {
        if (slot < 4 || ActorIndex(slot) < 0 || state.Outcome != Ff7BattleOutcome.Fighting || MonsterProfile(slot)?.Removal?.Permits(checked((ushort)Formation.FormationId)) == false || animations is not null && Ff7BattleActorDeath.IsBossKind(animations.DeathType(ActorModel(slot))))
        {
            return false;
        }
        Ff7BattleActorState target = Actor(slot);
        const uint prohibited = Ff7NativeBattleStatuses.DeathForce | Ff7NativeBattleStatuses.Imprisoned | Ff7NativeBattleStatuses.Peerless | Ff7NativeBattleStatuses.Resist;
        return IsAlive(target) && (target.Actor.Conditions & 8) != 0 && (target.Actor.Statuses & prohibited) == 0 &&
            (BattleStatusImmunities(target) & Ff7NativeBattleActionResolver.Death) == 0 && (state.WithdrawnMask.GetValueOrDefault() & (1 << slot)) == 0 &&
            !GuestMonsterDefeats.Any(defeat => defeat.FormationId == Formation.FormationId && defeat.TargetSlot == slot);
    }

    public bool ResolveGuestMonsterDefeat(int sourceSlot, int targetSlot, Ff7GuestMonsterAction action)
    {
        if (GetGuestBinding(sourceSlot) is null || !CanAct(Actor(sourceSlot)) || !CanResolveGuestMonsterAction(targetSlot, action))
        {
            return false;
        }
        Ff7EnemyExtensionDelta profile = MonsterProfile(targetSlot)!;
        Ff7BattleActorState target = Actor(targetSlot);
        byte? meal = action == Ff7GuestMonsterAction.Devour ? profile.Devour!.EffectFor(target.Actor.Level ?? Enemy(targetSlot).Level) : null;
        Ff7GuestMonsterDefeat defeat = new(Formation.FormationId, targetSlot, sourceSlot, profile.EnemyId, meal is null ? profile.Card : null, meal);
        state = state with { GuestMonsterDefeats = [.. state.GuestMonsterDefeats ?? [], defeat] };
        Ff7BattleQueuedCommand attribution = new(3, sourceSlot, (byte)Ff7BattleCommand.Magic, 0, (ushort)(1 << targetSlot)) { GuestAttack = true };
        PublishMonsterDefeat(attribution, target, meal is null ? 0 : profile.Devour!.Outcome);
        return true;
    }

    private void PublishMonsterDefeat(Ff7BattleQueuedCommand attribution, Ff7BattleActorState target, int amount)
    {
        Ff7BattleActionVitals before = BattleContactVitals(target);
        Ff7BattleActionVitals after = before with { Hp = 0, Statuses = before.Statuses | Ff7NativeBattleActionResolver.Death };
        Ff7BattleActionReceipt contact = new(BattleContactVitals(Actor(attribution.ActorSlot)), after, new(false, false, amount), Ff7NativeBattleActionResolver.Death, 0) { SuppressNumericPopup = amount == 0 };
        PublishHit(attribution, target with { Actor = target.Actor with { Conditions = target.Actor.Conditions & ~8u }, AwaitingTurn = false }, default, contact, runCounters: false);
    }

    public void ResolveGuestDevourMiss(int sourceSlot, int targetSlot)
    {
        if (GetGuestBinding(sourceSlot) is null || !CanAct(Actor(sourceSlot)) || !CanResolveGuestMonsterAction(targetSlot, Ff7GuestMonsterAction.Devour))
        {
            return;
        }
        const int damage = 8;
        Ff7BattleActorState target = Actor(targetSlot);
        Ff7BattleActionVitals before = BattleContactVitals(target);
        uint hp = before.Hp - Math.Min(before.Hp, damage);
        uint added = hp == 0 ? Ff7NativeBattleActionResolver.Death : 0;
        Ff7BattleActionReceipt contact = new(BattleContactVitals(Actor(sourceSlot)), before with { Hp = hp, Statuses = before.Statuses | added }, new(false, false, damage), added, 0);
        Ff7BattleQueuedCommand attribution = new(3, sourceSlot, (byte)Ff7BattleCommand.Magic, 0, (ushort)(1 << targetSlot)) { GuestAttack = true };
        PublishHit(attribution, target, default, contact);
    }

    public void ApplyGuestDevourMeal(int slot, int amount, bool healing, ushort savedStatuses, uint battleStatuses)
    {
        if (GetGuestBinding(slot) is null || !IsAlive(Actor(slot)) || amount < 0)
        {
            throw new InvalidOperationException("Devour requires its living origin character and valid meal magnitude.");
        }
        Ff7BattleActorState actor = Actor(slot);
        Ff7BattleActionVitals before = BattleContactVitals(actor);
        Ff7BattleActionReceipt receipt;
        if (healing)
        {
            uint removed = before.Statuses & Ff7GuestBattleStatuses.ToHostStatuses(savedStatuses, battleStatuses);
            Ff7BattleActionVitals after = before with { Hp = Math.Min(before.MaxHp, before.Hp + (uint)amount), Statuses = before.Statuses & ~removed };
            receipt = new(before, after, new(false, false, -amount), 0, removed)
            {
                RemovedOriginSavedStatuses = (ushort)(savedStatuses & before.OriginSavedStatuses),
                RemovedOriginBattleStatuses = battleStatuses & GetOriginBattleStatuses(slot) & Ff7GuestBattleStatuses.SupportedOwnedOriginBattle
            };
        }
        else
        {
            Ff7BattleDamageAction action = new(0x22, 0, byte.MaxValue, HasStatusOperation: savedStatuses != 0 || battleStatuses != 0, AddsStatuses: true)
            {
                FixedDamage = amount,
                AlwaysHits = true,
                GuestOriginSavedStatuses = (ushort)(savedStatuses & Ff7OriginSavedStatusRules.Supported),
                GuestOriginBattleStatuses = battleStatuses & Ff7GuestBattleStatuses.SupportedOwnedOriginBattle,
                GuestOriginStatusAttack = 200
            };
            receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(Stats(actor), before, Stats(actor), before, action, Ff7GuestBattleStatuses.ToHostStatusRecord(savedStatuses, battleStatuses, 200), random, sameActor: true, originStatusResistances: GetGuestProjection(slot)?.OriginStatusResistances, originBattleStatuses: GetOriginBattleStatuses(slot), originSourceStatuses: before.OriginSavedStatuses, originTargetStatuses: before.OriginSavedStatuses);
        }
        PublishHit(new(3, slot, 0, 0, (ushort)(1 << slot)), actor, default, receipt with { SuppressNumericPopup = true }, runCounters: false);
    }

    private bool IsGuestMonsterDefeat(SceneEnemyInstance occurrence)
    {
        int slot = Data.Enemies.Single(enemy => ReferenceEquals(enemy.Placement, occurrence)).FormationSlot + 4;
        return GuestMonsterDefeats.Any(defeat => defeat.FormationId == Formation.FormationId && defeat.TargetSlot == slot);
    }

    private short[]? CapturedCardEnemyIds()
    {
        short[] cards = GuestMonsterDefeats.Where(defeat => defeat.Card is not null).Select(defeat => defeat.EnemyId).ToArray();
        return cards.Length == 0 ? null : cards;
    }

    private Ff7MonsterCardReward[]? DropMonsterCards()
    {
        if (state.GetGuestSlotStates().Count == 0 || RewardsSuppressed)
        {
            return null;
        }
        Ff7BattleRng cardRandom = new(kernel[2].Data.Span, random.Capture());
        List<Ff7MonsterCardReward> rewards = [.. state.PendingMonsterCards ?? []];
        foreach (SceneBattleEnemy enemy in Data.Enemies)
        {
            int slot = enemy.FormationSlot + 4;
            if (MonsterProfile(slot) is not { Removal: { Disposition: "protected" } removal, Card: { DefeatRate: byte rate } card } profile ||
                removal.ExcludedFormations?.Contains(checked((ushort)Formation.FormationId)) == true || !IsDefeated(enemy.Placement) ||
                animations is not null && Ff7BattleActorDeath.IsBossKind(animations.DeathType(ActorModel(slot))))
            {
                continue;
            }
            if (cardRandom.NextByte() <= rate)
            {
                rewards.Add(new(profile.EnemyId, card));
            }
        }
        return rewards.Count == 0 ? null : rewards.ToArray();
    }

    internal Ff7BattleSnapshot CaptureFormationForSuccessor()
    {
        return Capture() with { PendingMonsterCards = DropMonsterCards() };
    }

    private void ValidateGuestMonsterDefeats(Ff7BattleSnapshot snapshot)
    {
        Ff7GuestMonsterDefeat[] defeats = snapshot.GuestMonsterDefeats ?? [];
        if (snapshot.PendingMonsterCards is { Length: > 0 } pending && (snapshot.InitialFormationId is null || snapshot.GetGuestSlotStates().Count == 0 ||
            pending.Any(offer => offer is null || offer.EnemyId < 0 || offer.Card is not { DefeatRate: not null })))
        {
            throw new InvalidDataException("A mixed battle has an invalid prior-formation card offer.");
        }
        if (defeats.Any(defeat => defeat is null || defeat.FormationId is < 0 or >= 1024 || defeat.TargetSlot is < 4 or > 9 || defeat.EnemyId < 0 ||
            (defeat.Card is null) == (defeat.DevourEffect is null) || defeat.DevourEffect > Ff7EnemyDevourProfile.MaximumEffectIndex ||
            !snapshot.GetGuestSlotStates().Any(guest => guest.Binding.HostSlot == defeat.SourceSlot)) ||
            defeats.Select(defeat => (defeat.FormationId, defeat.TargetSlot)).Distinct().Count() != defeats.Length)
        {
            throw new InvalidDataException("A mixed battle has an invalid monster defeat receipt.");
        }
        foreach (Ff7GuestMonsterDefeat defeat in defeats.Where(defeat => defeat.FormationId == snapshot.FormationId))
        {
            Ff7BattleActorState? actor = snapshot.Actors.SingleOrDefault(actor => actor.Actor.Slot == defeat.TargetSlot);
            Ff7EnemyExtensionDelta? profile = snapshot.EnemyExtensions?.SingleOrDefault(extension => extension.ActorSlot == defeat.TargetSlot)?.LevelProfile;
            if (actor is null || actor.Actor.HitPoints != 0 || (actor.Actor.Conditions & 8u) != 0 || profile is null || profile.EnemyId != defeat.EnemyId ||
                profile.Removal?.Permits(checked((ushort)defeat.FormationId)) != true || defeat.Card is { } card && card != profile.Card ||
                defeat.DevourEffect is byte effect && profile.Devour?.EffectFor(actor.Actor.Level ?? Enemy(defeat.TargetSlot).Level) != effect)
            {
                throw new InvalidDataException("A mixed battle monster defeat conflicts with its target allocation.");
            }
        }
    }
}
