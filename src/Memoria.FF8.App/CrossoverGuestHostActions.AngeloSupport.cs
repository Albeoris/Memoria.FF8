using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestSearchPreparation(byte Item, NativeCrtRandomState Crt);

internal sealed partial class CrossoverGuestHostActions : IFf7BattleGuestAngeloSupport, IFf7BattleGuestAutomaticSupport
{
    private byte sourceBattleFlagsKnownMask = byte.MaxValue;
    private readonly Lazy<LiveMenuCatalog> supportNames;
    private CrossoverGuestSearchPreparation? preparedSearch;

    public byte AutomaticSupportCooldown => assets.ReadNativeSupportRules().Cooldown;
    public bool HasOccupiedGuestSummon => encounter.GuardianCharge is not null;

    internal void BindAutomaticSupportFlags(byte knownMask)
    {
        sourceBattleFlagsKnownMask = knownMask;
    }

    public Ff7BattleGuestSupportSelection? SelectAutomaticSupport(Ff7BattleSession battle, Ff7BattleGuestSupportStage stage, bool gilgameshUsed, bool summonOccupied, Func<byte> nextRandomByte)
    {
        byte flags = (byte)(sourceBattleFlags & sourceBattleFlagsKnownMask);
        bool hasGuardian = HasAcquiredSupportGuardian;
        NativeCharacterVitals vitals = encounter.Working;
        Ff7BattleActorState[] enemies = battle.Actors.Where(actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints != 0 && (actor.Actor.Conditions & 0x18) != 0).ToArray();
        ushort legalEnemies = checked((ushort)enemies.Where(actor => Ff7GuestBattleStatuses.IsLivingTarget(actor.Actor, allowsPetrify: false)).Sum(actor => 1 << actor.Actor.Slot));
        NativePeriodicAngeloActor[] party = battle.Actors.Where(actor => actor.Actor.Slot < 3).Select(actor => ReadPeriodicAngeloActor(battle, actor, flags, hasGuardian)).ToArray();
        switch (stage)
        {
            case Ff7BattleGuestSupportStage.Entry:
                if (encounter.GuardianProgress.AllowsAutomaticSummon(vitals, GuardianAutoSummon.Odin) && NativeBattleSupportPolicy.RollOdin(flags, hasGuardian, summonOccupied, () => AutomaticSummonDamage(GuardianAutoSummon.Odin).HasValue || enemies.All(actor => battle.CanForceRemoveGuestMonster(actor.Actor.Slot)), () => nextRandomByte()) && legalEnemies != 0)
                {
                    return Guardian(0);
                }
                if (encounter.GuardianProgress.AllowsAutomaticSummon(vitals, GuardianAutoSummon.Gilgamesh) && NativeBattleSupportPolicy.RollGilgamesh(flags, hasGuardian, summonOccupied, gilgameshUsed, true, () => nextRandomByte()) is byte entry)
                {
                    return Guardian(entry);
                }
                break;
            case Ff7BattleGuestSupportStage.Periodic:
                if (encounter.GuardianProgress.AllowsAutomaticSummon(vitals, GuardianAutoSummon.Gilgamesh) && NativeBattleSupportPolicy.RollGilgamesh(flags, hasGuardian, summonOccupied, gilgameshUsed, false, () => nextRandomByte()) is byte periodic)
                {
                    return Guardian(periodic);
                }
                if (encounter.GuardianProgress.AllowsAutomaticSummon(vitals, GuardianAutoSummon.Angelo) && NativeBattleSupportPolicy.RollAngelo(party, () => nextRandomByte()) is { } angelo)
                {
                    return new(checked((ushort)(0xF000 | angelo.ActionId)), checked((ushort)(1 << angelo.Target)), Ff7BattleGuestReaction.AngeloPeriodic);
                }
                break;
            case Ff7BattleGuestSupportStage.Defeat:
                if (encounter.GuardianProgress.AllowsAutomaticSummon(vitals, GuardianAutoSummon.Phoenix) && NativeBattleSupportPolicy.RollPhoenix((flags & 4) != 0 || encounter.PhoenixUnlockedByPinion, excludedEncounter: false, summonOccupied, party.Any(actor => actor.Targetable && (actor.SavedStatuses & 5) == 1), legalEnemies != 0, () => nextRandomByte()))
                {
                    return Guardian(1);
                }
                break;
        }
        return null;

        Ff7BattleGuestSupportSelection Guardian(byte id)
        {
            return new(checked((ushort)(0xF500 | id)), legalEnemies, Ff7BattleGuestReaction.AutomaticGuardian);
        }
    }

