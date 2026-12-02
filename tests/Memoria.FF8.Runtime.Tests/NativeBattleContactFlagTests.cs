using System.Collections.Immutable;
using System.Reflection;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleContactFlagTests
{
    [Theory]
    [InlineData((byte)4, (byte)2, 2u, false, 200)]
    [InlineData((byte)4, (byte)2, 2u, true, 200)]
    [InlineData((byte)4, (byte)2, 0u, false, 100)]
    [InlineData((byte)4, (byte)2, 0u, true, 100)]
    [InlineData((byte)4, (byte)0, 2u, false, 100)]
    [InlineData((byte)4, (byte)1, 2u, false, 100)]
    [InlineData((byte)4, (byte)3, 2u, false, 100)]
    [InlineData((byte)4, (byte)0, 2u, true, 100)]
    [InlineData((byte)4, (byte)1, 2u, true, 100)]
    [InlineData((byte)4, (byte)3, 2u, true, 100)]
    [InlineData((byte)25, (byte)2, 2u, false, 200)]
    [InlineData((byte)25, (byte)2, 2u, true, 200)]
    [InlineData((byte)32, (byte)2, 2u, false, 200)]
    [InlineData((byte)32, (byte)2, 2u, true, 200)]
    public void FixedRecoveryUsesChemistOnlyForItemAttackClass(byte attackType, byte attackFlags, uint passives, bool zombie, int expected)
    {
        BattleSession session = FixedRecoverySession(true, Rules(passives), zombie);

        NativeBattleContactPacket packet = Resolve(session, Action(attackType, attackFlags));

        Assert.Equal(expected, packet.Primary.PresentedAmount);
        Assert.Equal(zombie ? (byte)0 : (byte)1, (byte)(packet.Primary.HitFlags & 1));
        Assert.Equal(400 + (zombie ? -expected : expected), session.Combatants.Single(item => item.Id == "target").CurrentHp);
        Assert.Null(packet.Secondary);
        Assert.Equal(expected, Assert.Single(session.Events, item => item.Kind == (zombie ? "Damage" : "Healing")).Amount);
    }

    [Theory]
    [InlineData((byte)4)]
    [InlineData((byte)25)]
    [InlineData((byte)32)]
    public void EnemyItemAttackClassDoesNotRequirePlayerPassiveRules(byte attackType)
    {
        BattleSession session = FixedRecoverySession(false, null, false);

        NativeBattleContactPacket packet = Resolve(session, Action(attackType, 2));

        Assert.Equal(100, packet.Primary.PresentedAmount);
        Assert.Equal(500, session.Combatants.Single(item => item.Id == "target").CurrentHp);
    }

    [Theory]
    [InlineData((byte)0, 9_999, 9_999)]
    [InlineData((byte)8, 9_999, 60_000)]
    [InlineData((byte)0, 1_234, 1_234)]
    [InlineData((byte)8, 1_234, 1_234)]
    [InlineData((byte)0, 15_000, 15_000)]
    [InlineData((byte)8, 15_000, 15_000)]
    [InlineData((byte)0, 100_000, 70_000)]
    [InlineData((byte)8, 100_000, 70_000)]
    public void NativeWideDamageFlagAndExplicitTuningKeepContactAndHpInAgreement(byte attackFlags, int configuredLimit, int expected)
    {
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Tuning = new() { MaximumDamage = configuredLimit },
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1, MaximumHp = 14_000, CurrentHp = 14_000 },
                new() { Id = "target", Name = "Target", MaximumHp = 200_000, CurrentHp = 200_000 }
            ]
        }, BattleAtbMode.Normal);

        NativeBattleContactPacket packet = Resolve(session, Action(18, attackFlags));

        Assert.Equal(expected, packet.Primary.PresentedAmount);
        Assert.Equal(unchecked((ushort)expected), packet.Primary.Amount6);
        Assert.Equal(200_000 - expected, session.Combatants.Single(item => item.Id == "target").CurrentHp);
        Assert.Equal(expected, Assert.Single(session.Events, item => item.Kind == "Damage").Amount);
        Assert.Null(packet.Secondary);
    }

    [Theory]
    [InlineData(null, 9_999)]
    [InlineData(60_000, 60_000)]
    public void AuthoredPositiveDamageLimitPreservesSecondaryDrain(int? limit, int expectedDamage)
    {
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativePrimaryDamageLimit = limit,
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1, MaximumHp = 14_000, CurrentHp = 1000, NativeStatusResistances = new byte[40] },
                new() { Id = "target", Name = "Target", MaximumHp = 200_000, CurrentHp = 200_000, NativeStatusResistances = new byte[40] }
            ]
        }, BattleAtbMode.Normal);
        BattleNativeAction attack = Action(18, 0) with { Statuses1 = 0x8000, StatusAttack = 100 };
        NativeBattleContactPacket contact = Resolve(session, attack);
        Assert.Equal(expectedDamage, contact.Primary.PresentedAmount);
        Assert.Equal((ushort)expectedDamage, contact.Primary.Amount6);
        Assert.Equal(200_000 - expectedDamage, session.Combatants.Single(item => item.Id == "target").CurrentHp);
        Assert.Equal(9_999, contact.Secondary!.PresentedAmount);
        Assert.Equal(10_999, session.Combatants.Single(item => item.Id == "actor").CurrentHp);
        Assert.Equal(limit, session.ForkForContinuation().Capture().Definition.NativePrimaryDamageLimit);
    }

    [Theory]
    [InlineData(false, 0x1000040u, (byte)1)]
    [InlineData(true, 0x1000040u, (byte)1)]
    [InlineData(true, 0x1000000u, (byte)1)]
    [InlineData(true, 0x1000040u, (byte)3)]
    [InlineData(true, 0x40u, (byte)1)]
    public void AuthoredMagicStagesUseNativeIntegerOrderAndPhaseOwners(bool enabled, uint statuses, byte attackFlags)
    {
        NativeBattleRandomState initial = NativeBattleRandomState.ForecastPhase(53);
        NativeBattleRandomState next = initial.Draw(out byte random);
        BattleDefinition definition = new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamageStages = enabled ? new(7, new(2, 3), 1, null) : null,
            InitialRandom = initial,
            Combatants = [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1, Magic = 47 },
                new() { Id = "target", Name = "Target", MaximumHp = 10000, CurrentHp = 10000, Spirit = 65, NativeStatus1 = statuses }
            ]
        };
        BattleSession session = new(definition, BattleAtbMode.Normal);
        BattleSession resumed = session.ForkForContinuation();
        BattleNativeAction spell = Action(2, attackFlags) with { Command = 2, Power = 21 };
        int spirit = (statuses & 0x1000000) != 0 ? enabled ? 32 : 0 : 65;
        int expected = ((random % 33 + 240) * ((21 * ((265 - spirit) * (21 + 47) / 4)) >> (enabled ? 7 : 8))) >> 8;
        bool shell = (statuses & 0x40) != 0 && (attackFlags & 3) == 1;
        if (shell)
        {
            expected = enabled ? (expected >> 2) * 3 : expected >> 1;
        }
        NativeBattleContactPacket contact = Resolve(session, spell);
        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(shell, (contact.Primary.Flags2 & 0x20) != 0);
        Assert.Equal(10000 - expected, session.Combatants[1].CurrentHp);
        Assert.Equal(contact, Resolve(resumed, spell));
        Assert.Equal(next.Indexes.ToArray(), resumed.Capture().Random!.Indexes.ToArray());
        Assert.Equal(definition.NativeDamageStages, resumed.Capture().Definition.NativeDamageStages);
    }

    [Theory]
    [InlineData(28, null, 3)]
    [InlineData(28, 2, 2)]
    [InlineData(243, 2, 2)]
    [InlineData(8, 2, 1)]
    public void DarksideStageUsesBothOriginalCommandBytes(byte command, int? multiplier, int expectedMultiplier)
    {
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamageStages = multiplier is int value ? new(null, null, null, value) : null,
            Combatants = [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1 },
                new() { Id = "target", Name = "Target", MaximumHp = 2000, CurrentHp = 2000 }
            ]
        }, BattleAtbMode.Normal);
        BattleNativeAction action = Action(27, 3) with { Command = command, Hit = 0 };
        NativeBattleContactPacket contact = Resolve(session, action);
        Assert.Equal(200 * expectedMultiplier, contact.Primary.PresentedAmount);
        Assert.Equal(2000 - 200 * expectedMultiplier, session.Combatants[1].CurrentHp);
    }

    [Theory]
    [InlineData(false, 0x20u, 101)]
    [InlineData(true, 0x20u, 150)]
    [InlineData(true, 0u, 203)]
    public void ProtectStageShiftsBeforeMultiplyingAndKeepsItsPhysicalFlag(bool enabled, uint statuses, int expected)
    {
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamageStages = enabled ? new(null, null, null, null, new(2, 3)) : null,
            Combatants = [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1 },
                new() { Id = "target", Name = "Target", MaximumHp = 800, CurrentHp = 407, NativeStatus1 = statuses }
            ]
        }, BattleAtbMode.Normal);
        BattleSession resumed = session.ForkForContinuation();
        BattleNativeAction action = Action(7, 0) with { Power = 8 };
        NativeBattleContactPacket contact = Resolve(session, action);
        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(407 - expected, session.Combatants[1].CurrentHp);
        Assert.Equal(statuses != 0, (contact.Primary.Flags2 & 0x10) != 0);
        Assert.Equal(contact, Resolve(resumed, action));
    }

    [Theory]
    [InlineData((byte)1, (byte)128, 0u, false)]
    [InlineData((byte)1, (byte)0, 0x4000000u, true)]
    [InlineData((byte)2, (byte)128, 0u, false)]
    [InlineData((byte)2, (byte)0, 0x4000000u, true)]
    public void ForecastImmunityBypassUsesStatusMaskInsteadOfAttackFlagBitSeven(byte attackType, byte attackFlags, uint statuses, bool bypass)
    {
        BattleNativeAction native = Action(attackType, attackFlags) with { Power = 20, Statuses1 = statuses };
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1, Attack = 40, Magic = 40, NativeAttack = native },
                new() { Id = "target", Name = "Target", MaximumHp = 1_000, CurrentHp = 1_000, NativeStatus0 = 4 }
            ]
        }, BattleAtbMode.Normal);
        BattleCombatant actor = session.Combatants.Single(item => item.Id == "actor");
        BattleCombatant target = session.Combatants.Single(item => item.Id == "target");
        string method = attackType == 1 ? "ForecastPhysical" : "ForecastMagic";
        object?[] arguments = attackType == 1 ? [actor, target] : [actor, target, native, 1, null];

        BattleDamageForecast forecast = (BattleDamageForecast)typeof(BattleSession).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(session, arguments)!;

        if (bypass)
        {
            Assert.True(forecast.ExpectedDamage > 0);
        }
        else
        {
            Assert.Equal(0, forecast.ExpectedDamage);
        }
    }

    [Theory]
    [InlineData(0u, 0u, (ushort)0, (byte)0, 200, false)]
    [InlineData(0u, 0x20u, (ushort)0, (byte)0, 100, false)]
    [InlineData(0u, 0u, (ushort)0x40, (byte)0, 100, false)]
    [InlineData(0u, 0u, (ushort)0, (byte)255, 400, false)]
    [InlineData(0x10000u, 0u, (ushort)0, (byte)0, 0, true)]
    public void Physical_current_hp_fraction_preserves_modifiers_and_original_fraction_immunity_receipt(uint nativeFlags, uint battleStatuses, ushort savedStatuses, byte critical, int expectedDamage, bool failed)
    {
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1, Attack = 1, Luck = 0, MaximumHp = 1000, CurrentHp = 1000 },
                new() { Id = "target", Name = "Target", MaximumHp = 800, CurrentHp = 401, Defense = 255, NativeCombatantFlags = nativeFlags, NativeStatus0 = savedStatuses, NativeStatus1 = battleStatuses }
            ]
        }, BattleAtbMode.Normal);
        BattleNativeAction action = Action(7, 0) with { Power = 8, Critical = critical };
        NativeBattleContactPacket packet = Resolve(session, action);
        Assert.Equal(expectedDamage, packet.Primary.PresentedAmount);
        Assert.Equal(401 - expectedDamage, session.Combatants.Single(actor => actor.Id == "target").CurrentHp);
        Assert.Equal(failed, (packet.Primary.HitFlags & 4) != 0);
    }

    private static BattleSession FixedRecoverySession(bool playerActor, BattleNativePlayerStatRules? rules, bool zombie)
    {
        return new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = playerActor, ModelId = 1, MaximumHp = 1_000, CurrentHp = 900, NativePlayerStatRules = rules },
                new() { Id = "target", Name = "Target", IsPlayer = !playerActor, ModelId = 1, MaximumHp = 800, CurrentHp = 400, NativeStatus0 = zombie ? (ushort)0x40 : (ushort)0 }
            ]
        }, BattleAtbMode.Normal);
    }

    [Theory]
    [InlineData(1, 9, 0x40, true, 200)]
    [InlineData(1, 9, 0x40, false, 100)]
    [InlineData(0, 9, 0x40, true, 100)]
    [InlineData(1, 8, 0x40, true, 100)]
    [InlineData(1, 9, 0, true, 200)]
    public void WeaponRuleBypassesOnlyThePhysicalZombieReduction(int character, int weapon, ushort targetStatus, bool enabled, int expected)
    {
        BattleSession session = WeaponContactSession(character, weapon, targetStatus, enabled ? new([new(1, 9)], null) : null);
        BattleNativeAction action = Action(7, 0) with { Power = 8, Critical = 0 };
        Assert.Equal(expected, Resolve(session, action).Primary.PresentedAmount);
    }

    [Theory]
    [InlineData(5, 27, 4, 10, true)]
    [InlineData(5, 27, 4, 9, false)]
    [InlineData(5, 27, 2, 10, false)]
    [InlineData(5, 26, 4, 10, false)]
    [InlineData(4, 27, 4, 10, false)]
    public void WeaponMagicRuleChecksSourceAndRawPowerBeforeSettingContactStatusChance(int character, int weapon, byte command, byte power, bool matched)
    {
        const uint blind = 8;
        NativeBattleWeaponDamageRules rules = new(null, [new(new(5, 27), 18, Command: 4, MinimumPower: 10, StatusChance: 254)]);
        BattleNativeAction action = Action(2, 0) with { Command = command, Power = power, Statuses0 = (ushort)blind };
        BattleSession selected = WeaponContactSession(character, weapon, 0, rules, targetHp: 10000);
        BattleSession equivalent = WeaponContactSession(character, weapon, 0, null, targetHp: 10000);
        BattleNativeAction final = matched ? action with { Power = (byte)(power + 18), StatusAttack = 254 } : action;
        Assert.Equal(Resolve(equivalent, final), Resolve(selected, action));
        Assert.Equal(matched, (selected.Combatants[1].NativeStatus0 & blind) != 0);
        Assert.Equal(equivalent.Capture().Random!.Indexes.ToArray(), selected.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData(0, 3, 8, 2, 251, 9)]
    [InlineData(0, 6, 8, 2, 251, 12)]
    [InlineData(0, 6, 11, 2, 251, 11)]
    [InlineData(0, 6, 8, 1, 253, 8)]
    [InlineData(1, 6, 8, 2, 251, 8)]
    public void TriggerWeaponPowerAppliesOnlyToTheSelectedNativeContact(int character, int weaponId, byte rawPower, short contacts, byte command, byte expected)
    {
        NativeBattleWeaponDamageRules rules = new(null, null, [new(new(0, 3), 251, 8, 9), new(new(0, 6), 251, 8, 12)]);
        BattleSession session = WeaponContactSession(character, weaponId, 0, rules);
        BattleDefinition initial = session.Capture().Definition;
        BattleCombatantDefinition original = initial.Combatants[0];
        BattleNativePlayerStatRules statRules = original.NativePlayerStatRules! with { CharacterRecord = original.NativePlayerStatRules!.CharacterRecord.SetItem(33, rawPower) };
        int hp = statRules.Project([], original.NativeGrowth!).MaximumHp;
        BattleDefinition definition = initial with
        {
            Combatants = [original with { NativeAttack = Action(10, 0) with { Power = rawPower }, NativePlayerStatRules = statRules, MaximumHp = hp, CurrentHp = hp, NativeStatusResistances = statRules.ProjectStatusResistances([]).ToArray() }, initial.Combatants[1]]
        };
        BattleSnapshot snapshot = new BattleSession(definition, BattleAtbMode.Normal).Capture();
        BattleSession restored = BattleSession.Restore(snapshot with { NativeActionScratch = snapshot.NativeActionScratch! with { Action = 1, FinisherPendingE03 = false } });
        BattleCombatant actor = restored.Combatants[0];
        NativeBattleTriggerReceipt receipt = new(new BattlePartyActorModel(new(actor.Id)), 1, contacts, 20, 32);
        var (prepared, timing) = ((BattleNativeAction, short))typeof(BattleSession).GetMethod("PrepareNativeTriggerHit", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(restored, [actor, restored.Combatants[1], (byte)1, receipt])!;
        Assert.Equal((command, expected, (short)20), (prepared.Command, prepared.Power, timing));
    }

    [Theory]
    [InlineData(true, true, 0, 10, 588)]
    [InlineData(false, true, 0, 10, 241)]
    [InlineData(true, false, 0, 10, 241)]
    [InlineData(true, true, 3, 10, 241)]
    [InlineData(true, true, 0, 0, 0)]
    public void AssignedGuardianCurePowerChangesTheFormulaOperand(bool enabled, bool assigned, int actorSlot, int power, int healing)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = assigned ? (ushort)0x80 : (ushort)0 } };
        BattleSession session = new(new BattleDefinition
        {
            NativeDamageStages = enabled ? new(null, null, null, null) { GuardianCurePower = [new(7, 10)] } : null,
            MagicVitals = vitals,
            Combatants = [new() { Id = "actor", Name = "Actor", IsPlayer = true, MagicRecordId = 0, Magic = 36 }, new() { Id = "target", Name = "Target" }]
        }, BattleAtbMode.Normal);
        BattleCombatant caster = session.Combatants[0];
        caster.BindRosterSlot(BattleRosterSlot.Ally(actorSlot));
        int actual = (int)typeof(BattleSession).GetMethod("CalculateNativeCure", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(session, [caster, power, 128])!;
        Assert.Equal(healing, actual);
    }

    [Theory]
    [InlineData(3, 17, 4, 1, 0x08, 0, 56)]
    [InlineData(3, 17, 4, 2, 0x08, 0, 0)]
    [InlineData(3, 17, 4, 1, 0x20, 0, 0)]
    [InlineData(10, 30, 4, 1, 0x08, 0, 36)]
    [InlineData(10, 30, 4, 1, 0x20, 0, 0)]
    [InlineData(2, 12, 21, 32, 0, 0x2000, 18)]
    [InlineData(2, 12, 21, 32, 0, 0, 0)]
    [InlineData(2, 12, 4, 1, 0, 0x2000, 0)]
    public void PhysicalWeaponPowerUsesTheActualTargetClassOrFloatAndTheNativeActionClass(int character, int weapon, int section, byte contactClass, byte targetType, uint targetStatuses, int addition)
    {
        NativeBattleWeaponDamageRules rules = new(null, null)
        {
            PhysicalBasePower =
            [
                new(new(3, 17), 56, ContactClass: 1, TargetEnemyType: NativeEnemyType.Dragon),
                new(new(10, null), 36, ContactClass: 1, TargetEnemyType: NativeEnemyType.Dragon),
                new(new(2, 12), 18, ContactClass: 32, RequiredTargetBattleStatus: 0x2000)
            ]
        };
        BattleNativeAction action = Action(1, 0) with { Command = section == 21 ? (byte)237 : (byte)1, KernelSection = section, Critical = section == 4 ? contactClass : (byte)0, ElementPercent = section == 21 ? contactClass : (byte)0, Power = 12 };
        BattleSession selected = WeaponContactSession(character, weapon, 0, rules, targetHp: 10_000, targetInfo: targetType, targetStatuses: targetStatuses);
        BattleSession equivalent = WeaponContactSession(character, weapon, 0, null, targetHp: 10_000, targetInfo: targetType, targetStatuses: targetStatuses);
        Assert.Equal(Resolve(equivalent, action with { Power = (byte)(action.Power + addition) }), Resolve(selected, action));
        Assert.Equal(equivalent.Capture().Random!.Indexes.ToArray(), selected.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData(253, 0x20, true, 24)]
    [InlineData(243, 0x20, true, 24)]
    [InlineData(251, 0x20, true, 12)]
    [InlineData(253, 0x08, true, 12)]
    [InlineData(253, 0x20, false, 12)]
    public void BeastPowerAppliesOnlyToTheSelectedOrdinaryTriggerRoutes(byte command, byte targetType, bool enabled, int expected)
    {
        NativeBattleWeaponDamageRules? rules = enabled ? new(null, null)
        {
            PhysicalTriggerPower = [new(new(0, 4), 12, Command: 253, TargetEnemyType: NativeEnemyType.Beast), new(new(0, 4), 12, Command: 243, TargetEnemyType: NativeEnemyType.Beast)]
        } : null;
        BattleSession session = WeaponContactSession(0, 4, 0, rules, targetHp: 10_000, targetInfo: targetType);
        BattleNativeAction native = Action(10, 0) with { Command = command, Power = 12 };
        int power = (int)typeof(BattleSession).GetMethod("NativePhysicalFormulaPower", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(session, [session.Combatants[0], session.Combatants[1], native, null, null])!;
        Assert.Equal(expected, power);
    }

    [Theory]
    [InlineData(0, 2, 4, 1, 100, true, true, 150)]
    [InlineData(0, 2, 4, 1, 100, true, false, 125)]
    [InlineData(0, 2, 4, 1, 100, false, true, 125)]
    [InlineData(0, 2, 4, 1, 100, false, false, 100)]
    [InlineData(0, 3, 7, 7, 100, true, true, 175)]
    [InlineData(0, 2, 1, 1, 100, true, true, 125)]
    [InlineData(0, 2, 4, 1, 250, true, true, 44)]
    [InlineData(2, 12, 0, 32, 100, true, true, 150)]
    [InlineData(3, 16, 0, 8, 100, true, true, 150)]
    public void PhysicalElementalAttackMatchesEquippedSourceAndPreservesNativeByteArithmetic(int character, int weapon, ushort junction, byte element, byte percent, bool guardianEnabled, bool weaponEnabled, byte expected)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = junction } };
        BattleDefinition basis = WeaponContactSession(character, weapon, 0, null, targetHp: 10_000).Capture().Definition;
        BattleCombatantDefinition actor = basis.Combatants[0];
        int maximumHp = actor.NativePlayerStatRules!.Project([], actor.NativeGrowth!).MaximumHp;
        actor = actor with { MagicRecordId = 0, MaximumHp = maximumHp, CurrentHp = maximumHp, NativeStatusResistances = actor.NativePlayerStatRules.ProjectStatusResistances([]).ToArray() };
        BattleCombatantDefinition target = basis.Combatants[1] with { ElementDefenses = Enumerable.Repeat(700, 8).ToArray() };
        BattleDefinition definition = basis with { MagicVitals = vitals, Combatants = [actor, target] };
        BattleSession equivalent = new(definition, BattleAtbMode.Normal);
        BattleSession selected = new(definition with
        {
            NativeDamageStages = guardianEnabled ? new(null, null, null, null) { GuardianElementAttack = [new(0, 4, 25), new(1, 2, 25), new(2, 1, 25)] } : null,
            NativeWeaponDamage = weaponEnabled ? new(null, null) { PhysicalElementAttack = [new(new(0, 2), 1, 25), new(new(2, 12), 32, 50), new(new(3, 16), 8, 50)] } : null
        }, BattleAtbMode.Normal);
        equivalent.Combatants[0].BindRosterSlot(BattleRosterSlot.Ally(0));
        selected.Combatants[0].BindRosterSlot(BattleRosterSlot.Ally(0));
        equivalent.Combatants[0].ReprojectNativePlayerStatistics();
        selected.Combatants[0].ReprojectNativePlayerStatistics();
        BattleSession equivalentRestored = BattleSession.Restore(equivalent.Capture());
        BattleSession restored = BattleSession.Restore(selected.Capture());
        BattleNativeAction action = Action(1, 0) with { Command = 1, KernelSection = 4, Critical = 0, Power = 12, Element = element, ElementPercent = percent };
        NativeBattleContactPacket reference = Resolve(equivalent, action with { ElementPercent = expected });
        Assert.True(reference.Primary.PresentedAmount > 0);
        Assert.Equal(reference, Resolve(selected, action));
        Assert.Equal(Resolve(equivalentRestored, action with { ElementPercent = expected }), Resolve(restored, action));
        Assert.Equal(equivalent.Capture().Random!.Indexes.ToArray(), selected.Capture().Random!.Indexes.ToArray());

        MethodInfo prepare = typeof(BattleSession).GetMethod("NativePhysicalElementPercent", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(expected, (byte)prepare.Invoke(selected, [selected.Combatants[0], action, (byte)253])!);
        Assert.Equal(percent, (byte)prepare.Invoke(selected, [selected.Combatants[0], action, (byte)251])!);
        Assert.Equal(percent, (byte)prepare.Invoke(selected, [selected.Combatants[0], action with { KernelSection = 21 }, null])!);
    }

    [Theory]
    [InlineData(0, 0, 0, true, 7)]
    [InlineData(0, 0, 1, true, 7777)]
    [InlineData(255, 4, 1, true, 7)]
    [InlineData(255, 4, 6, true, 777)]
    [InlineData(255, 4, 10, true, 77)]
    [InlineData(255, 0, 0, true, 7777)]
    [InlineData(0, 0, 1, false, 0)]
    public void WeaponRandomBonusRetainsNativeMissPresentationAndCommitsAmount(byte hit, ushort savedStatus, byte rngPhase, bool enabled, int expected)
    {
        BattleDefinition basis = WeaponContactSession(2, 13, savedStatus, null, targetHp: 10_000).Capture().Definition;
        BattleDefinition definition = basis with { InitialRandom = NativeBattleRandomState.ForecastPhase(rngPhase) };
        BattleSession stock = new(definition, BattleAtbMode.Normal);
        BattleSession selected = new(definition with { NativeWeaponDamage = enabled ? new(null, null) { AttackRandomBonus = [new(new(2, 13), [7, 77, 777, 7777])] } : null }, BattleAtbMode.Normal);
        BattleNativeAction action = Action(1, 0) with { Command = 1, KernelSection = 4, Power = 12, Hit = hit };

        NativeBattleContactPacket baseContact = Resolve(stock, action);
        NativeBattleContactPacket contact = Resolve(selected, action);
        int applied = baseContact.Primary.PresentedAmount + expected;
        Assert.Equal(applied, contact.Primary.PresentedAmount);
        Assert.Equal(10_000 - applied, selected.Combatants[1].CurrentHp);
        Assert.Equal(hit == 0 ? 4 : 0, contact.Primary.HitFlags & 4);
        Assert.Equal(baseContact.Primary.HitFlags, contact.Primary.HitFlags);
        Assert.Equal(baseContact.Primary.Sequence, contact.Primary.Sequence);
        NativeBattleRandomState expectedNext = stock.Capture().Random!;
        if (enabled)
        {
            expectedNext = expectedNext.Draw(out _);
        }
        Assert.Equal(expectedNext.Indexes.ToArray(), selected.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData(0, 5, true, true, 672)]
    [InlineData(0, 4, true, true, 899)]
    [InlineData(2, 5, true, true, 899)]
    [InlineData(0, 5, false, true, 449)]
    [InlineData(0, 5, true, false, 899)]
    public void CoveredDamageUsesTheAttackingWeaponAndOriginalIntegerScale(int character, int weapon, bool enabled, bool covered, int expected)
    {
        NativeBattleWeaponDamageRules? rules = enabled ? new(null, null) { CoveredAttackScale = [new(new(0, 5), new(2, 3))] } : null;
        BattleDefinition basis = WeaponContactSession(character, weapon, 0, rules, targetHp: 10_000).Capture().Definition;
        BattleSession session = new(basis with { NativeDamageStages = enabled ? new(null, null, null, null) { CoverScale = new(0, 1) } : null }, BattleAtbMode.Normal);
        BattleNativeAction action = Action(27, 0) with { Command = 1, KernelSection = 4, Power = 9, Hit = 1 };
        BattlePartyActorModel? cover = covered ? new(new("covering-party-member")) : null;
        NativeBattleContactPacket contact = Resolve(session, action, cover);
        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(10_000 - expected, session.Combatants[1].CurrentHp);
        Assert.Equal(covered, contact.Primary.CoverSource is not null);
    }

    [Theory]
    [InlineData(0x02000000u, 2, 0, true, 2697)]
    [InlineData(0x02000000u, 2, 0, false, 4495)]
    [InlineData(0x02000000u, 8, 0, true, 2697)]
    [InlineData(0x02000000u, 8, 0, false, 899)]
    [InlineData(0x10000000u, 249, 1, true, 3596)]
    [InlineData(0x10000000u, 249, 0, true, 899)]
    [InlineData(0x10000000u, 2, 1, true, 899)]
    [InlineData(0x12000000u, 249, 1, true, 2697)]
    [InlineData(0u, 249, 1, true, 899)]
    public void FinalStatusDamageMultiplierUsesOriginalCommandAndActionAndKeepsFirstMatchingBranch(uint status, byte command, ushort actionId, bool enabled, int expected)
    {
        BattleDefinition basis = WeaponContactSession(0, 5, 0, null, targetHp: 10_000).Capture().Definition;
        BattleSession session = new(basis with
        {
            NativeDamageStages = enabled ? new(null, null, null, null) { AngelWingDamageMultiplier = 3, StatusActionDamageMultiplier = new(0x10000000, 249, 1, 4) } : null,
            Combatants = [basis.Combatants[0] with { NativeStatus1 = status }, basis.Combatants[1]]
        }, BattleAtbMode.Normal);
        BattleNativeAction action = Action(27, 0) with { Command = command, KernelSection = command == 249 ? 5 : 1, ActionId = actionId, Power = 9, Hit = 1 };
        Assert.Equal(enabled ? 3 : null, session.ReadDefinition().NativeDamageStages?.AngelWingDamageMultiplier);
        NativeBattleContactPacket contact = Resolve(session, action);
        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(10_000 - expected, session.Combatants[1].CurrentHp);
    }

    [Theory]
    [InlineData(1, 0x40u, 0, 100, 0x4040u, 0, 150)]
    [InlineData(1, 0x4000u, 0, 120, 0x4000u, 0, 120)]
    [InlineData(3, 0x01000000u, 0, 127, 0x02000000u, 0, 177)]
    [InlineData(3, 0xFF000020u, 0, 128, 0x20u, 0, 128)]
    [InlineData(5, 0u, 8, 99, 0u, 24, 99)]
    [InlineData(5, 0u, 16, 110, 0u, 16, 110)]
    [InlineData(5, 0u, 0, 110, 0u, 16, 160)]
    public void WeaponAttackStatusesUseNativeByteAdditionAndSignedChanceBounds(int weapon, uint originalBattle, ushort originalSaved, byte originalChance, uint expectedBattle, ushort expectedSaved, byte expectedChance)
    {
        NativeBattleWeaponAttackStatusRule[] rules = [new(new(0, 1), true, 0x4000, false, 100, 127, 50), new(new(0, 3), true, 0x1000000, true, 100, 127, 50), new(new(0, 5), false, 0x10, false, 100, 127, 50)];
        BattleNativeAction action = Action(1, 0) with { Command = 1, KernelSection = 4, Power = 12, StatusAttack = originalChance, Statuses1 = originalBattle, Statuses0 = originalSaved };
        byte chance = originalChance;
        BattleNativeAction prepared = rules.Single(rule => rule.Equipped.Weapon == weapon).Apply(action, ref chance);
        Assert.Equal((expectedBattle, expectedSaved, expectedChance), (prepared.Statuses1, prepared.Statuses0, chance));

        BattleDefinition basis = WeaponContactSession(0, weapon, 0, null, targetHp: 10_000).Capture().Definition with { NativeStatusRules = new(0, [.. Enumerable.Repeat((byte)99, 14)]) };
        BattleSession equivalent = new(basis, BattleAtbMode.Normal);
        BattleSession selected = new(basis with { NativeWeaponDamage = new(null, null) { AttackStatus = rules } }, BattleAtbMode.Normal);
        Assert.Equal(Resolve(equivalent, prepared), Resolve(selected, action));
        Assert.Equal(equivalent.Capture().Random!.Indexes.ToArray(), selected.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData(7, true, false, 0, 0x0C00, true, 49)]
    [InlineData(8, true, false, 0, 0x0C00, true, 49)]
    [InlineData(20, true, false, 0, 0x0C00, true, 37)]
    [InlineData(7, false, true, 0x8000, 0x0C00, true, 750)]
    [InlineData(8, false, true, 0x8000, 0x0C00, true, 750)]
    [InlineData(8, false, true, 0, 0x0C00, true, 399)]
    [InlineData(8, true, false, 0x8000, 0x0C00, false, 0)]
    [InlineData(20, true, false, 0, 0, false, 0)]
    public void Percentage_contact_orders_immunity_current_or_maximum_hp_and_stacked_enemy_shifts(byte type, bool partySource, bool partyTarget, ushort casterStatus, ushort targetStatus, bool enabled, int expected)
    {
        NativeBattleDamagePreparation? rules = enabled ? new()
        {
            BypassPercentageImmunity = true,
            MaximumHp = [new(7, 0x8000), new(8, 0x8000)],
            Resistance = [new(7, [new(0x0400, 1), new(0x0800, 2)]), new(8, [new(0x0400, 1), new(0x0800, 2)]), new(20, [new(0x0400, 1), new(0x0800, 2)])]
        } : null;
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamagePreparation = rules,
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = partySource, ModelId = 1, MaximumHp = 1000, CurrentHp = 1000, NativeStatus0 = casterStatus },
                new() { Id = "target", Name = "Target", IsPlayer = partyTarget, ModelId = 2, MaximumHp = 1501, CurrentHp = 799, NativeStatus0 = targetStatus, NativeCombatantFlags = 0x10000 }
            ]
        }, BattleAtbMode.Normal);
        BattleSession restored = session.ForkForContinuation();
        NativeBattleContactPacket result = Resolve(session, Action(type, 0) with { Power = 8 }, level: 20);
        Assert.Equal(expected, result.Primary.PresentedAmount);
        Assert.Equal(Math.Max(0, 799 - expected), session.Combatants.Single(actor => actor.Id == "target").CurrentHp);
        Assert.Equal(!enabled, (result.Primary.HitFlags & 4) != 0);
        Assert.Equal(result, Resolve(restored, Action(type, 0) with { Power = 8 }, level: 20));
        Assert.Equal(session.Capture().Random!.Indexes.ToArray(), restored.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData(4, 23, 1, 4, 125)]
    [InlineData(4, 23, 7, 5, 150)]
    [InlineData(5, 27, 7, 5, 175)]
    [InlineData(5, 26, 7, 5, 125)]
    [InlineData(4, 23, 7, 4, 100)]
    [InlineData(4, 23, 3, 4, 100)]
    public void Percentage_weapon_power_uses_the_prepared_record_family_character_equipment_and_exact_power(int character, int weapon, int section, byte power, int expected)
    {
        BattleDefinition basis = WeaponContactSession(character, weapon, 0, null).Capture().Definition;
        BattleSession session = new(basis with
        {
            NativeDamagePreparation = new()
            {
                MagicWeaponPower = [new(new(4, 23), 4, 1)],
                ItemWeaponPower = [new(new(4, 23), 5, 1), new(new(5, 27), 5, 2)]
            }
        }, BattleAtbMode.Normal);
        BattleNativeAction definition = Action(8, 0) with { Power = power, Command = section == 7 ? (byte)4 : (byte)2, KernelSection = section };
        Assert.Equal(expected, Resolve(session, definition).Primary.PresentedAmount);
    }

    [Theory]
    [InlineData(4, 16, 28, 0x02000020u, 32)]
    [InlineData(11, 26, 42, 0x02000020u, 32)]
    [InlineData(11, 22, 36, 0x02000020u, 32)]
    [InlineData(5, 4, 5, 0x0200000Du, 100)]
    [InlineData(1, 4, 5, 0x02000020u, 32)]
    public void Assigned_guardian_operands_keep_upper_status_bytes_and_compose_with_equipped_magic(byte guardian, byte power, byte finalPower, uint finalStatuses, byte finalChance)
    {
        BattleDefinition basis = WeaponContactSession(4, 23, 0, null).Capture().Definition;
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeCharacterVital character = vitals.Records[0];
        vitals.Records[0] = character with { Junction = character.Junction with { GuardianForces = (ushort)(1 << guardian) } };
        BattleSession session = new(basis with
        {
            MagicVitals = vitals,
            Combatants = [basis.Combatants[0] with { MagicRecordId = 0 }, basis.Combatants[1]],
            NativeDamagePreparation = new()
            {
                GuardianMagic = [new(4, 16, 12), new(11, 26, 16), new(11, 22, 14), new(5, 4, BattleStatusLow: 13, StatusAttack: 100)],
                MagicWeaponPower = [new(new(4, 23), 4, 1)]
            }
        }, BattleAtbMode.Normal);
        BattleNativeAction action = Action(8, 0) with { Command = 2, KernelSection = 1, Power = power, Statuses1 = 0x02000020, StatusAttack = 32 };
        NativeBattleRandomState? before = session.Capture().Random;
        var result = ((int Power, BattleNativeAction Action))typeof(BattleSession).GetMethod("PrepareNativeFormulaOperands", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(session, [session.Combatants[0], action])!;
        Assert.Equal(finalPower, result.Power);
        Assert.Equal(finalStatuses, result.Action.Statuses1);
        Assert.Equal(finalChance, result.Action.StatusAttack);
        Assert.Equal(before!.Indexes.ToArray(), session.Capture().Random!.Indexes.ToArray());
    }

    private static BattleSession WeaponContactSession(int character, int weapon, ushort targetStatus, NativeBattleWeaponDamageRules? rules, int targetHp = 401, byte? targetInfo = null, uint targetStatuses = 0)
    {
        return new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeWeaponDamage = rules,
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1, Luck = 0, Attack = 30, Magic = 36, MaximumHp = 1000, CurrentHp = 1000, WeaponId = weapon, NativePlayerStatRules = Rules(0) with { CharacterId = character }, NativeGrowth = new(0, [.. new byte[6]]) },
                new() { Id = "target", Name = "Target", MaximumHp = Math.Max(800, targetHp), CurrentHp = targetHp, Information247 = targetInfo, NativeStatus0 = targetStatus, NativeStatus1 = targetStatuses, NativeStatusResistances = Enumerable.Repeat((byte)100, 40).ToArray() }
            ]
        }, BattleAtbMode.Normal);
    }

    private static BattleNativePlayerStatRules Rules(uint passives)
    {
        byte[] character = new byte[36];
        for (int offset = 12; offset < 36; offset += 4)
        {
            character[offset + 1] = 1;
            character[offset + 2] = 100;
            character[offset + 3] = 1;
        }
        return new(0, 1, character.ToImmutableArray(), new byte[12].ToImmutableArray(), Enumerable.Range(0, 57).Select(_ => new byte[60].ToImmutableArray()).ToImmutableArray(), Enumerable.Range(0, 19).Select(_ => new byte[8].ToImmutableArray()).ToImmutableArray(), new byte[20].ToImmutableArray(), 0, MagicSystemFixture.Create().Definitions) { NativeStatusPassiveFlags = passives };
    }

    private static BattleNativeAction Action(byte attackType, byte attackFlags)
    {
        return new(8, 0, -1, -1) { MagicId = 0, AttackType = attackType, Power = 2, HitCount = 1, AttackFlags = attackFlags, TargetFlags = 0, PowerModifier = 0, LevelModifier = 0, DamagePresentation = 4, Element = 0, ElementPercent = 0, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = 0, RawRecord = [], SupplementalRecord = [] };
    }

    private static NativeBattleContactPacket Resolve(BattleSession session, BattleNativeAction native, BattleModelOwner? coverSource = null, int level = 1)
    {
        BattleCombatant actor = session.Combatants.Single(item => item.Id == "actor");
        BattleCombatant target = session.Combatants.Single(item => item.Id == "target");
        BattleActionPresentation presentation = new(actor.Id, target.Id, BattleActionPhase.Windup, new BattleTargetRequest(new BattleTargetSelection.Explicit([target.IsPlayer ? new BattlePartyActorReference(target.Id) : new BattleEnemyActorReference(target.Id)]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None), BattleAbility.Attack, 0) { NativeAction = native, NativeQueuedCommand = native.Command };
        BattleActionDefinition action = new(BattleAbility.Attack, 0, "Contact", BattleActionEffect.Native, 20, false, Level: level) { NativeAction = native };
        typeof(BattleSession).GetMethod("BeginNativeReactionBatch", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(session, []);
        return (NativeBattleContactPacket)typeof(BattleSession).GetMethod("ResolveInstalledNativeHitWithContact", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(session, [actor, target, presentation, action, native, coverSource, false, null])!;
    }
}
