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
        Assert.Equal(new[] { count }, fixture.Providers[1].MagicCastCounts(cure));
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
        Assert.Equal(new[] { 3 }, fixture.Providers[1].MagicCastCounts(cure));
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
        Assert.Equal(new[] { 2 }, fixture.Providers[1].MagicCastCounts(cure));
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
        Assert.Equal(new[] { 2 }, fixture.Providers[1].MagicCastCounts(cure));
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
        public Ff7BattleSession Host { get; private set; }
        public CrossoverGuestHostActions[] Providers { get; private set; }

        public Fixture(uint economical = 0, int cureStock = 8, int guestCount = 2, string[]? additionalSpells = null, string[]? additionalItems = null, string? guardianName = null, bool infiniteMagic = false, int? equivalentFormationId = null, int formationId = 300, bool allGuardians = false, bool mug = false, int mugLevel = 100, int mugEnemyLevel = 13, bool smartMagic = false, Action? beforeArenaCapture = null)
        {
            string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
            string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
            Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff8) && !string.IsNullOrWhiteSpace(ff7), "Select both original game installations.");
            game = new(ff8!);
            assets = new(ff8!);
            NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
            origin = origin with { MagicSystem = origin.MagicSystem with { SharedMagicStock = true, InfiniteMagic = infiniteMagic, HistoriesInitialized = origin.MagicSystem.HistoriesInitialized || infiniteMagic } };
            int command = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
            int itemCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)4) + 20;
            for (byte id = 0; id < 2; id++)
            {
                int row = origin.FindPhysicalRow(id);
                origin.Records[row] = origin.Records[row] with { BonusSources = null, HitPointBonus = 9999, HitPoints = new((ushort)(id == 0 ? 1000 : 5000), (ushort)(id == 0 ? 1000 : 5000)), Status = 0, Junction = origin.Records[row].Junction with { Commands = (uint)(command | (additionalItems is null ? 0 : itemCommand << 8)) } };
            }
            if (mug)
            {
                int passive = origin.Definitions.CharacterStatusPassiveFlags.IndexOf(1);
                Assert.True(passive >= 0);
                int row = origin.FindPhysicalRow(0);
                NativeCharacterVital character = origin.Records[row];
                origin.Records[row] = character with { Experience = NativeStatDefinitions.ExperienceForLevel(mugLevel, origin.Definitions.Characters[0]), Junction = character.Junction with { Abilities = checked((uint)(58 + passive)) } };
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
                origin = origin.ChangeMagicStock(0, Spell(name), name == "Cure" ? cureStock : 8, MagicOperationReason.ScriptReward, out _);
            }
            if (smartMagic)
            {
                origin = origin with { MagicSystem = origin.MagicSystem with { AttackModes = origin.MagicSystem.AttackModes.Select((mode, row) => row == origin.FindPhysicalRow(0) ? MagicAttackMode.SmartMagic : mode).ToArray() } };
            }
            if (guardianName is not null || allGuardians)
            {
                BattleActionDefinition[] guardians = assets.ActionDefinitions.Where(action => action.Ability == BattleAbility.GuardianForce && (allGuardians || (action.DisplayName ?? action.Name) == guardianName)).ToArray();
                Assert.Equal(allGuardians ? 16 : 1, guardians.Length);
                ushort junctioned = 0;
                foreach (BattleActionDefinition guardian in guardians)
                {
                    junctioned |= checked((ushort)(1 << guardian.Id));
                    NativeGuardianForceVital acquired = origin.GuardianForces[guardian.Id] with { Flags = (byte)(origin.GuardianForces[guardian.Id].Flags | 1) };
                    origin.GuardianForces[guardian.Id] = acquired with { HitPoints = origin.Definitions.GuardianForceMaximum(guardian.Id, acquired) };
                }
                int guardianCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)3) + 20;
                int row = origin.FindPhysicalRow(0);
                origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = origin.Records[row].Junction.Commands | checked((uint)guardianCommand << 16), GuardianForces = junctioned } };
            }
            source = origin;
            if (additionalItems is not null)
            {
                NativeItemStock[] items = Enumerable.Repeat(new NativeItemStock(0, 0), 198).ToArray();
                foreach (string name in additionalItems)
                {
                    ushort item = Item(name);
                    items[item] = new(checked((byte)item), 8);
                }
                economy = new(items, null, 0, 0, 0, 0);
            }
            CrossoverFf8BattleKit[] kits = Enumerable.Range(0, guestCount).Select(id => CrossoverFf8BattleKit.Read(origin, assets, id)).ToArray();
            Ff7Installation installation = Ff7Installation.Discover(ff7!);
            original = Ff7Session.NewGame(installation);
            archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
            magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
            Ff7Progress progress = original.Progress with { Party = [0, 1, 255] };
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
            Ff7EnemyExtensionCatalog? extensions = mug ? new([new(1, "mug-test", [new() { EnemyId = 0x39, ScaleLevel = true, ItemReplacements = [new(1, "steal", 14, 42)] }])]) : null;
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
            encounter = new(roster, origin, Host, game.ReadNewGameGlobalRandom(), NativeCrtRandomState.FromColdProcess(), economy, null);
            Providers = new CrossoverGuestHostActions[guestCount];
            renderer = new(archive, formation.LocationId);
            this.beforeArenaCapture = beforeArenaCapture;
            MethodInfo actorVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
            for (int slot = 0; slot < guestCount; slot++)
            {
                CrossoverGunbladeHostAttack attack = new(roster, kits[slot], assets, game, encounter.GlobalRandom, () => Host.RenderCameraOutput, _ => 128, readHostImpactAnchor: Host.GuestEffectTargetAnchor, readHostTargetBone: Host.GuestEffectTargetBone);
                attack.PrepareStanding(Host.VisualPlacement(slot));
                CrossoverGuestHostActions provider = new(roster, kits[slot], attack, Host, game, assets, encounter, null, null, null);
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
            encounter = new(roster, source, Host, game.ReadNewGameGlobalRandom(), NativeCrtRandomState.FromColdProcess(), economy, shared);
            Providers = new CrossoverGuestHostActions[actors.Length];
            MethodInfo actorVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
            for (int slot = 0; slot < actors.Length; slot++)
            {
                CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(encounter.Working, assets, slot);
                CrossoverGunbladeHostAttack attack = new(roster, kit, assets, game, encounter.GlobalRandom, () => Host.RenderCameraOutput, _ => 128, attacks[slot], Host.GuestEffectTargetAnchor, Host.GuestEffectTargetBone);
                CrossoverGuestHostActions provider = new(roster, kit, attack, Host, game, assets, encounter, actors[slot], null, null);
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