    private int? AutomaticSummonDamage(GuardianAutoSummon kind)
    {
        NativeCharacterVitals vitals = encounter.Working;
        return vitals.GetAutomaticGuardianId(kind) is int id ? vitals.GetGuardianDefinition(id)!.DamagePower : null;
    }

    private bool HasAcquiredSupportGuardian => Enumerable.Range(0, encounter.Working.GuardianForces.Length).Any(id => encounter.GuardianProgress.GuardianAcquired(encounter.Working, id));

    private NativePeriodicAngeloActor ReadPeriodicAngeloActor(Ff7BattleSession battleHost, Ff7BattleActorState actor, byte flags, bool hasGuardian)
    {
        int slot = actor.Actor.Slot;
        ushort saved = battleHost.GetOriginSavedStatuses(slot);
        uint battle = battleHost.GetOriginBattleStatuses(slot);
        if (BattleCombatant.IsBelowQuarterHitPointThreshold(checked((int)actor.Actor.HitPoints), checked((int)actor.Actor.MaxHitPoints), encounter.InclusiveLowHitPointThreshold))
        {
            saved |= 0x100;
        }
        CrossoverGuestHostActions? guest = encounter.GuestAt(slot);
        byte learned = hasGuardian && (sourceBattleFlagsKnownMask & 0x10) != 0 && (flags & 0x10) == 0 && guest?.CanUseLimitFamily(BattleLimitFamily.Combine) == true
            ? checked((byte)((guest.originLimitProgress?.AngeloFlags ?? 0) & 15)) : (byte)0;
        if (encounter.Items is null)
        {
            learned &= 0xF7;
        }
        return new(slot, slot, (actor.Actor.Conditions & 8) != 0 || actor.Actor.HitPoints == 0 && (actor.Actor.Conditions & 0x10) != 0, learned, saved, battle);
    }

    private CrossoverGuestSearchPreparation PrepareAngeloSearch(Func<byte> nextRandomByte)
    {
        bool rareItem = (encounter.Working.GetEncounterAbilityFlags() & 2) != 0;
        int item = NativeBattleSupportPolicy.SelectSearchItem(encounter.CrtRandom, encounter.Preferences.ChocoboWorldMode, rareItem, () => nextRandomByte(), out NativeCrtRandomState remaining);
        return new(checked((byte)item), remaining);
    }

    private string CommitAngeloSearch(CrossoverGuestSearchPreparation search, long tick)
    {
        CrossoverGuestItemInventory inventory = encounter.Items ?? throw new InvalidDataException("Angelo Search lost its original item inventory.");
        bool acquired = ChocoboRewardCatalog.FindItem(search.Item) is { } reward && encounter.ChocoboRewards.AcquiredUniqueRewardIds.Contains(reward.Id);
        encounter.Items = inventory.GrantSearch(host.RequestId, tick, ActorSlot, search.Item, encounter.OriginalChocoboRewards, out int granted);
        string name = supportNames.Value.ItemName(search.Item) ?? throw new InvalidDataException("The original Angelo Search item has no localized name.");
        string?[] messages = assets.ReadNativeGlobalBattleMessages();
        return granted > 0 ? messages[71] + name + messages[encounter.Tuning.AngeloSearchSuccessText] : acquired ? $"{name}: already obtained." : $"{name}: inventory full.";
    }

