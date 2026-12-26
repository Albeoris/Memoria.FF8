using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuestStatusHostTests
{
    [Fact]
    public void SightUnseeingRequiresAndConsumesBlindDuringAWeaponAttack()
    {
        using Fixture fixture = new(engineAbility: EngineGuardianAbilities.SightUnseeing);
        fixture.IsolateReadyPlayer(0);
        ushort key = CrossoverGuestAbilityCatalog.Key(EngineGuardianAbilities.SightUnseeingCommand, 0);
        Assert.NotNull(Assert.Single(fixture.Host.Commands(0), command => command.Argument == key).UnsupportedReason);
        Ff7BattleSnapshot opening = fixture.Host.Capture();
        int index = Array.FindIndex(opening.Actors, actor => actor.Actor.Slot == 0);
        Ff7BattleActorState user = opening.Actors[index];
        opening.Actors[index] = user with { Actor = user.Actor with { Statuses = user.Actor.Statuses | Ff7NativeBattleActionResolver.Darkness } };
        fixture.RestoreQueuedBoundary(opening);
        Assert.Null(Assert.Single(fixture.Host.Commands(0), command => command.Argument == key).UnsupportedReason);
        Assert.Equal(2, fixture.Providers[0].DescribeMagic(key).Attack.OriginDamageMultiplier);
        Assert.True(fixture.Host.Submit(0, Ff7BattleCommand.Magic, key, 1 << 4));
        Assert.Equal(1, fixture.Complete(0, 1));
        Assert.Equal(0u, fixture.Host.Actors.Single(actor => actor.Actor.Slot == 0).Actor.Statuses & Ff7NativeBattleActionResolver.Darkness);
        Assert.Equal(user.Actor.HitPoints, fixture.Hp(0));
    }

    [Theory]
    [InlineData(EngineGuardianAbilities.Taunt, 2, 0)]
    [InlineData(EngineGuardianAbilities.Hide, 1, 1)]
    public void GuestInterceptionRedirectsTheNextPhysicalAttackAfterRestoringTheQueue(string ability, ushort original, int redirected)
    {
        using Fixture fixture = new(engineAbility: ability);
        if (ability == EngineGuardianAbilities.Taunt)
        {
            fixture.IsolateReadyPlayer(0);
            ushort key = CrossoverGuestAbilityCatalog.Key(EngineGuardianAbilities.TauntCommand, 0);
            Assert.Null(Assert.Single(fixture.Host.Commands(0), command => command.Argument == key).UnsupportedReason);
            Assert.True(fixture.Host.Submit(0, Ff7BattleCommand.Magic, key, 1 << 4));
            for (int tick = 0; tick < 200 && fixture.Host.Actors.Single(actor => actor.Actor.Slot == 4).ProvokedByGuest is null; tick++)
            {
                fixture.Host.Advance(waitForCommand: true);
            }
            Assert.Equal(0, fixture.Host.Actors.Single(actor => actor.Actor.Slot == 4).ProvokedByGuest);
        }
        Ff7BattleSnapshot opening = fixture.Host.Capture();
        int enemy = Array.FindIndex(opening.Actors, actor => actor.Actor.Slot == 4);
        Ff7BattleActorState source = opening.Actors[enemy];
        opening.Actors[enemy] = source with { Actor = source.Actor with { Statuses = 0, Strength = 30 }, Timers = Ff7NativeBattleStatusClock.Apply(source.Timers, source.Actor.Statuses, 0), Gauge = 0, AwaitingTurn = false };
        SceneBattleAttack machineGun = fixture.Host.Data.Attacks.Single(attack => attack.Id == 0x110);
        Ff7BattleQueuedCommand attack = new(2, 4, 0x20, checked((ushort)machineGun.Slot), original, machineGun.Id);
        fixture.RestoreQueuedBoundary(opening with { Queue = Ff7BattleCommandQueue.Enqueue(opening.Queue, attack) });
        for (int tick = 0; tick < 600 && fixture.Host.LastHit is not { Source: 4 }; tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
        }
        Assert.Equal(redirected, fixture.Host.LastHit?.Target);
        Assert.Null(fixture.Host.Actors.Single(actor => actor.Actor.Slot == 4).ProvokedByGuest);
    }

    [Fact]
    public void BloodMagicUsesTheGuestMagicMenuAndChargesEachCastUntilKnockout()
    {
        using Fixture fixture = new(cureStock: 1, infiniteMagic: true, engineAbility: EngineGuardianAbilities.BloodMagic);
        fixture.Cast(0, "Triple", 2);
        fixture.Ready(1);
        CrossoverGuestHostActions guest = fixture.Providers[1];
        ushort cure = fixture.Spell("Cure");
        Ff7Scene.BattleMenuGroup group = Assert.Single(Ff7Scene.ReadGuestBattleMenuGroups(fixture.Host.PlayerMenuCommands(1), guest.ReadEquippedBattleCommands(), guest.HasOriginItems), entry => entry.Name == "Blood Magic");
        Assert.Contains(group.Options, option => option.Argument == cure);
        Assert.Contains(3, guest.MagicCastCounts(cure));
        Assert.Equal(5000u, fixture.Hp(1));
        Assert.True(fixture.Host.SubmitGuestMagicSequence(1, cure, [1, 1, 1]));
        fixture.Complete(1, 2);
        Assert.Equal(0u, fixture.Hp(1));
        Assert.Equal(1, fixture.Stock(cure));
        Assert.Equal(0, guest.WorkingStock.MagicSystem.SharedBattleMasks[cure]);
        Assert.Empty(fixture.Host.Capture().GuestMagicSequences);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Equipped_Mug_keeps_its_label_and_credits_the_host_after_cold_contact(bool smartAttack)
    {
        const ushort replacedItem = 42;
        using Fixture fixture = new(mug: true, additionalItems: ["Potion"], formationId: 420);
        fixture.Ready(0);
        Ff7BattleSession host = fixture.Host;
        CrossoverGuestHostActions guest = fixture.Providers[0];
        BattleNativeCommandBinding native = Assert.Single(guest.ReadEquippedBattleCommands(), binding => binding.Command == 12);
        Ff7Scene.BattleMenuGroup entry = Assert.Single(Ff7Scene.ReadGuestBattleMenuGroups(host.PlayerMenuCommands(0), guest.ReadEquippedBattleCommands(), guest.HasOriginItems), group => group.Category.Command == Ff7BattleCommand.Attack);
        Ff7BattleCommandOption mug = Assert.Single(entry.Options);
        Assert.Equal(native.Name, entry.Name);
        Assert.Equal(native.Name, mug.DisplayName);
        Assert.NotEqual(0, mug.ValidTargets & (1 << 4));
        Assert.Null(mug.UnsupportedReason);
        Assert.Null(host.GuestAbilityTargetUnsupportedReason(0, Ff7BattleCommand.Attack, 0, 4));
        Assert.Equal((ushort)100, guest.PlayerAttackTheftLevel);
        ushort potion = fixture.Item("Potion");
        int potionStock = guest.ItemStock(potion);
        Assert.True(potionStock > 0);
        Assert.DoesNotContain(host.Capture().Inventory, item => item.ItemId == replacedItem);
        uint beforeHp = fixture.Hp(4);
        if (smartAttack)
        {
            BattleSmartAttackPreview preview = guest.PreviewSmartAttack(4, forcePhysical: true);
            Assert.Equal(BattleAbility.Attack, preview.Ability);
            Assert.True(guest.SubmitSmartAttack(preview));
        }
        else
        {
            Assert.True(host.Submit(0, Ff7BattleCommand.Attack, 0, 1 << 4));
        }
        fixture.RestoreQueuedBoundary();
        for (int tick = 0; tick < 200 && fixture.Host.Action is null; tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
        }
        Assert.True(fixture.Host.Action is { GuestPlayerTheft: true, Applied: false });
        fixture.RestoreQueuedBoundary();
        Assert.Equal(1, fixture.Complete(0, 1));
        Assert.False(fixture.Host.Actors.Single(actor => actor.Actor.Slot == 0).AwaitingTurn);
        for (int tick = 0; tick < 200 && !fixture.Host.Capture().Inventory.Any(item => item.ItemId == replacedItem); tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
        }
        Ff7BattleSnapshot settled = fixture.Host.Capture();
        Assert.True(fixture.Hp(4) < beforeHp);
        Assert.True(settled.Actors.Single(actor => actor.Actor.Slot == 4).PlayerTheftConsumed);
        Assert.False(settled.Actors.Single(actor => actor.Actor.Slot == 6).PlayerTheftConsumed);
        Assert.Equal(1, Assert.Single(settled.Inventory, item => item.ItemId == replacedItem).Quantity);
        Assert.Equal(potionStock, fixture.Providers[0].ItemStock(potion));
    }

    [Fact]
    public void Smart_Attack_prefers_equipped_Mug_until_the_FFVII_target_item_is_consumed()
    {
        using Fixture fixture = new(mug: true, additionalSpells: ["Fire"], formationId: 420, smartMagic: true);
        fixture.Ready(0);
        Ff7BattleSnapshot saved = fixture.Host.Capture();
        int target = Array.FindIndex(saved.Actors, actor => actor.Actor.Slot == 4);
        Ff7BattleActorState actor = saved.Actors[target];
        saved.Actors[target] = actor with { Actor = actor.Actor with { HitPoints = 30000, MaxHitPoints = 30000, Defense = 510, MagicDefense = 0 } };
        fixture.RestoreQueuedBoundary(saved);
        string before = JsonSerializer.Serialize(fixture.Host.Capture());
        Assert.True(fixture.Host.GuestMugHasItem(0, 4));
        Assert.False(fixture.Host.GuestMugHasItem(1, 4));
        BattleSmartAttackPreview mug = fixture.Providers[0].PreviewSmartAttack(4);
        Assert.Equal(BattleAbility.Attack, mug.Ability);
        Assert.Equal(before, JsonSerializer.Serialize(fixture.Host.Capture()));

        saved.Actors[target] = saved.Actors[target] with { PlayerTheftConsumed = true };
        fixture.RestoreQueuedBoundary(saved);
        Assert.False(fixture.Host.GuestMugHasItem(0, 4));
        BattleSmartAttackPreview after = fixture.Providers[0].PreviewSmartAttack(4);
        Assert.Equal(BattleAbility.Magic, after.Ability);
        Assert.Equal(fixture.Spell("Fire"), after.ActionId);
        Assert.False(fixture.Providers[0].SubmitSmartAttack(mug));
    }

    [Fact]
    public void Failed_Mug_preserves_physical_damage_without_credit_or_drop_exclusion()
    {
        using Fixture fixture = new(mug: true, formationId: 420, mugLevel: 1, mugEnemyLevel: 75);
        fixture.Ready(0);
        Ff7BattleSession host = fixture.Host;
        Ff7InventorySlot[] stock = host.Capture().Inventory;
        Assert.Equal((ushort)1, fixture.Providers[0].PlayerAttackTheftLevel);
        Assert.Equal((ushort)75, host.EnemyExtension(4)!.Level);
        Assert.True(host.SubmitGuestAttack(0, 4));
        Assert.Equal(1, fixture.Complete(0, 1));

        Ff7BattleSnapshot settled = host.Capture();
        Assert.False(host.LastHit!.Damage.Missed);
        Assert.True(host.LastHit.Damage.Damage > 0);
        Assert.False(settled.Actors.Single(actor => actor.Actor.Slot == 4).PlayerTheftConsumed);
        Assert.Equal(stock, settled.Inventory);
    }

    [Fact]
    public void Compelled_Attack_does_not_inherit_the_guests_equipped_Mug()
    {
        using Fixture fixture = new(mug: true, formationId: 420);
        fixture.Ready(0);
        Ff7BattleSnapshot compelled = fixture.Host.Capture();
        int sourceIndex = Array.FindIndex(compelled.Actors, actor => actor.Actor.Slot == 0);
        compelled.Actors[sourceIndex] = compelled.Actors[sourceIndex] with { AwaitingTurn = false };
        compelled = compelled with { Queue = Ff7BattleCommandQueue.StageReady(compelled.Queue, 0, (byte)Ff7BattleCommand.Attack, guestAttack: true, compelledAttack: true) };
        fixture.RestoreQueuedBoundary(compelled);
        Assert.Equal(1, fixture.Complete(0, 1));
        Assert.Equal(0, fixture.Host.LastHit!.Source);
        Assert.True(fixture.Host.LastHit.Target >= 4);
        Assert.Equal(compelled.Inventory, fixture.Host.Capture().Inventory);
        Assert.DoesNotContain(fixture.Host.Actors, actor => actor.PlayerTheftConsumed);
    }

    [Fact]
    public void Original_Quake_resolves_current_enemy_group_after_queued_restore_and_spends_one_stock()
    {
        using Fixture fixture = new(additionalSpells: ["Quake"]);
        fixture.Ready(0);
        BattleNativeAction quake = fixture.SpellRecord("Quake");
        Assert.Equal(1, quake.HitCount);
        Assert.Equal(0, quake.TargetFlags!.Value & 0x33);
        CrossoverGuestHostActions guest = fixture.Providers[0];
        Assert.True(guest.UsesLiveOrdinaryMagicTargets(quake.ActionId));
        Ff7BattleCommandOption option = Assert.Single(fixture.Host.Commands(0), command => command.Command == Ff7BattleCommand.Magic && command.Argument == quake.ActionId);
        Assert.False(option.SelectSingle);
        ushort targets = (ushort)(option.ValidTargets & 0x3F0);
        Assert.Equal(0x30, targets);
        int stock = guest.MagicStock(quake.ActionId);
        uint hiddenHp = fixture.Hp(4);
        Assert.True(fixture.Host.Submit(0, Ff7BattleCommand.Magic, quake.ActionId, targets));

        Ff7BattleSnapshot queued = fixture.Host.Capture();
        int hidden = Array.FindIndex(queued.Actors, actor => actor.Actor.Slot == 4);
        Ff7BattleActorState previous = queued.Actors[hidden];
        queued.Actors[hidden] = previous with { Actor = previous.Actor with { Conditions = previous.Actor.Conditions & ~8u } };
        fixture.RestoreQueuedBoundary(queued);
        for (int tick = 0; tick < 200 && fixture.Host.Action is null && fixture.Host.GuestAbilityFailure is null; tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
        }
        Assert.Null(fixture.Host.GuestAbilityFailure);
        Ff7BattleActionState active = Assert.IsType<Ff7BattleActionState>(fixture.Host.Action);
        Assert.True(active.Command.GroupTarget);
        Assert.Equal(0x20, active.Command.TargetMask);
        Ff7BattleGuestCompositeContact contact = Assert.Single(active.GuestComposite!.Contacts);
        Assert.Equal(5, contact.HitDescription.PreparedContact!.Invocation.TargetSlot);
        Assert.Equal(1, fixture.Complete(0, 1));
        Assert.Equal(5, fixture.Host.LastHit!.Target);
        Assert.Equal(hiddenHp, fixture.Hp(4));
        Assert.Equal(stock - 1, fixture.Providers[0].MagicStock(quake.ActionId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ordinary_Quake_retains_Petrified_group_contacts_as_misses_and_spends_one_stock(bool includeLiving)
    {
        const uint petrified = 0x4000;
        using Fixture fixture = new(additionalSpells: ["Quake"]);
        Ff7BattleSnapshot snapshot = fixture.Host.Capture();
        int petrifiedIndex = Array.FindIndex(snapshot.Actors, actor => actor.Actor.Slot == 4);
        Ff7BattleActorState patient = snapshot.Actors[petrifiedIndex];
        snapshot.Actors[petrifiedIndex] = patient with { Actor = patient.Actor with { Statuses = patient.Actor.Statuses | petrified } };
        if (!includeLiving)
        {
            int hiddenIndex = Array.FindIndex(snapshot.Actors, actor => actor.Actor.Slot == 5);
            Ff7BattleActorState hidden = snapshot.Actors[hiddenIndex];
            snapshot.Actors[hiddenIndex] = hidden with { Actor = hidden.Actor with { Conditions = hidden.Actor.Conditions & ~8u } };
        }
        fixture.RestoreQueuedBoundary(snapshot);
        fixture.Ready(0);
        BattleNativeAction quake = fixture.SpellRecord("Quake");
        Assert.Equal(2, quake.AttackType);
        CrossoverGuestHostActions guest = fixture.Providers[0];
        Assert.True(guest.ReadAbility(Ff7BattleCommand.Magic, quake.ActionId)!.IncludesPetrifiedGroupTargets);
        Assert.Null(fixture.Host.GuestAbilityTargetUnsupportedReason(0, Ff7BattleCommand.Magic, quake.ActionId, 4));
        int stock = guest.MagicStock(quake.ActionId);
        ushort targets = includeLiving ? (ushort)0x30 : (ushort)0x10;
        Assert.True(fixture.Host.Submit(0, Ff7BattleCommand.Magic, quake.ActionId, targets));

        for (int tick = 0; tick < 200 && fixture.Host.Action is null && fixture.Host.GuestAbilityFailure is null; tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
        }
        Assert.Null(fixture.Host.GuestAbilityFailure);
        Ff7BattleActionState active = Assert.IsType<Ff7BattleActionState>(fixture.Host.Action);
        Assert.True(active.Command.GroupTarget);
        Ff7BattleGuestCompositeContact[] contacts = active.GuestComposite!.Contacts.ToArray();
        Assert.Equal(includeLiving ? new[] { 4, 5 } : new[] { 4 }, contacts.Select(contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot));
        Ff7BattleGuestPreparedContact stopped = contacts[0].HitDescription.PreparedContact!;
        Assert.True(stopped.Receipt.Damage.Missed);
        Assert.Equal(0, stopped.Receipt.Damage.Damage);
        Assert.Equal(stopped.TargetBefore, stopped.Receipt.Target);
        Assert.Equal(0u, stopped.Receipt.AddedStatuses | stopped.Receipt.RemovedStatuses);
        Assert.Equal(contacts.Length, fixture.Complete(0, 1));
        Assert.Equal(patient.Actor.HitPoints, fixture.Hp(4));
        Assert.Equal(petrified, fixture.Host.Actors.Single(actor => actor.Actor.Slot == 4).Actor.Statuses & petrified);
        Assert.Equal(stock - 1, fixture.Providers[0].MagicStock(quake.ActionId));
        Assert.False(fixture.Host.Actors.Single(actor => actor.Actor.Slot == 0).AwaitingTurn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Original_Soft_and_Esuna_admit_living_Petrify_targets_and_persist_removal(bool useMagic)
    {
        const uint petrified = 0x4000;
        using Fixture fixture = new(additionalItems: ["Soft", "Potion"], additionalSpells: ["Esuna"]);
        Ff7BattleSnapshot snapshot = fixture.Host.Capture();
        int index = Array.FindIndex(snapshot.Actors, actor => actor.Actor.Slot == 1);
        Ff7BattleActorState patient = snapshot.Actors[index];
        snapshot.Actors[index] = patient with { Actor = patient.Actor with { Statuses = patient.Actor.Statuses | petrified } };
        fixture.RestoreQueuedBoundary(snapshot);
        fixture.Ready(0);
        uint hp = fixture.Hp(1);
        ushort potion = fixture.Item("Potion");
        Assert.False(fixture.Host.SubmitGuestItem(0, 1, potion));
        Assert.False(fixture.Host.SubmitGuestMagic(0, 1, fixture.Spell("Cure")));

        if (useMagic)
        {
            ushort esuna = fixture.Spell("Esuna");
            int stock = fixture.Providers[0].MagicStock(esuna);
            fixture.Cast(0, "Esuna", 2);
            Assert.Equal(stock - 1, fixture.Providers[0].MagicStock(esuna));
        }
        else
        {
            ushort soft = fixture.Item("Soft");
            int stock = fixture.Providers[0].ItemStock(soft);
            fixture.UseItem(0, "Soft", 1, restoreQueued: true);
            Assert.Equal(stock - 1, fixture.Providers[0].ItemStock(soft));
        }
        Assert.Equal(hp, fixture.Hp(1));
        fixture.RestoreQueuedBoundary();
        Assert.Equal(0, fixture.Host.GetGuestOriginSavedStatuses(1) & 4);

        snapshot = fixture.Host.Capture();
        patient = snapshot.Actors[index];
        snapshot.Actors[index] = patient with { Actor = patient.Actor with { Statuses = patient.Actor.Statuses | 1, HitPoints = 0 } };
        fixture.RestoreQueuedBoundary(snapshot);
        fixture.Ready(0);
        Assert.False(fixture.Host.SubmitGuestMagic(0, 1, fixture.Spell("Esuna")));
        Assert.False(fixture.Host.SubmitGuestItem(0, 1, fixture.Item("Soft")));
    }

    [Theory]
    [InlineData("Double", 0x20000, 2)]
    [InlineData("Triple", 0x40000, 3)]
    public void Original_status_on_a_second_guest_enables_selected_magic_targets_in_one_turn(string name, uint status, int count)
    {
        using Fixture fixture = new();
        Assert.Null(fixture.Host.GuestAbilityTargetUnsupportedReason(0, Ff7BattleCommand.Magic, fixture.Spell(name), 4));
        fixture.Cast(0, name, 2);
        Assert.Equal(status, fixture.Host.GetGuestOriginBattleStatuses(1) & 0x60000);
        Ff7BattleSnapshot roundtrip = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(fixture.Host.Capture()))!;
        Assert.Equal(status, Assert.Single(roundtrip.GuestOriginStatuses!, entry => entry.HostSlot == 1).BattleStatuses & 0x60000);
        ushort cure = fixture.Spell("Cure");
        Assert.Equal(new[] { 1, count }, fixture.Providers[1].MagicCastCounts(cure));
        int before = fixture.Stock(cure);
        ushort[] targets = Enumerable.Range(0, count).Select(index => (ushort)(1 << (index % 2))).ToArray();
        fixture.Ready(1);
        Assert.True(fixture.Host.SubmitGuestMagicSequence(1, cure, targets));
        int contacts = fixture.Complete(1, count, inspectPrepared: hit => fixture.AssertPreparedDamage(1, hit, count == 3 ? 75 : 100, healing: true));
        Assert.Equal(count, contacts);
        Assert.Equal(before - count, fixture.Stock(cure));
        Assert.Empty(fixture.Host.Capture().GuestMagicSequences);
        Assert.Equal(status, fixture.Host.GetGuestOriginBattleStatuses(1) & 0x60000);
        Assert.Equal(new[] { 1 }, fixture.Providers[0].MagicCastCounts(cure));
    }

    [Fact]
    public void Drain_uses_the_host_damage_receipt_to_heal_the_caster_once()
    {
        using Fixture fixture = new();
        ushort spell = fixture.Spell("Drain");
        uint sourceBefore = fixture.Hp(0);
        uint targetBefore = fixture.Hp(1);
        int stockBefore = fixture.Stock(spell);
        Assert.Null(fixture.Host.GuestAbilityTargetUnsupportedReason(0, Ff7BattleCommand.Magic, spell, 4));
        fixture.Cast(0, "Drain", 2);
        Assert.True(fixture.Hp(0) > sourceBefore);
        Assert.True(fixture.Hp(1) < targetBefore);
        Assert.Equal(targetBefore - fixture.Hp(1), fixture.Hp(0) - sourceBefore);
        Assert.Equal(stockBefore - 1, fixture.Stock(spell));
    }

    [Fact]
    public void Rejected_repeat_selection_preserves_the_queue_stock_and_random_state()
    {
        using Fixture fixture = new();
        ushort spell = fixture.Spell("Cure");
        fixture.Ready(0);
        string before = JsonSerializer.Serialize(fixture.Host.Capture());
        Assert.False(fixture.Host.SubmitGuestMagicSequence(0, spell, [1, 2]));
        Assert.Equal(before, JsonSerializer.Serialize(fixture.Host.Capture()));
        Assert.Equal(8, fixture.Stock(spell));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Economical_triple_keeps_its_paid_selection_after_spending_the_last_use(bool infiniteMagic)
    {
        using Fixture fixture = new(0x40, 1, infiniteMagic: infiniteMagic);
        fixture.Cast(0, "Triple", 2);
        fixture.Ready(1);
        ushort cure = fixture.Spell("Cure");
        Assert.Equal(new[] { 1, 3 }, fixture.Providers[1].MagicCastCounts(cure));
        Assert.True(fixture.Host.SubmitGuestMagicSequence(1, cure, [1, 2, 1]));
        Assert.Equal(3, fixture.Complete(1, 3, restoreQueuedBoundary: true));
        Assert.Equal(infiniteMagic ? 1 : 0, fixture.Stock(cure));
        Assert.Equal(0, fixture.Providers[1].MagicStock(cure));
        Assert.Equal(1, fixture.Providers[1].Capture().CommittedSpells!.Value.Count(cost => cost.Spell == cure));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Triple_with_two_for_one_can_select_two_casts_with_one_remaining_use(bool infiniteMagic)
    {
        using Fixture fixture = new(0x20, 1, infiniteMagic: infiniteMagic);
        fixture.Cast(0, "Triple", 2);
        fixture.Ready(1);
        ushort cure = fixture.Spell("Cure");
        Assert.Equal(new[] { 1, 2 }, fixture.Providers[1].MagicCastCounts(cure));
        Assert.Equal(2, fixture.Providers[1].MagicCastCost(cure, 3));
        string before = JsonSerializer.Serialize(fixture.Host.Capture());
        Assert.False(fixture.Host.SubmitGuestMagicSequence(1, cure, [1, 2, 1]));
        Assert.Equal(before, JsonSerializer.Serialize(fixture.Host.Capture()));
        Assert.Equal(1, fixture.Stock(cure));
        Assert.Equal(1, fixture.Providers[1].MagicCastCost(cure, 2));
        Assert.True(fixture.Host.SubmitGuestMagicSequence(1, cure, [1, 2]));
        Assert.Equal(2, fixture.Complete(1, 2, inspectPrepared: hit => fixture.AssertPreparedDamage(1, hit, 75, healing: true)));
        Assert.Equal(infiniteMagic ? 1 : 0, fixture.Stock(cure));
        Assert.Equal(0, fixture.Providers[1].MagicStock(cure));
    }

    [Fact]
    public void Triple_with_two_for_one_charges_again_only_when_the_third_cast_starts()
    {
        using Fixture fixture = new(0x20, 2);
        fixture.Cast(0, "Triple", 2);
        fixture.Ready(1);
        ushort cure = fixture.Spell("Cure");
        List<int> remaining = [];
        Assert.True(fixture.Host.SubmitGuestMagic(1, 0, cure));
        Assert.Equal(2, fixture.Stock(cure));
        Assert.Equal(3, fixture.Complete(1, 3, restoreQueuedBoundary: true, inspectPrepared: _ => remaining.Add(fixture.Stock(cure))));
        Assert.Equal(new[] { 1, 1, 0 }, remaining);
        Assert.Equal(2, fixture.Providers[1].Capture().CommittedSpells!.Value.Count(cost => cost.Spell == cure));
    }

    [Fact]
    public void Original_Double_on_a_clean_guest_uses_two_casts_and_its_own_economical_passive()
    {
        using Fixture fixture = new(0x20, 1);
        fixture.Cast(0, "Double", 2);
        fixture.Ready(1);
        ushort cure = fixture.Spell("Cure");
        Assert.Equal(0x20000u, fixture.Host.GetOriginBattleStatuses(1) & Ff7GuestBattleStatuses.OriginMulticast);
        Assert.Equal(new[] { 1, 2 }, fixture.Providers[1].MagicCastCounts(cure));
        Assert.Equal(1, fixture.Providers[1].MagicCastCost(cure, 2));
        Assert.True(fixture.Host.SubmitGuestMagicSequence(1, cure, [1, 2]));
        Assert.Equal(2, fixture.Complete(1, 2, restoreQueuedBoundary: true));
        Assert.Equal(0, fixture.Stock(cure));
        Assert.Equal(1, fixture.Providers[1].Capture().CommittedSpells!.Value.Count(cost => cost.Spell == cure));
    }

    [Fact]
    public void Friendship_uses_the_reserved_origin_item_to_damage_one_host_enemy()
    {
        using Fixture fixture = new(additionalItems: ["Friendship"], guardianName: "Cerberus");
        ushort item = fixture.Item("Friendship");
        uint otherEnemyHp = fixture.Hp(5);
        Assert.True(fixture.Hp(4) > 1);
        fixture.UseItem(0, "Friendship", 4, restoreQueued: true);
        Assert.Equal(1u, fixture.Hp(4));
        Assert.Equal(otherEnemyHp, fixture.Hp(5));
        Assert.Equal(7, fixture.Providers[0].ItemStock(item));
        Assert.Single(fixture.Providers[0].Capture().Items!.Ledger, debit => debit.Selection.ItemId == item && !debit.Refunded);
        Assert.Null(fixture.Providers[0].LastPresentationOmission);
    }

    [Theory]
    [InlineData("Mega-Potion", false)]
    [InlineData("Megalixir", true)]
    public void Original_group_item_recovers_each_living_party_actor_with_one_origin_debit(string name, bool autoPlay)
    {
        using Fixture fixture = new(cureStock: 0, additionalItems: [name]);
        fixture.IsolateReadyPlayer(0, preserveProviders: true);
        ushort item = fixture.Item(name);
        IReadOnlyList<Ff7BattleCommandOption> options = autoPlay ? fixture.Host.AutoPlayCommands(0) : fixture.Host.Commands(0);
        Ff7BattleCommandOption option = Assert.Single(options, option => option.Command == Ff7BattleCommand.Item && option.Argument == item);
        Assert.Null(option.UnsupportedReason);
        Assert.False(option.SelectSingle);
        ushort targets = autoPlay ? ReadAutoPlayTargets() : (ushort)(option.ValidTargets & 7);
        Assert.Equal((ushort)3, targets);
        uint first = fixture.Hp(0);
        uint second = fixture.Hp(1);
        int stock = fixture.Providers[0].ItemStock(item);
        Assert.True(fixture.Host.Submit(0, option.Command, item, targets));
        Assert.Equal(stock - 1, fixture.Providers[0].ItemStock(item));
        fixture.RestoreQueuedBoundary();
        Assert.Equal(2, fixture.Complete(0, 1));
        Assert.True(fixture.Hp(0) > first);
        Assert.True(fixture.Hp(1) > second);
        CrossoverGuestItemDebit debit = Assert.Single(fixture.Providers[0].Capture().Items!.Ledger);
        Assert.Equal(item, debit.Selection.ItemId);
        Assert.False(debit.Refunded);
        Assert.Equal(stock - 1, fixture.Providers[0].ItemStock(item));

        ushort ReadAutoPlayTargets()
        {
            var choice = Ff7Scene.ReadAutoPlayBattleTurn(fixture.Host, 0).Choice;
            Assert.NotNull(choice);
            Assert.Equal(item, choice.Value.Command.Argument);
            Assert.Equal(Ff7BattleCommand.Item, choice.Value.Command.Command);
            return Ff7Scene.AutoPlayBattleTargetMask(choice.Value.Command, choice.Value.TargetSlot);
        }
    }

    [Theory]
    [InlineData("Double", 2, 0u, 2)]
    [InlineData("Triple", 3, 0x40u, 1)]
    public void Repeated_Scan_publishes_all_selected_enemies_and_preserves_its_economical_charge(string multicast, int casts, uint economical, int cost)
    {
        using Fixture fixture = new(economical, additionalSpells: ["Scan"], formationId: 420, scanStock: cost);
        fixture.Cast(0, multicast, 2);
        fixture.Ready(1);
        ushort scan = fixture.Spell("Scan");
        int stock = fixture.Stock(scan);
        Ff7BattleCommandOption option = Assert.Single(fixture.Host.Commands(1), choice => choice.Command == Ff7BattleCommand.Magic && choice.Argument == scan);
        int[] enemies = fixture.Host.Actors.Where(actor => (option.ValidTargets & (1 << actor.Actor.Slot)) != 0).Select(actor => actor.Actor.Slot).ToArray();
        Assert.True(enemies.Length >= 2, $"Formation must have multiple Scan targets (found {string.Join(",", enemies)}).");
        int[] targets = Enumerable.Range(0, casts).Select(index => enemies[index % enemies.Length]).ToArray();
        string details = $"Scan {scan}, stock {stock}, target {string.Join(",", targets)}, mode {fixture.Host.GetGuestOriginBattleStatuses(1):X8}, option {option}.";
        Assert.Null(option.UnsupportedReason);
        Assert.True(fixture.Host.SubmitGuestMagicSequence(1, scan, targets.Select(slot => (ushort)(1 << slot)).ToArray()), details);
        HashSet<long> opened = [];
        List<int> viewers = [];
        bool restored = false;
        for (int tick = 0; tick < 3600 && (viewers.Count < casts || fixture.Host.Action is not null); tick++)
        {
            CrossoverGuestHostActions guest = fixture.Providers[1];
            if (guest.VisibleScan is { } visible && opened.Add(visible.Tick))
            {
                viewers.Add(visible.Slot);
                Assert.Equal(viewers, fixture.ScannedTargets);
                guest.PublishScanInput(0x40);
            }
            fixture.Host.Advance(waitForCommand: true);
            Assert.Null(fixture.Host.GuestAbilityFailure);
            if (!restored && viewers.Count == 1 && fixture.Host.Action is null)
            {
                Assert.Single(fixture.Host.Capture().GuestMagicSequences);
                Assert.Equal(stock - 1, fixture.Stock(scan));
                fixture.RestoreQueuedBoundary();
                restored = true;
            }
        }
        Assert.True(restored);
        Assert.False(fixture.Providers[1].ScanOwnsPresentation);
        Assert.Equal(targets, viewers);
        Assert.Equal(targets, fixture.ScannedTargets);
        Assert.Equal(stock - cost, fixture.Stock(scan));
        Assert.Equal(cost, fixture.Providers[1].Capture().CommittedSpells!.Value.Count(entry => entry.Spell == scan));
        Assert.Empty(fixture.Host.Capture().GuestMagicSequences);
    }

    [Theory]
    [InlineData(25)]
    [InlineData(26)]
    [InlineData(27)]
    [InlineData(28)]
    public void Equipped_ordinary_command_runs_its_original_contact_and_pays_any_source_cost(byte command)
    {
        using Fixture fixture = new(additionalCommands: [command]);
        fixture.IsolateReadyPlayer(0);
        if (command is 25 or 27)
        {
            Ff7BattleSnapshot state = fixture.Host.Capture();
            int ally = Array.FindIndex(state.Actors, actor => actor.Actor.Slot == 1);
            Ff7BattleActorState previous = state.Actors[ally];
            uint statuses = command == 27 ? Ff7NativeBattleActionResolver.Death : Ff7NativeBattleActionResolver.Poison;
            state.Actors[ally] = previous with { Actor = previous.Actor with { Statuses = statuses, HitPoints = command == 27 ? 0u : previous.Actor.HitPoints }, Timers = Ff7NativeBattleStatusClock.Apply(previous.Timers, previous.Actor.Statuses, statuses) };
            fixture.RestoreQueuedBoundary(state);
        }
        Ff7BattleCommandOption option = Assert.Single(fixture.Host.Commands(0), option => option.Command == Ff7BattleCommand.Magic && option.Argument >> 8 == command);
        Assert.Null(option.UnsupportedReason);
        int target = command == 28 ? fixture.Host.Actors.First(actor => actor.Actor.Slot >= 4).Actor.Slot : 1;
        uint targetBefore = fixture.Hp(target);
        uint sourceBefore = fixture.Hp(0);
        uint cost = fixture.Host.Actors.Single(actor => actor.Actor.Slot == 0).Actor.MaxHitPoints / 10;
        Assert.True(fixture.Host.Submit(0, Ff7BattleCommand.Magic, option.Argument, (ushort)(1 << target)));
        Assert.True(fixture.Complete(0, 1) >= 1);
        Ff7BattleAiActor actual = fixture.Host.Actors.Single(actor => actor.Actor.Slot == target).Actor;
        if (command == 28)
        {
            Assert.True(actual.HitPoints < targetBefore);
            Assert.Equal(sourceBefore - cost, fixture.Hp(0));
        }
        else if (command == 25)
        {
            Assert.Equal(targetBefore, actual.HitPoints);
            Assert.Equal(0u, actual.Statuses & Ff7NativeBattleActionResolver.Poison);
        }
        else
        {
            Assert.Equal(actual.MaxHitPoints, actual.HitPoints);
            Assert.Equal(0u, actual.Statuses & Ff7NativeBattleActionResolver.Death);
        }
    }

    [Fact]
    public void Equipped_Level_Up_rebinds_scaled_host_enemy_stats_draw_and_missing_HP_after_a_fork()
    {
        using Fixture fixture = new(additionalCommands: [34], mug: true, mugEnemyLevel: 20, formationId: 420);
        fixture.IsolateReadyPlayer(0);
        const int target = 4;
        Ff7ResolvedEnemyExtension previous = fixture.Host.EnemyExtension(target)!;
        Assert.Equal(20, previous.Level);
        Ff7BattleSnapshot snapshot = fixture.Host.Capture();
        int index = Array.FindIndex(snapshot.Actors, candidate => candidate.Actor.Slot == target);
        Ff7BattleActorState damaged = snapshot.Actors[index];
        snapshot.Actors[index] = damaged with { Actor = damaged.Actor with { HitPoints = damaged.Actor.MaxHitPoints - 5 } };
        fixture.RestoreQueuedBoundary(snapshot);
        Ff7BattleCommandOption option = Assert.Single(fixture.Host.Commands(0), option => option.Command == Ff7BattleCommand.Magic && option.Argument >> 8 == 34);
        Assert.True(fixture.Host.Submit(0, Ff7BattleCommand.Magic, option.Argument, 1 << target));
        fixture.RestoreQueuedBoundary();
        Assert.Equal(1, fixture.Complete(0, 1));
        Ff7ResolvedEnemyExtension projected = fixture.Host.EnemyExtension(target)!;
        Assert.Equal(40, projected.Level);
        Assert.True(projected.Hp > previous.Hp);
        Assert.True(projected.Attack > previous.Attack);
        Assert.NotEqual(previous.DrawSlots.Select(draw => draw.MagicId).ToArray(), projected.DrawSlots.Select(draw => draw.MagicId).ToArray());
        Assert.Equal(projected.Hp - 5, fixture.Hp(target));
        fixture.RestoreQueuedBoundary();
        Assert.Equal(projected.Level, fixture.Host.EnemyExtension(target)!.Level);
        Assert.Equal(projected.Hp - 5, fixture.Hp(target));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Attack_and_Mug_publish_the_owned_Zombie_junction_on_real_weapon_contact(bool mug)
    {
        using Fixture fixture = new(mug: mug, formationId: 420, zombieJunction: true, gunbladeMode: BattleGunbladeMode.Automatic);
        fixture.IsolateReadyPlayer(0);
        Ff7BattleSnapshot state = fixture.Host.Capture();
        int slot = Array.FindIndex(state.Actors, actor => actor.Actor.Slot == 4);
        Ff7BattleActorState previous = state.Actors[slot];
        state.Actors[slot] = previous with { Actor = previous.Actor with { HitPoints = 30_000, MaxHitPoints = 30_000, Defense = 0 } };
        fixture.RestoreQueuedBoundary(state);
        Assert.True(fixture.Host.SubmitGuestAttack(0, 4));
        Assert.Equal(1, fixture.Complete(0, 1));
        Assert.True(fixture.Hp(4) < 30_000);
        Assert.True(Ff7OriginSavedStatusRules.IsZombie(fixture.Host.GetOriginSavedStatuses(4)));
    }

    [Fact]
    public void Smart_Attack_uses_the_automatic_weapon_trigger_until_the_guest_is_blinded()
    {
        using Fixture fixture = new(gunbladeMode: BattleGunbladeMode.Automatic);
        fixture.IsolateReadyPlayer(0);
        Ff7BattleSnapshot state = fixture.Host.Capture();
        int enemy = Array.FindIndex(state.Actors, actor => actor.Actor.Slot == 4);
        Ff7BattleActorState previous = state.Actors[enemy];
        state.Actors[enemy] = previous with { Actor = previous.Actor with { HitPoints = 30_000, MaxHitPoints = 30_000, Defense = 0 } };
        fixture.RestoreQueuedBoundary(state);
        BattleSmartAttackPreview automatic = fixture.Providers[0].PreviewSmartAttack(4, forcePhysical: true);
        int player = Array.FindIndex(state.Actors, actor => actor.Actor.Slot == 0);
        Ff7BattleActorState unblinded = state.Actors[player];
        state.Actors[player] = unblinded with { Actor = unblinded.Actor with { Statuses = unblinded.Actor.Statuses | Ff7NativeBattleActionResolver.Darkness } };
        fixture.RestoreQueuedBoundary(state);
        BattleSmartAttackPreview blind = fixture.Providers[0].PreviewSmartAttack(4, forcePhysical: true);
        Assert.True(automatic.ExpectedDamage > blind.ExpectedDamage);
        Assert.NotEqual(automatic.Revision, blind.Revision);
        Assert.True(fixture.Providers[0].SubmitSmartAttack(blind));
        Assert.Equal(1, fixture.Complete(0, 1));
        Assert.False(fixture.Host.LastHit!.Damage.Missed);
        Assert.InRange(fixture.Host.LastHit.Damage.Damage, (int)blind.ExpectedDamage - 100, (int)blind.ExpectedDamage + 100);
    }

    [Fact]
    public void Original_Counter_and_Auto_Potion_react_once_in_order_without_replacing_the_guests_turn()
    {
        using Fixture fixture = new(additionalItems: ["Potion"], reactionPassives: [4, 0x40000], gunbladeMode: BattleGunbladeMode.Automatic);
        ushort potion = fixture.Item("Potion");
        int stock = fixture.Providers[0].ItemStock(potion);
        Ff7BattleSnapshot opening = fixture.Host.Capture();
        int received = Array.FindIndex(opening.Actors, actor => actor.Actor.Slot == 0);
        int enemy = Array.FindIndex(opening.Actors, actor => actor.Actor.Slot == 4);
        Ff7BattleActorState guest = opening.Actors[received];
        Ff7BattleActorState source = opening.Actors[enemy];
        opening.Actors[received] = guest with { Actor = guest.Actor with { HitPoints = 600 }, Gauge = 1234, AwaitingTurn = false };
        opening.Actors[enemy] = source with { Actor = source.Actor with { Statuses = 0, Strength = 30 }, Timers = Ff7NativeBattleStatusClock.Apply(source.Timers, source.Actor.Statuses, 0), Gauge = 0, AwaitingTurn = false };
        SceneBattleAttack machineGun = fixture.Host.Data.Attacks.Single(attack => attack.Id == 0x110);
        Ff7BattleQueuedCommand attack = new(2, 4, 0x20, checked((ushort)machineGun.Slot), 1, machineGun.Id);
        opening = opening with { Queue = Ff7BattleCommandQueue.Enqueue(opening.Queue, attack) };
        Ff7BattleQueuedCommand[] reactions = [];
        for (byte seed = 0; seed < 16 && reactions.Length == 0; seed++)
        {
            opening.Random.Indices[opening.Random.Stream] = seed;
            fixture.RestoreQueuedBoundary(opening);
            for (int tick = 0; tick < 600 && reactions.Length == 0; tick++)
            {
                fixture.Host.Advance(waitForCommand: true);
                reactions = fixture.Host.Capture().Queue.Slots.OfType<Ff7BattleQueueEntry>().Where(entry => entry.Command.GuestReaction is not null).OrderBy(entry => entry.Sequence).Select(entry => entry.Command).ToArray();
                if (fixture.Host.LastHit is { Source: 4, Damage.Missed: true })
                {
                    break;
                }
            }
        }
        Assert.Collection(reactions,
            counter => Assert.True(counter is { GuestReaction: Ff7BattleGuestReaction.Counter, TargetMask: 16 }),
            automatic => Assert.True(automatic is { GuestReaction: Ff7BattleGuestReaction.AutoPotion, TargetMask: 1 } && automatic.Argument == potion));
        Assert.Equal(stock - 1, fixture.Providers[0].ItemStock(potion));
        Ff7BattleSnapshot pending = fixture.Host.Capture();
        Assert.Equal((ushort)16, pending.Actors[received].Actor.LastPhysicalAttackerMask);
        uint injured = fixture.Hp(0);
        uint enemyHp = fixture.Hp(4);
        ushort gauge = pending.Actors[received].Gauge;
        fixture.RestoreQueuedBoundary();
        for (int tick = 0; tick < 1200 && (fixture.Hp(0) == injured || fixture.Hp(4) == enemyHp || fixture.Providers[0].Invocation is not null); tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
            Assert.Null(fixture.Host.GuestAbilityFailure);
        }
        Assert.True(fixture.Hp(4) < enemyHp);
        Assert.True(fixture.Hp(0) > injured);
        Assert.True(fixture.Host.Capture().Actors[received].Gauge >= gauge);
        CrossoverGuestItemDebit debit = Assert.Single(fixture.Providers[0].Capture().Items!.Ledger);
        Assert.True(debit.Selection.AutoPotion);
        Assert.False(debit.Refunded);
        Assert.Equal(stock - 1, fixture.Providers[0].ItemStock(potion));
    }

    [Theory]
    [InlineData(0, false, 100, false, false)]
    [InlineData(0, true, 200, false, false)]
    [InlineData(1, true, 500, true, false)]
    [InlineData(2, false, 9999, true, false)]
    [InlineData(5, false, 9999, true, false)]
    [InlineData(3, false, 0, false, false)]
    [InlineData(6, false, 0, false, false)]
    [InlineData(0, false, 100, false, true)]
    public void Guest_Auto_Potion_selects_its_origin_item_or_a_single_target_host_counterpart(int hostItem, bool originPotion, uint healing, bool highDeficit, bool knockedOutBeforeDispatch)
    {
        using Fixture fixture = new(guestCount: 1, additionalItems: originPotion ? ["Potion"] : [], reactionPassives: [0x40000], hostInventory: [new(hostItem, 2, 17)], reactionLevel: highDeficit ? 60 : null);
        Ff7BattleSnapshot opening = fixture.Host.Capture();
        int guest = Array.FindIndex(opening.Actors, actor => actor.Actor.Slot == 0);
        Ff7BattleActorState previous = opening.Actors[guest];
        opening.Actors[guest] = previous with { Actor = previous.Actor with { HitPoints = 600 }, Gauge = 1234 };
        int enemy = Array.FindIndex(opening.Actors, actor => actor.Actor.Slot == 4);
        Ff7BattleActorState attacker = opening.Actors[enemy];
        opening.Actors[enemy] = attacker with { Actor = attacker.Actor with { Statuses = 0, Strength = 30 }, Timers = Ff7NativeBattleStatusClock.Apply(attacker.Timers, attacker.Actor.Statuses, 0) };
        SceneBattleAttack machineGun = fixture.Host.Data.Attacks.Single(attack => attack.Id == 0x110);
        opening = opening with { Queue = Ff7BattleCommandQueue.Enqueue(opening.Queue, new(2, 4, 0x20, checked((ushort)machineGun.Slot), 1, machineGun.Id)) };
        bool damaged = false;
        for (byte seed = 0; seed < 16 && !damaged; seed++)
        {
            opening.Random.Indices[opening.Random.Stream] = seed;
            fixture.RestoreQueuedBoundary(opening);
            for (int tick = 0; tick < 600 && fixture.Host.LastHit?.Source != 4; tick++)
            {
                fixture.Host.Advance(waitForCommand: true);
            }
            damaged = fixture.Host.LastHit is { Source: 4, Damage.Damage: > 0 };
        }
        Assert.True(damaged);
        uint injured = fixture.Hp(0);
        ushort gauge = fixture.Host.Capture().Actors[guest].Gauge;
        Ff7BattleQueuedCommand[] reactions = fixture.Host.Capture().Queue.Slots.OfType<Ff7BattleQueueEntry>().Select(entry => entry.Command).Where(command => command.GuestReaction == Ff7BattleGuestReaction.AutoPotion).ToArray();
        if (healing == 0)
        {
            Assert.Empty(reactions);
            Assert.Equal(2, Assert.Single(fixture.Host.Capture().Inventory).Quantity);
            return;
        }
        Ff7BattleQueuedCommand potion = Assert.Single(reactions);
        bool usesOrigin = originPotion && hostItem == 0;
        Assert.Equal(usesOrigin ? null : 17, potion.HostAutoPotionInventorySlot);
        Assert.Equal(usesOrigin ? fixture.Item("Potion") : (ushort)hostItem, potion.Argument);
        fixture.RestoreQueuedBoundary();
        if (knockedOutBeforeDispatch)
        {
            Ff7BattleSnapshot cancelled = fixture.Host.Capture();
            Ff7BattleActorState current = cancelled.Actors[guest];
            cancelled.Actors[guest] = current with { Actor = current.Actor with { HitPoints = 0, Statuses = Ff7NativeBattleActionResolver.Death }, Timers = Ff7NativeBattleStatusClock.Apply(current.Timers, current.Actor.Statuses, Ff7NativeBattleActionResolver.Death) };
            fixture.RestoreQueuedBoundary(cancelled);
            for (int tick = 0; tick < 800 && fixture.Host.Capture().Queue.Slots.Any(entry => entry?.Command.HostAutoPotionInventorySlot == 17); tick++)
            {
                fixture.Host.Advance(waitForCommand: true);
            }
            Assert.DoesNotContain(fixture.Host.Capture().Queue.Slots, entry => entry?.Command.HostAutoPotionInventorySlot == 17);
            Assert.Equal(2, Assert.Single(fixture.Host.Capture().Inventory).Quantity);
            return;
        }
        for (int tick = 0; tick < 1200 && (fixture.Hp(0) == injured || fixture.Host.Action is not null); tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
            Assert.Null(fixture.Host.GuestAbilityFailure);
        }
        Assert.Equal(Math.Min(previous.Actor.MaxHitPoints, injured + healing), fixture.Hp(0));
        Assert.Equal(gauge, fixture.Host.Capture().Actors[guest].Gauge);
        Assert.Equal(new Ff7InventorySlot(hostItem, usesOrigin ? 2 : 1, 17), Assert.Single(fixture.Host.Capture().Inventory));
        Ff7BattleAiActor actor = fixture.Host.Actors[guest].Actor;
        Assert.Equal(0, actor.MagicPoints);
    }

    [Fact]
    public void Original_Ifrit_dispatch_publishes_the_host_summon_command_and_configured_origin_cap()
    {
        const int cap = 80;
        using Fixture fixture = new(guardianName: "Ifrit", guardianDamageLimits: new(cap, ImmutableDictionary<int, int>.Empty));
        fixture.IsolateReadyPlayer(0, preserveProviders: true);
        ushort ability = fixture.Guardian("Ifrit");
        Assert.Equal((ushort)0xFE42, ability);
        Ff7BattleCommandOption option = Assert.Single(fixture.Host.Commands(0), choice => choice.Command == Ff7BattleCommand.Magic && choice.Argument == ability);
        Assert.Null(option.UnsupportedReason);
        ushort targets = (ushort)(option.ValidTargets & 0x3F0);
        Assert.NotEqual(0, targets);
        Assert.Equal(cap, fixture.Providers[0].DescribeMagic(ability).Attack.GuestHitPointDamageLimit);
        Assert.True(fixture.Host.Submit(0, Ff7BattleCommand.Magic, ability, targets));
        for (int tick = 0; tick < 18000; tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
            Assert.Null(fixture.Host.GuestAbilityFailure);
            if (fixture.Host.LastHit is { Source: 0, AttackId: 0xFE42 } hit)
            {
                Assert.Equal(cap, hit.Damage.Damage);
                Assert.Equal((byte)3, fixture.Host.Capture().AiGlobalMemory![0]);
                return;
            }
        }
        Assert.Fail("Original Ifrit did not publish its host summon contact.");
    }

    [Fact]
    public void Two_guests_share_one_automatic_guardian_without_consuming_the_other_guests_readiness()
    {
        using Fixture fixture = new(guardianName: "Ifrit");
        Ff7BattleSession host = fixture.Host;
        for (int tick = 0; tick < 1000 && host.IntroActive; tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.False(host.IntroActive);
        foreach (CrossoverGuestHostActions provider in fixture.Providers)
        {
            provider.BindLimitProcessOwners(null, 8);
        }
        host.BindGuestAutomaticSupport(fixture.Providers[0]);
        Ff7BattleSnapshot opening = host.Capture();
        opening = opening with
        {
            GuestAutomaticSupport = new(false, 0, false),
            Actors = opening.Actors.Select(actor => actor.Actor.Slot < 3 ? actor with { Gauge = ushort.MaxValue, AwaitingTurn = true } : actor).ToArray()
        };
        typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, opening);
        Ff7BattleRng random = (Ff7BattleRng)typeof(Ff7BattleSession).GetField("random", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
        Ff7BattleRngState original = random.Capture();
        Ff7BattleRngState selected = Enumerable.Range(0, 256).Select(seed => original with { Indices = Enumerable.Repeat(checked((byte)seed), 8).ToArray() }).First(candidate =>
        {
            random.Restore(candidate);
            return random.NextByte() <= 8 && random.NextByte() / 64 == 1;
        });
        random.Restore(selected);
        bool dispatched = false;
        for (int tick = 0; tick < 6000 && (!dispatched || host.IsGuestAutomaticSummonOccupied); tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            dispatched |= host.Action?.Command is { ActorSlot: 0, GuestAbility: 0xF508 };
            Assert.Null(fixture.Providers[1].Invocation);
        }
        Assert.True(dispatched);
        Assert.True(host.Capture().GuestAutomaticSupport!.GilgameshUsed);
        Assert.All(host.Actors.Where(actor => actor.Actor.Slot < 3), actor =>
        {
            Assert.Equal(ushort.MaxValue, actor.Gauge);
            Assert.True(actor.AwaitingTurn);
        });
    }

    [Fact]
    public void Equipped_MiniMog_debits_the_source_wallet_on_admission_and_heals_the_junctioned_GF_at_contact()
    {
        using Fixture fixture = new(additionalCommands: [38], guardianName: "Ifrit", miniMog: true);
        fixture.IsolateReadyPlayer(0);
        const int guardian = 2;
        uint before = fixture.OriginGil!.Gil;
        ushort original = fixture.OriginGuardianHp(guardian);
        Ff7BattleCommandOption option = Assert.Single(fixture.Host.Commands(0), choice => choice.Command == Ff7BattleCommand.Magic && choice.Argument == 0x26FF);
        Assert.Null(option.UnsupportedReason);
        ushort targets = (ushort)(option.ValidTargets & 7);
        Assert.True(fixture.Host.Submit(0, Ff7BattleCommand.Magic, option.Argument, targets));
        Assert.Equal(before, fixture.OriginGil!.Gil);
        fixture.RestoreQueuedBoundary();
        for (int tick = 0; tick < 450 && fixture.Host.Action is null; tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
        }
        Ff7BattleActionState active = Assert.IsType<Ff7BattleActionState>(fixture.Host.Action);
        Assert.Equal(option.Argument, active.Command.GuestAbility);
        uint cost = NativeBattleMiniMogRules.GilCost(fixture.OriginPartyLevels());
        Assert.Equal(before - cost, fixture.OriginGil!.Gil);
        Assert.Equal(original, fixture.OriginGuardianHp(guardian));
        for (int tick = 0; tick < 1400 && fixture.Host.Action is not null; tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
            Assert.Null(fixture.Host.GuestAbilityFailure);
        }
        Assert.Null(fixture.Host.Action);
        Assert.Equal(before - cost, fixture.OriginGil!.Gil);
        Assert.Equal((uint)7777, fixture.OriginGil.PastGil);
        Assert.Equal(NativeBattleMiniMogRules.RecoverGuardian(original, fixture.OriginGuardianMaximum(guardian), 10), fixture.OriginGuardianHp(guardian));
        fixture.RestoreQueuedBoundary();
        Assert.Equal(before - cost, fixture.OriginGil!.Gil);
        Assert.True(fixture.OriginGuardianHp(guardian) > original);
    }

    internal sealed class Fixture : IDisposable
    {
        private readonly GameAssets game;
        private readonly BattleAssets assets;
        private readonly Ff7Session original;
        private readonly LgpArchive archive;
        private readonly LgpArchive magic;
        private CrossoverGuestEncounter encounter;
        private readonly NativeCharacterVitals source;
        private readonly CrossoverBattleRoster roster;
        private readonly Func<Ff7BattleSnapshot, Ff7BattleSession> restoreHost;
        private readonly Ff7BattleRenderer renderer;
        private readonly Action? beforeArenaCapture;
        private readonly GameplaySaveEconomy? economy;
        private readonly BattleGunbladeMode gunbladeMode;
        private readonly CrossoverGuardianDamageLimits? guardianDamageLimits;
        private readonly NativePocketStationState? pocketStation;
        public NativeBattleGil? OriginGil => encounter.CurrentGil;
        public IEnumerable<int> OriginPartyLevels() => roster.Guests.Select(guest => CrossoverFf8BattleKit.Read(encounter.Working, assets, guest.Combat.NativeId).Level);
        public ushort OriginGuardianHp(int id) => encounter.GuardianProgress.GuardianHp(encounter.Working, id);
        public ushort OriginGuardianMaximum(int id) => encounter.Working.Definitions.GuardianForceMaximum(id, encounter.Working.GuardianForces[id]);
        public Ff7BattleSession Host { get; private set; }
        public CrossoverGuestHostActions[] Providers { get; private set; }
        public List<int> ScannedTargets { get; } = [];

        public Fixture(uint economical = 0, int cureStock = 8, int guestCount = 2, string[]? additionalSpells = null, string[]? additionalItems = null, string? guardianName = null, bool infiniteMagic = false, int? equivalentFormationId = null, int formationId = 300, bool allGuardians = false, bool mug = false, int mugLevel = 100, int mugEnemyLevel = 13, bool smartMagic = false, Action? beforeArenaCapture = null, byte[]? additionalCommands = null, bool zombieJunction = false, BattleGunbladeMode gunbladeMode = BattleGunbladeMode.Manual, uint[]? reactionPassives = null, CrossoverGuardianDamageLimits? guardianDamageLimits = null, string? secondGuardianName = null, bool miniMog = false, int scanStock = 8, Ff7InventorySlot[]? hostInventory = null, int? reactionLevel = null, string? engineAbility = null)
        {
            string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
            string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
            Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff8) && !string.IsNullOrWhiteSpace(ff7), "Select both original game installations.");
            game = new(ff8!);
            assets = new(ff8!);
            this.gunbladeMode = gunbladeMode;
            this.guardianDamageLimits = guardianDamageLimits;
            if (miniMog)
            {
                byte[] pocket = new byte[64];
                pocket[0] = 0x0D;
                pocket[1] = 10;
                pocketStation = new(NativeInputConfiguration.OriginalInitHash, [.. pocket]);
            }
            NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
            origin = origin with { MagicSystem = origin.MagicSystem with { SharedMagicStock = true, InfiniteMagic = infiniteMagic, HistoriesInitialized = origin.MagicSystem.HistoriesInitialized || infiniteMagic } };
            int command = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
            int itemCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)4) + 20;
            int extraCommandShift = additionalItems is null ? 8 : 16;
            uint extraCommands = (additionalCommands ?? []).Select((value, index) => checked((uint)(origin.MenuDefinitions.CommandAbilityCommands.IndexOf(value) + 20)) << (extraCommandShift + index * 8)).Aggregate(0u, (combined, value) => combined | value);
            for (byte id = 0; id < 2; id++)
            {
                int row = origin.FindPhysicalRow(id);
                origin.Records[row] = origin.Records[row] with { BonusSources = null, HitPointBonus = 9999, HitPoints = new((ushort)(id == 0 ? 1000 : 5000), (ushort)(id == 0 ? 1000 : 5000)), Status = 0, Junction = origin.Records[row].Junction with { Commands = (uint)(command | (additionalItems is null ? 0 : itemCommand << 8)) | extraCommands } };
            }
            if (engineAbility is not null)
            {
                ImmutableArray<NativeGuardianForceAbilityExtension> abilities = EngineGuardianAbilities.Bind([], [engineAbility]);
                NativeGuardianForceAbilityExtension equipped = Assert.Single(abilities);
                origin = origin with { Definitions = origin.Definitions with { AbilityExtensions = abilities }, MenuDefinitions = origin.MenuDefinitions with { Extensions = abilities } };
                int row = origin.FindPhysicalRow(engineAbility == EngineGuardianAbilities.BloodMagic ? (byte)1 : (byte)0);
                NativeCharacterVital character = origin.Records[row];
                NativeCharacterJunction junction = equipped.Kind == NativeGuardianForceAbilityKind.Command
                    ? character.Junction with { Commands = (uint)equipped.Ability }
                    : character.Junction with { Abilities = (uint)equipped.Ability };
                origin.Records[row] = character with { Junction = junction };
            }
            if (mug)
            {
                int passive = origin.Definitions.CharacterStatusPassiveFlags.IndexOf(1);
                Assert.True(passive >= 0);
                int row = origin.FindPhysicalRow(0);
                NativeCharacterVital character = origin.Records[row];
                origin.Records[row] = character with { Experience = NativeStatDefinitions.ExperienceForLevel(mugLevel, origin.Definitions.Characters[0]), Junction = character.Junction with { Abilities = checked((uint)(58 + passive)) } };
            }
            if (reactionPassives is not null)
            {
                int row = origin.FindPhysicalRow(0);
                uint equippable = 0;
                for (int index = 0; index < reactionPassives.Length; index++)
                {
                    int passive = origin.Definitions.CharacterStatusPassiveFlags.IndexOf(reactionPassives[index]);
                    Assert.True(passive >= 0);
                    equippable |= checked((uint)(58 + passive)) << (index * 8);
                }
                origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Abilities = equippable } };
                if (reactionLevel is int level)
                {
                    origin.Records[row] = origin.Records[row] with { Experience = NativeStatDefinitions.ExperienceForLevel(level, origin.Definitions.Characters[0]) };
                }
            }
            if (economical != 0)
            {
                int passive = origin.Definitions.CharacterStatusPassiveFlags.IndexOf(economical);
                Assert.True(passive >= 0);
                int row = origin.FindPhysicalRow(1);
                origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Abilities = checked((uint)(58 + passive)) } };
            }
            foreach (string name in new[] { "Drain", "Double", "Triple", "Cure" }.Concat(additionalSpells ?? []).Distinct())
            {
                origin = origin.ChangeMagicStock(0, Spell(name), name == "Cure" ? cureStock : name == "Scan" ? scanStock : 8, MagicOperationReason.ScriptReward, out _);
            }
            if (zombieJunction)
            {
                ushort zombie = Spell("Zombie");
                int row = origin.FindPhysicalRow(0);
                origin = origin.ChangeMagicStock(row, zombie, 100, MagicOperationReason.ScriptReward, out _);
                origin.Records[row].Junction.MagicJunctions[10] = checked((byte)zombie);
            }
            if (smartMagic)
            {
                origin = origin with { MagicSystem = origin.MagicSystem with { AttackModes = origin.MagicSystem.AttackModes.Select((mode, row) => row == origin.FindPhysicalRow(0) ? MagicAttackMode.SmartMagic : mode).ToArray() } };
            }
            if (guardianName is not null || allGuardians)
            {
                BattleActionDefinition[] guardians = assets.ActionDefinitions.Where(action => action.Ability == BattleAbility.GuardianForce && (allGuardians || (action.DisplayName ?? action.Name) == guardianName)).ToArray();
                Assert.Equal(allGuardians ? 16 : 1, guardians.Length);
                AssignGuardianForces(0, guardians);
            }
            if (secondGuardianName is not null)
            {
                BattleActionDefinition guardian = Assert.Single(assets.ActionDefinitions, action => action.Ability == BattleAbility.GuardianForce && (action.DisplayName ?? action.Name) == secondGuardianName);
                AssignGuardianForces(1, [guardian]);
            }

            void AssignGuardianForces(int character, IReadOnlyList<BattleActionDefinition> guardians)
            {
                ushort junctioned = 0;
                foreach (BattleActionDefinition guardian in guardians)
                {
                    junctioned |= checked((ushort)(1 << guardian.Id));
                    NativeGuardianForceVital acquired = origin.GuardianForces[guardian.Id] with { Flags = (byte)(origin.GuardianForces[guardian.Id].Flags | 1) };
                    origin.GuardianForces[guardian.Id] = acquired with { HitPoints = miniMog ? (ushort)1 : origin.Definitions.GuardianForceMaximum(guardian.Id, acquired) };
                }
                int guardianCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)3) + 20;
                int row = origin.FindPhysicalRow(checked((byte)character));
                origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = origin.Records[row].Junction.Commands | checked((uint)guardianCommand << 16), GuardianForces = junctioned } };
            }
            source = origin;
            if (additionalItems is not null || miniMog)
            {
                NativeItemStock[] items = Enumerable.Repeat(new NativeItemStock(0, 0), 198).ToArray();
                foreach (string name in additionalItems ?? [])
                {
                    ushort item = Item(name);
                    items[item] = new(checked((byte)item), 8);
                }
                economy = new(items, null, miniMog ? 9000u : 0u, miniMog ? 7777u : 0u, 0, 0);
            }
            CrossoverFf8BattleKit[] kits = Enumerable.Range(0, guestCount).Select(id => CrossoverFf8BattleKit.Read(origin, assets, id)).ToArray();
            Ff7Installation installation = Ff7Installation.Discover(ff7!);
            original = Ff7Session.NewGame(installation);
            archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
            magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
            Ff7Progress progress = original.Progress with { Party = [0, 1, 255], Inventory = hostInventory ?? original.Progress.Inventory };
            SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(item => item.FormationId == formationId);
            if (equivalentFormationId is int alternate)
            {
                Assert.Equal(formation.FormationId & 3, alternate & 3);
                formation = formation with { FormationId = alternate };
            }
            Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
            IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
            Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
            Ff7BattleSystemMessages? messages = mug ? Ff7BattleSystemMessages.Load(installation) : null;
            Ff7EnemyExtensionCatalog? extensions = mug ? new([new(1, "mug-test", [new() { EnemyId = 0x39,
                ScaleLevel = true,
                ItemReplacements = [new(1, "steal", 14, 42)],
                Growth = additionalCommands?.Contains((byte)34) == true ? new() { ["hp"] = [1000000, 3200000, 0, 0], ["attack"] = [1000000, 3200000, 0, 0] } : null,
                DrawTiers = additionalCommands?.Contains((byte)34) == true ? [new(0, [new(1, 0)]), new(15, [new(2, 0)])] : null }])]) : null;
            Ff7BattleSession initial = new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, requestFlags: 4, animations: animations, enemyExtensions: extensions, enemyExtensionPartyLevels: mug ? [mugEnemyLevel] : null, systemMessages: messages);
            roster = CrossoverBattleRoster.Create(Guid.NewGuid(), initial.Capture(), Enumerable.Range(0, guestCount).Select(slot => new CrossoverBattleBinding(slot, slot, slot)).ToArray(), []);
            for (int slot = 0; slot < guestCount; slot++)
            {
                CrossoverFf8BattleKit kit = kits[slot];
                Ff7BattleGuestProjection projection = CrossoverGuestHostActions.Projection(kit);
                initial.BindGuestVitals(new(roster.EncounterId, new('A', 64), slot, slot, slot, kit.RecordRow, kit.HitPoints, (ushort)kit.MaximumHitPoints, projection.Level, projection.Luck, projection.Defense, projection.MagicDefense));
            }
            Ff7BattleSnapshot state = initial.Capture();
            state = state with { Actors = state.Actors.Select(actor => actor.Actor.Slot >= 4 ? actor with { Actor = actor.Actor with { Statuses = 0x400 }, Timers = Ff7NativeBattleStatusClock.Apply(actor.Timers, actor.Actor.Statuses, 0x400) } : actor).ToArray() };
            Host = new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, requestFlags: 4, snapshot: state, animations: animations, systemMessages: messages);
            restoreHost = saved => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, requestFlags: 4, snapshot: saved, animations: animations, systemMessages: messages);
            encounter = new(roster, origin, Host, game.ReadNewGameGlobalRandom(), NativeCrtRandomState.FromColdProcess(), economy, null) { GuardianDamageLimits = guardianDamageLimits, PocketStation = pocketStation };
            Providers = new CrossoverGuestHostActions[guestCount];
            renderer = new(archive, formation.LocationId);
            this.beforeArenaCapture = beforeArenaCapture;
            MethodInfo actorVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
            for (int slot = 0; slot < guestCount; slot++)
            {
                CrossoverGunbladeHostAttack attack = new(roster, kits[slot], assets, game, encounter.GlobalRandom, () => Host.RenderCameraOutput, _ => 128, readHostImpactAnchor: Host.GuestEffectTargetAnchor, readHostTargetBone: Host.GuestEffectTargetBone) { GunbladeMode = gunbladeMode };
                attack.PrepareStanding(Host.VisualPlacement(slot));
                CrossoverGuestHostActions provider = new(roster, kits[slot], attack, Host, game, assets, encounter, null, null, null) { PublishTargetScan = scan => ScannedTargets.Add(scan.Slot) };
                provider.BindForeignGeometry(target => renderer.CaptureActorGeometry((Ff7BattleActorVisual)actorVisual.Invoke(null, [Host, Host.Actors.Single(actor => actor.Actor.Slot == target)])!));
                provider.BindArena(CaptureArenaGeometry);
                Host.BindGuestAttack(provider);
                Providers[slot] = provider;
            }
        }

        private Ff7BattleArenaGeometry CaptureArenaGeometry()
        {
            beforeArenaCapture?.Invoke();
            return renderer.CaptureArenaGeometry();
        }

        public ushort Spell(string name) => SpellRecord(name).ActionId;
        public BattleNativeAction SpellRecord(string name) => assets.NativeActions.Single(action => action.Command == 2 && action.Name == name);
        public ushort Item(string name) => assets.NativeActions.Single(action => action.Command == 4 && action.Name == name).ActionId;
        public uint Hp(int slot) => Host.Actors.Single(actor => actor.Actor.Slot == slot).Actor.HitPoints;
        public int Stock(ushort spell) => encounter.Working.GetMagicCount(0, spell);
        public ushort Guardian(string name)
        {
            CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(encounter.Working, assets, 0);
            return Assert.Single(CrossoverGuestAbilityCatalog.Read(assets, encounter.Working, kit, null, 0), choice => choice.Category == "GF" && choice.Name == name).Key;
        }

        public void CastGuardian(string name)
        {
            Ready(0);
            ushort guardian = Guardian(name);
            Ff7BattleCommandOption option = Assert.Single(Host.Commands(0), choice => choice.Command == Ff7BattleCommand.Magic && choice.Argument == guardian);
            Assert.True(option.UnsupportedReason is null, option.UnsupportedReason);
            Assert.False(option.DefaultsToEnemies);
            ushort targets = (ushort)(option.ValidTargets & 3);
            Assert.Equal((ushort)3, targets);
            Assert.Null(Host.GuestAbilityTargetUnsupportedReason(0, Ff7BattleCommand.Magic, guardian, 0));
            Assert.Null(Host.GuestAbilityTargetUnsupportedReason(0, Ff7BattleCommand.Magic, guardian, 1));
            Assert.True(Host.Submit(0, Ff7BattleCommand.Magic, guardian, targets));
            Assert.Equal(2, Complete(0, 1));
        }

        public void IsolateReadyPlayer(int slot, bool preserveProviders = false)
        {
            Assert.Null(Host.Action);
            Ff7BattleSnapshot snapshot = Host.Capture();
            Assert.Equal(snapshot.Queue.ReadyRead, snapshot.Queue.ReadyWrite);
            Assert.All(snapshot.Queue.Slots, entry => Assert.Null(entry));
            Ff7BattleSnapshot ready = snapshot with { Actors = snapshot.Actors.Select(actor => actor with { Gauge = actor.Actor.Slot == slot ? ushort.MaxValue : (ushort)0, AwaitingTurn = actor.Actor.Slot == slot }).ToArray() };
            if (preserveProviders)
            {
                typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Host, ready);
                Assert.Equal(JsonSerializer.Serialize(snapshot.Random), JsonSerializer.Serialize(Host.Capture().Random));
                Assert.Equal(snapshot.Inventory, Host.Capture().Inventory);
                Assert.Equal(snapshot.Actors.Select(actor => actor.Actor), Host.Capture().Actors.Select(actor => actor.Actor));
            }
            else
            {
                RestoreQueuedBoundary(ready);
            }
        }

        public void Ready(int slot)
        {
            for (int tick = 0; tick < 12000 && Host.ReadyPlayer != slot; tick++)
            {
                if (Host.ReadyPlayer is int other && other != slot)
                {
                    if (Host.Commands(other).Any(command => command.Command == Ff7BattleCommand.Defend))
                    {
                        Assert.True(Host.Submit(other, Ff7BattleCommand.Defend, 0, (ushort)(1 << other)));
                    }
                    else
                    {
                        IsolateReadyPlayer(slot, preserveProviders: true);
                    }
                }
                Host.Advance(waitForCommand: false);
            }
            Assert.Equal(slot, Host.ReadyPlayer);
        }

        public void Cast(int caster, string name, ushort targets)
        {
            Ready(caster);
            ushort spell = Spell(name);
            string? reason = Host.GuestAbilityTargetUnsupportedReason(caster, Ff7BattleCommand.Magic, spell, System.Numerics.BitOperations.TrailingZeroCount(targets));
            Assert.True(reason is null, reason);
            Assert.True(Host.Submit(caster, Ff7BattleCommand.Magic, spell, targets));
            Assert.Equal(1, Complete(caster, 1));
        }

        public void UseItem(int caster, string name, int target, bool restoreQueued = false)
        {
            Ready(caster);
            ushort item = Item(name);
            Assert.Null(Host.GuestAbilityTargetUnsupportedReason(caster, Ff7BattleCommand.Item, item, target));
            Assert.True(Host.SubmitGuestItem(caster, target, item));
            if (restoreQueued)
            {
                RestoreQueuedBoundary();
            }
            Assert.Equal(1, Complete(caster, 1));
        }

        public int Complete(int caster, int count, bool restoreQueuedBoundary = false, Action<Ff7BattleGuestPhysicalHit>? inspectPrepared = null)
        {
            HashSet<long> invocations = [];
            int contacts = 0;
            bool restored = false;
            for (int tick = 0; tick < 20000; tick++)
            {
                Host.Advance(waitForCommand: true);
                Assert.Null(Host.GuestAbilityFailure);
                if (Providers[caster].Invocation is { } invocation)
                {
                    if (invocations.Add(invocation.StartedAt) && inspectPrepared is not null)
                    {
                        inspectPrepared(Providers[caster].CaptureActor().Fire!.Prepared);
                    }
                }
                int presented = Host.PresentedGuestContacts.Count(contact => contact.HitDescription.PreparedContact!.Invocation.ActorSlot == caster);
                if (presented > 0)
                {
                    contacts += presented;
                }
                else if (Host.LastHit is { } hit && hit.Tick == Host.Tick && hit.Source == caster)
                {
                    contacts++;
                }
                if (restoreQueuedBoundary && !restored && Host.Action is null && Providers[caster].Invocation is null && !Host.Capture().GuestMagicSequences.IsEmpty)
                {
                    RestoreQueuedBoundary();
                    restored = true;
                }
                if (invocations.Count > 0 && Host.Action is null && Providers[caster].Invocation is null && Host.Capture().GuestMagicSequences.IsEmpty)
                {
                    Assert.Equal(count, invocations.Count);
                    Assert.Equal(restoreQueuedBoundary, restored);
                    return contacts;
                }
            }
            Assert.Fail("The selected native magic did not finish its host queue sequence.");
            return contacts;
        }

        public void AssertPreparedDamage(int caster, Ff7BattleGuestPhysicalHit hit, int scale, bool healing)
        {
            Assert.Equal(scale, hit.Attack.DamageScalePercent);
            Assert.Equal(healing, hit.Attack.Healing);
            Ff7BattleGuestPreparedContact prepared = Assert.IsType<Ff7BattleGuestPreparedContact>(hit.PreparedContact);
            Ff7BattleGuestContactContext context = Host.GuestContactContext(caster, prepared.Invocation.TargetSlot, hit, physical: false);
            HashSet<int> expected = [];
            for (int phase = 0; phase < 256; phase++)
            {
                Ff7BattleRng Random() => new(context.RandomKernel.Span, new(Enumerable.Repeat((byte)phase, 8).ToArray()));
                Ff7BattleActionReceipt full = Ff7NativeBattleActionResolver.ResolveGuestContact(context.Source, prepared.SourceBefore, context.Target, prepared.TargetBefore, context.Attack with { DamageScalePercent = 100 }, hit.StatusRecord, Random());
                Ff7BattleActionReceipt scaled = Ff7NativeBattleActionResolver.ResolveGuestContact(context.Source, prepared.SourceBefore, context.Target, prepared.TargetBefore, context.Attack, hit.StatusRecord, Random());
                Assert.Equal(healing ? full.Damage.Damage : full.Damage.Damage * scale / 100, scaled.Damage.Damage);
                expected.Add(scaled.Damage.Damage);
            }
            Assert.Contains(prepared.Receipt.Damage.Damage, expected);
            Assert.True(healing ? prepared.Receipt.Damage.Damage < 0 : prepared.Receipt.Damage.Damage > 0);
        }

        public void RestoreQueuedBoundary(Ff7BattleSnapshot? snapshot = null)
        {
            Ff7BattleSnapshot saved = Roundtrip(snapshot ?? Host.Capture());
            CrossoverGuestEncounterSnapshot shared = Roundtrip(encounter.Capture());
            CrossoverGuestActorSnapshot[] actors = Providers.Select(provider => Roundtrip(provider.CaptureActor())).ToArray();
            CrossoverGunbladeHostSnapshot[] attacks = Providers.Select(provider => Roundtrip(provider.Attack.Capture())).ToArray();
            Host = restoreHost(saved);
            encounter = new(roster, source, Host, game.ReadNewGameGlobalRandom(), NativeCrtRandomState.FromColdProcess(), economy, shared) { GuardianDamageLimits = guardianDamageLimits, PocketStation = pocketStation };
            Providers = new CrossoverGuestHostActions[actors.Length];
            MethodInfo actorVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
            for (int slot = 0; slot < actors.Length; slot++)
            {
                CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(encounter.Working, assets, slot);
                CrossoverGunbladeHostAttack attack = new(roster, kit, assets, game, encounter.GlobalRandom, () => Host.RenderCameraOutput, _ => 128, attacks[slot], Host.GuestEffectTargetAnchor, Host.GuestEffectTargetBone) { GunbladeMode = gunbladeMode };
                CrossoverGuestHostActions provider = new(roster, kit, attack, Host, game, assets, encounter, actors[slot], null, null) { PublishTargetScan = scan => ScannedTargets.Add(scan.Slot) };
                provider.BindForeignGeometry(target => renderer.CaptureActorGeometry((Ff7BattleActorVisual)actorVisual.Invoke(null, [Host, Host.Actors.Single(actor => actor.Actor.Slot == target)])!));
                provider.BindArena(CaptureArenaGeometry);
                Host.BindGuestAttack(provider);
                Providers[slot] = provider;
            }

            static T Roundtrip<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
        }

        public void Dispose()
        {
            magic.Dispose();
            archive.Dispose();
            original.Dispose();
            assets.Dispose();
            game.Dispose();
        }
    }
}
