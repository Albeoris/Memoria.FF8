using System.Collections.Immutable;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class MagicBattleReservationTests
{
    [Theory]
    [InlineData(false, 0u, 1, 0u)]
    [InlineData(true, 0x20000u, 2, 0x20u)]
    [InlineData(false, 0x40000u, 3, 0x40u)]
    [InlineData(true, 0x40000u, 3, 0u)]
    public void BloodMagicPaysForEachCompletedCastWithoutSpendingStockOrTickets(bool infinite, uint status, int casts, uint passive)
    {
        BattleSession battle = Create(infinite: infinite, stock: 1, transient: status, passive: passive, bloodMagic: true);
        Assert.True(battle.UsesBloodMagic("caster"));
        Assert.False(battle.QuoteMagic("caster", 2).Allowed);
        Assert.Equal(casts, battle.GetPlayerMagicCastCounts("caster", 1).Max());
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: Enumerable.Repeat("enemy", casts).ToArray());
        Assert.Empty(battle.MagicVitals!.MagicSystem.Reservations);
        BattleSession restored = battle.ForkForContinuation();
        Advance(battle);
        Advance(restored);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "caster");
        Assert.Equal(caster.MaximumHp - casts * (caster.MaximumHp * 30 / 100), caster.CurrentHp);
        Assert.Equal(Enumerable.Range(0, casts).SelectMany(_ => new[] { "enemy", "caster" }), battle.Events.Where(item => item.Kind == "Damage").Select(item => item.TargetId));
        Assert.Equal(1, battle.MagicVitals!.GetMagicCount(4, 1));
        Assert.Equal(0, battle.MagicVitals.MagicSystem.SharedBattleMasks[1]);
        Assert.Empty(battle.MagicVitals.MagicSystem.Reservations);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(battle.Capture()), System.Text.Json.JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void LethalBloodMagicPaysAfterImpactAndInterruptsTriple()
    {
        BattleSession battle = Create(stock: 1, transient: 0x40000, bloodMagic: true);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "caster");
        caster.CurrentHp = BattleBloodMagic.Cost(caster.MaximumHp);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]);
        Advance(battle);
        Assert.Equal(["enemy", "caster"], battle.Events.Where(item => item.Kind == "Damage").Select(item => item.TargetId));
        Assert.Equal(0, caster.CurrentHp);
        Assert.False(caster.IsAlive);
        Assert.Equal(1, battle.MagicVitals!.GetMagicCount(4, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BloodMagicRestoresHealthBeforePayingForCureOrDrain(bool drain)
    {
        BattleSession battle = Create(stock: 1, bloodMagic: true, cure: !drain, drain: drain);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "caster");
        caster.CurrentHp = 1;
        battle.QueueAction("caster", drain ? "enemy" : "caster", BattleAbility.Magic, 1);
        Advance(battle);
        Assert.Equal(["Healing", "Damage"], battle.Events.Where(item => item.TargetId == "caster" && item.Kind is "Damage" or "Healing").Select(item => item.Kind));
        Assert.Equal(caster.MaximumHp - caster.MaximumHp * 30 / 100, caster.CurrentHp);
        Assert.Equal(1, battle.MagicVitals!.GetMagicCount(4, 1));
    }

    [Theory]
    [InlineData(false, 2, 2)]
    [InlineData(false, 1, 1)]
    [InlineData(true, 34, 2)]
    [InlineData(true, 1, 1)]
    public void Triple_reserves_only_available_casts_and_stops_after_their_last_use(bool infinite, int stock, int available)
    {
        BattleSession battle = Create(infinite: infinite, stock: stock, transient: 0x40000, enemyHp: 60000);
        Assert.Contains(3, battle.GetNativeMagicCastCounts("caster", 1));
        Assert.Equal(available, battle.GetPlayerMagicCastCounts("caster", 1).Max());
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]));
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: Enumerable.Repeat("enemy", available).ToArray());
        BattleSnapshot saved = battle.Capture();
        Assert.Equal(available, Assert.Single(saved.MagicVitals!.MagicSystem.Reservations).Count);
        BattleSession restored = battle.ForkForContinuation();
        Advance(battle);
        Advance(restored);
        Assert.Equal(available, battle.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Equal(infinite ? stock : 0, battle.MagicVitals!.GetMagicCount(4, 1));
        Assert.Equal(infinite ? (1 << available) - 1 : 0, battle.MagicVitals.MagicSystem.SharedBattleMasks[1]);
        Assert.Empty(battle.MagicVitals.MagicSystem.Reservations);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(battle.Capture()), System.Text.Json.JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void Two_for_one_triple_releases_the_second_reserved_use_when_only_two_casts_run()
    {
        BattleSession battle = Create(stock: 34, transient: 0x40000, passive: 0x20);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]);
        Assert.Equal(2, Assert.Single(battle.MagicVitals!.MagicSystem.Reservations).Count);
        battle.Combatants.Single(actor => actor.Id == "caster").NativeStatus1 = 0x20000;
        Advance(battle);
        Assert.Equal(2, battle.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Equal(1, battle.MagicVitals!.MagicSystem.SharedBattleMasks[1]);
        Assert.Equal(1, battle.GetAvailableMagicCasts("caster", 1));
        Assert.Empty(battle.MagicVitals.MagicSystem.Reservations);
    }

    [Theory]
    [InlineData(false, 1, 0x40000u, 0x20u, 2, 1)]
    [InlineData(true, 33, 0x40000u, 0x20u, 2, 1)]
    [InlineData(false, 2, 0x40000u, 0x20u, 3, 2)]
    [InlineData(true, 34, 0x40000u, 0x20u, 3, 2)]
    [InlineData(false, 1, 0x40000u, 0x40u, 3, 1)]
    [InlineData(true, 33, 0x40000u, 0x40u, 3, 1)]
    [InlineData(false, 1, 0x20000u, 0x40u, 2, 1)]
    [InlineData(true, 33, 0x20000u, 0x40u, 2, 1)]
    [InlineData(false, 1, 0x20000u, 0x20u, 2, 1)]
    [InlineData(true, 33, 0x20000u, 0x20u, 2, 1)]
    [InlineData(false, 1, 0x40000u, 0x40u, 2, 1, 3)]
    [InlineData(true, 33, 0x40000u, 0x40u, 2, 1, 3)]
    [InlineData(false, 1, 0x40000u, 0x60u, 1, 1, 3)]
    [InlineData(true, 33, 0x40000u, 0x60u, 1, 1, 3)]
    public void Discounted_group_spends_its_quoted_stock_or_battle_uses(bool infinite, int stock, uint status, uint passive, int casts, int cost, int? maximum = null)
    {
        BattleSession battle = Create(infinite: infinite, stock: stock, transient: status, passive: passive);
        Assert.Equal(cost, battle.GetAvailableMagicCasts("caster", 1));
        int maximumCasts = battle.GetPlayerMagicCastCounts("caster", 1).Max();
        Assert.Equal(maximum ?? casts, maximumCasts);
        if (status == 0x40000 && maximumCasts == 2)
        {
            Assert.Throws<InvalidOperationException>(() => battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]));
        }
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: Enumerable.Repeat("enemy", casts).ToArray());
        Assert.Equal(cost, Assert.Single(battle.MagicVitals!.MagicSystem.Reservations).Count);
        Assert.Equal(0, battle.GetAvailableMagicCasts("caster", 1));

        battle = battle.ForkForContinuation();
        Advance(battle);
        Assert.Equal(casts, battle.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Equal(infinite ? stock : stock - cost, battle.MagicVitals!.GetMagicCount(4, 1));
        Assert.Equal(infinite ? (1 << cost) - 1 : 0, battle.MagicVitals.MagicSystem.SharedBattleMasks[1]);
        Assert.Empty(battle.MagicVitals.MagicSystem.Reservations);
        Assert.Empty(battle.GetPlayerMagicCastCounts("caster", 1));
    }

    [Fact]
    public void Removing_all_reservation_links_from_an_unperformed_spell_rejects_checkpoint()
    {
        BattleSession battle = Create();
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1);
        BattleSnapshot saved = battle.Capture();
        Assert.Single(saved.MagicVitals!.MagicSystem.Reservations);
        NativeCharacterVitals owner = saved.MagicVitals!.DeepCopy();
        owner = owner with { MagicSystem = owner.MagicSystem with { Reservations = [] } };
        BattleSnapshot changed = saved with { QueuedActions = saved.QueuedActions.Select(command => command with { MagicReservationId = null }).ToArray(), MagicVitals = owner };
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(changed));
    }

    [Fact]
    public void Ordinary_selected_magic_cannot_be_reclassified_as_a_free_special_source_in_checkpoint()
    {
        BattleSession battle = Create();
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1);
        BattleSnapshot saved = battle.Capture();
        NativeCharacterVitals owner = saved.MagicVitals!.DeepCopy();
        owner = owner with { MagicSystem = owner.MagicSystem with { Reservations = [] } };
        BattleSnapshot changed = saved with { QueuedActions = saved.QueuedActions.Select(command => command with { FreeNativeMagic = true, MagicReservationId = null }).ToArray(), MagicVitals = owner };
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(changed));
    }

    [Fact]
    public void Changing_saved_cast_rules_without_changing_encounter_rules_rejects_checkpoint()
    {
        BattleSnapshot saved = Create().Capture();
        NativeCharacterVitals owner = saved.MagicVitals!.DeepCopy();
        owner = owner with { MagicSystem = owner.MagicSystem with { InfiniteMagic = false } };
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(saved with { MagicVitals = owner }));
    }

    [Fact]
    public void Saved_bank_record_cannot_change_the_acting_profile_behind_the_battle_definition()
    {
        BattleSnapshot saved = Create().Capture();
        NativeCharacterVitals owner = saved.MagicVitals!.DeepCopy();
        owner.Records[4] = owner.Records[4] with { CharacterId = 0 };
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(saved with { MagicVitals = owner }));
    }

    [Fact]
    public void Reservation_for_another_spell_rejects_checkpoint()
    {
        BattleSession battle = Create();
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1);
        BattleSnapshot saved = battle.Capture();
        NativeCharacterVitals owner = saved.MagicVitals!.DeepCopy();
        owner = owner with { MagicSystem = owner.MagicSystem with { Reservations = owner.MagicSystem.Reservations.Select(reservation => reservation with { SpellId = 2 }).ToArray() } };
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(saved with { MagicVitals = owner }));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(34)]
    public void Triple_command_cannot_restore_with_only_one_reserved_ticket(int stock)
    {
        BattleSession battle = Create(stock: stock, transient: 0x40000);
        int available = battle.GetPlayerMagicCastCounts("caster", 1).Max();
        Assert.True(available > 1);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: Enumerable.Repeat("enemy", available).ToArray());
        BattleSnapshot saved = battle.Capture();
        NativeCharacterVitals owner = saved.MagicVitals!.DeepCopy();
        owner = owner with { MagicSystem = owner.MagicSystem with { Reservations = owner.MagicSystem.Reservations.Select(reservation => reservation with { Count = 1, TicketMask = 1 }).ToArray() } };
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(saved with { MagicVitals = owner }));
    }

    [Fact]
    public void Combatant_inventory_view_cannot_overwrite_the_saved_authoritative_shared_bank()
    {
        BattleSnapshot saved = Create().Capture();
        BattleCombatantSnapshot[] actors = saved.Combatants.Select(actor => actor.Id == "caster" ? actor with { NativeMagicInventory = actor.NativeMagicInventory!.Select(stock => stock.SpellId == 1 ? stock with { Count = 99 } : stock).ToArray(), MagicStocks = [new BattleStock(1, 99)] } : actor).ToArray();
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(saved with { Combatants = actors }));
        Assert.Equal(100, saved.MagicVitals!.GetMagicCount(4, 1));
    }

    [Fact]
    public void Silence_after_manual_selection_cancels_without_spending_stock_or_tickets()
    {
        BattleSession battle = Create();
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1);
        battle.Combatants.Single(actor => actor.Id == "caster").NativeStatus0 |= 0x10;
        BattleSession restored = battle.ForkForContinuation();
        Advance(restored);
        Assert.Equal(100, restored.MagicVitals!.GetMagicCount(4, 1));
        Assert.Equal(0, restored.MagicVitals.MagicSystem.SharedBattleMasks[1]);
        Assert.Empty(restored.MagicVitals.MagicSystem.Reservations);
    }

    [Fact]
    public void Triple_interrupted_after_first_enemy_dies_spends_one_and_releases_two()
    {
        BattleSession battle = Create(transient: 0x40000, enemyHp: 1);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]);
        Assert.Equal(3, Assert.Single(battle.MagicVitals!.MagicSystem.Reservations).Count);
        Advance(battle);
        Assert.Equal(1, battle.MagicVitals!.MagicSystem.SharedBattleMasks[1]);
        Assert.Equal(100, battle.MagicVitals.GetMagicCount(4, 1));
        Assert.Empty(battle.MagicVitals.MagicSystem.Reservations);
        Assert.Equal(3, battle.GetAvailableMagicCasts("caster", 1));
    }

    [Fact]
    public void Shared_bound_owner_can_spend_two_finite_stock_units_as_one_double_group()
    {
        BattleSession battle = Create(infinite: false, stock: 2, transient: 0x20000, enemyHp: 60000);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy"]);
        Advance(battle);
        Assert.Equal(0, battle.MagicVitals!.GetMagicCount(4, 1));
        Assert.Empty(battle.MagicVitals.MagicSystem.Reservations);
        Assert.Equal(0, battle.MagicVitals.MagicSystem.SharedBattleMasks[1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Unlimited_magic_triple_with_one_stock_keeps_junction_and_round_trips(bool limitedMode)
    {
        BattleSession battle = Create(infinite: limitedMode, stock: 1, transient: 0x40000, unlimited: true);
        Assert.Contains(3, battle.GetNativeMagicCastCounts("caster", 1));
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]);
        BattleSnapshot saved = battle.Capture();
        Assert.Equal(3, Assert.Single(saved.MagicVitals!.MagicSystem.Reservations).Count);
        BattleSession restored = battle.ForkForContinuation();
        Advance(restored);
        Assert.Equal(1, restored.MagicVitals!.GetMagicCount(4, 1));
        Assert.Equal(1, restored.MagicVitals.Records[4].Junction.MagicJunctions[0]);
        Assert.Equal(0, restored.MagicVitals.MagicSystem.SharedBattleMasks[1]);
        Assert.Empty(restored.MagicVitals.MagicSystem.Reservations);
        NativeCharacterVitals changed = saved.MagicVitals.DeepCopy();
        changed = changed with { MagicSystem = changed.MagicSystem with { UnlimitedMagic = false } };
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(saved with { MagicVitals = changed }));
    }

    [Theory]
    [InlineData(false, 0x40u, 3, 1, true)]
    [InlineData(false, 0x10u, 1, 0, false)]
    [InlineData(false, 0u, 1, 0, false)]
    [InlineData(true, 0x40u, 3, 1, false)]
    public void StockPassivePreservesPhysicalStockWithoutWaivingOptionalTickets(bool infinite, uint passive, int casts, int remaining, bool preservesStock)
    {
        BattleSession battle = Create(infinite: infinite, stock: 1, transient: 0x40000, passive: passive, drawPolicy: new() { StockPreservingPassiveMask = 0x40 });
        Assert.Equal(casts, battle.GetPlayerMagicCastCounts("caster", 1).Max());
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: Enumerable.Repeat("enemy", casts).ToArray());
        BattleSnapshot saved = battle.Capture();
        MagicCastReservation reservation = Assert.Single(saved.MagicVitals!.MagicSystem.Reservations);
        Assert.Equal(preservesStock, reservation.PreservesStock);
        BattleSession restored = battle.ForkForContinuation();
        Advance(battle);
        Advance(restored);
        Assert.Equal(casts, restored.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Equal(remaining, restored.MagicVitals!.GetMagicCount(4, 1));
        Assert.Equal(infinite ? 1 : 0, restored.MagicVitals.MagicSystem.SharedBattleMasks[1]);
        Assert.Empty(restored.MagicVitals.MagicSystem.Reservations);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(battle.Capture()), System.Text.Json.JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(99, false)]
    [InlineData(100, true)]
    public void MagicRequirementUsesProjectedStatAndKeepsBattleZeroException(int magic, bool allowed)
    {
        BattleSession battle = Create(infinite: false, stock: 1, drawPolicy: new() { RequireBattleMagicForSpell = true }, drawResistance: 100, magic: magic);
        Assert.Equal(allowed, battle.QuoteMagic("caster", 1).Allowed);
        Assert.Equal(allowed ? 1 : 0, battle.GetAvailableMagicCasts("caster", 1));
        if (allowed)
        {
            battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1);
            Assert.Single(battle.MagicVitals!.MagicSystem.Reservations);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1));
            Assert.Empty(battle.MagicVitals!.MagicSystem.Reservations);
            Assert.Equal(1, battle.MagicVitals.GetMagicCount(4, 1));
        }
    }

    [Fact]
    public void OptionalTrainingPreservesAHealthJunctionStatusSpell()
    {
        BattleSession ordinary = Create(infinite: false, stock: 100, statusSupportSpell: true);
        BattleInput cast = ordinary.PlanStrategicAutoPlayInput(null);
        Assert.Equal(("caster", BattleAbility.Magic, 1), (cast.ActorId, cast.Ability, cast.ActionId));

        BattleSession training = Create(infinite: false, stock: 100, statusSupportSpell: true);
        BattleInput reserved = training.PlanStrategicAutoPlayInput(null, preserveHealthJunctions: true);
        Assert.NotEqual(BattleAbility.Magic, reserved.Ability);
        Assert.Equal(100, training.MagicVitals!.GetMagicCount(4, 1));
    }

    private static void Advance(BattleSession battle)
    {
        for (int frame = 0; frame < 1200 && !(battle.ActiveAction is null && battle.QueuedActions.Count == 0); frame++)
        {
            StepHosted(battle);
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
    }

    private static BattleSession Create(bool infinite = true, int stock = 100, uint transient = 0, int enemyHp = 60000, bool unlimited = false, uint passive = 0, BattleDrawPolicy? drawPolicy = null, int drawResistance = 0, int? magic = null, bool statusSupportSpell = false, bool bloodMagic = false, bool cure = false, bool drain = false)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Modes(MagicSystemFixture.Stock(MagicSystemFixture.Create(), 0, 1, stock), shared: true, infinite: infinite);
        vitals = vitals with { MagicSystem = vitals.MagicSystem with { UnlimitedMagic = unlimited } };
        vitals = MagicJunctionPolicy.Assign(vitals, 4, 0, 1);
        if (bloodMagic)
        {
            ImmutableArray<NativeGuardianForceAbilityExtension> extensions = EngineGuardianAbilities.Bind([], [EngineGuardianAbilities.BloodMagic]);
            NativeGuardianForceAbilityExtension ability = Assert.Single(extensions);
            vitals = vitals with { Definitions = vitals.Definitions with { AbilityExtensions = extensions }, MenuDefinitions = vitals.MenuDefinitions with { Extensions = extensions } };
            NativeCharacterVital caster = vitals.Records[4];
            vitals.Records[4] = caster with { Junction = caster.Junction with { Commands = (uint)ability.Ability } };
        }
        BattleNativeAction spell = new(2, 1, 1, 1) { Name = "Spell", MagicId = 1, AttackType = 2, Power = 255, HitCount = 1, TargetFlags = 0x50, AttackFlags = 1, DamagePresentation = 0, Element = 0, ElementPercent = null, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, RawRecord = [], SupplementalRecord = [] };
        if (statusSupportSpell)
        {
            spell = spell with { Power = 0, TargetFlags = 0x10, StatusAttack = 255, Statuses1 = 2 };
        }
        if (cure)
        {
            spell = spell with { AttackType = 3, TargetFlags = 0x10 };
        }
        if (drain)
        {
            spell = spell with { StatusAttack = 100, Statuses1 = 0x8000 };
        }
        byte[] character = new byte[36];
        for (int offset = 12; offset < 36; offset += 4)
        {
            character[offset + 1] = 1;
            character[offset + 2] = 100;
            character[offset + 3] = 1;
        }
        BattleNativePlayerStatRules rules = new(4, 1, character.ToImmutableArray(), new byte[12].ToImmutableArray(), Enumerable.Range(0, 57).Select(_ => new byte[60].ToImmutableArray()).ToImmutableArray(), Enumerable.Range(0, 19).Select(_ => new byte[8].ToImmutableArray()).ToImmutableArray(), vitals.Records[4].Junction.MagicJunctions.ToImmutableArray(), 0, vitals.Definitions) { NativeStatusPassiveFlags = passive };
        byte[] bonuses = new byte[6];
        if (magic is int projected)
        {
            character[22] = 0;
            bonuses[2] = checked((byte)projected);
            rules = rules with { CharacterRecord = character.ToImmutableArray() };
        }
        BattleNativeCharacterGrowth growth = new(0, bonuses.ToImmutableArray());
        int maximumHp = rules.Project(vitals.GetMagicInventory(4), growth).MaximumHp;
        return CreateHosted(new BattleDefinition
        {
            MagicVitals = vitals,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeActions = [spell],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Spell", BattleActionEffect.Native, 0, statusSupportSpell || cure, DrawResist: drawResistance) { NativeAction = spell }],
            DrawPolicy = drawPolicy,
            Combatants =
            [
                new() { Id = "caster", Name = "Caster", IsPlayer = true, ModelId = 1, MagicRecordId = 4, MaximumHp = maximumHp, CurrentHp = maximumHp, InitialAtb = BattleSession.AtbMaximum, Magic = magic ?? 100, Abilities = statusSupportSpell ? [BattleAbility.Magic] : [BattleAbility.Attack, BattleAbility.Magic], NativePlayerStatRules = rules, NativeStatusResistances = new byte[40], NativeGrowth = growth, NativeCommandSlots = [1, 2, 0, 0], NativeStatus1 = transient, NativeDeathCount = 0 },
                new() { Id = "enemy", Name = "Enemy", ModelId = 2, MaximumHp = enemyHp, CurrentHp = enemyHp, NativeStatusResistances = new byte[40], ElementDefenses = [800, 800, 800, 800, 800, 800, 800, 800] }
            ]
        });
    }
}