    public Ff7BattleGuestReaction? SelectAngeloSupport(uint hitPoints, uint maximumHp, ushort savedStatuses, uint battleStatuses)
    {
        if (!encounter.GuardianProgress.AllowsAutomaticSummon(encounter.Working, GuardianAutoSummon.Angelo) || !CanUseLimitFamily(BattleLimitFamily.Combine) || (sourceBattleFlags & 0x10) != 0 || originLimitProgress is not { } learned ||
            !HasAcquiredSupportGuardian)
        {
            return null;
        }
        if (hitPoints == 0)
        {
            return (battleStatuses & 0x10000) == 0 && (learned.AngeloFlags & 4) != 0 && ProcessRandomByte() <= 32 ? Ff7BattleGuestReaction.AngeloReverse : null;
        }
        if ((savedStatuses & 5) != 0 || (battleStatuses & 0x4009) != 0)
        {
            return null;
        }
        if ((learned.AngeloFlags & 2) != 0 && BattleCombatant.IsBelowQuarterHitPointThreshold(checked((int)hitPoints), checked((int)maximumHp), encounter.InclusiveLowHitPointThreshold) && ProcessRandomByte() <= 16)
        {
            return Ff7BattleGuestReaction.AngeloRecover;
        }
        return (learned.AngeloFlags & 1) != 0 && ProcessRandomByte() <= 16 ? Ff7BattleGuestReaction.AngeloRush : null;
    }

    private CrossoverGuestAbility? ReadAngeloSupportAbility(ushort ability)
    {
        if (ability == 0xF5FF)
        {
            BattleNativeAction phoenix = assets.NativeActions.Single(action => action.Command == 245 && action.ActionId == 1);
            return new(ability, 0, "Support", phoenix.Name ?? throw new InvalidDataException("Phoenix lacks its localized action name."), BattleSession.NativePhoenixRevivalAction() with { Name = phoenix.Name }, 1, null);
        }
        if (ability is not (>= 0xF00B and <= 0xF00E or 0xF500 or 0xF501 or >= 0xF507 and <= 0xF50A))
        {
            return null;
        }
        byte command = (ability & 0x100) == 0 ? (byte)240 : (byte)245;
        BattleNativeAction action = assets.NativeActions.Single(action => action.Command == command && action.ActionId == (ability & 255));
        if (command == 245)
        {
            action = GuardianEffectRules.ApplyZantetsukenDamage(action, AutomaticSummonDamage(action.ActionId == 0 ? GuardianAutoSummon.Odin : GuardianAutoSummon.Gilgamesh));
        }
        if (action is not { KernelSection: 9, HitCount: 1 } ||
            !(action is { Command: 245, AttackType: 11 or 35 } or { ActionId: 11, AttackType: 1, TargetFlags: 0x59 } or { ActionId: 12, AttackType: 32, TargetFlags: 0x19 } or
                { ActionId: 13, AttackType: 5, TargetFlags: 0x19 } or { ActionId: 14, AttackType: 23, TargetFlags: 0x19 }))
        {
            throw new InvalidDataException("The selected Angelo reaction has no original support action.");
        }
        NativeCharacterVitals vitals = encounter.Working;
        int[] guardians = Enumerable.Range(0, vitals.GuardianForces.Length).Where(id => encounter.GuardianProgress.GuardianAcquired(vitals, id)).ToArray();
        int level = guardians.Select(id => (int)NativeStatDefinitions.Level(vitals.GuardianForces[id].Experience, vitals.Definitions.GuardianForces[id])).DefaultIfEmpty(1).Sum();
        return new(ability, command, "Support", action.Name ?? throw new InvalidDataException("The source action has no battle name."), action, 1, null) { AbilityLevel = level / Math.Max(1, guardians.Length) };
    }
}
