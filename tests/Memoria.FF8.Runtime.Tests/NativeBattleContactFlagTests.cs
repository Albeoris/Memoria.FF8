using System.Collections.Immutable;
using System.Reflection;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleContactFlagTests
{
    [Theory]
    [InlineData((byte)1, false)]
    [InlineData((byte)2, false)]
    [InlineData((byte)1, true)]
    [InlineData((byte)2, true)]
    public void NativeContactOwnsOnlyNamedAbsoluteImmunityAfterStatusProcessing(byte attackType, bool targetIsPlayer)
    {
        BattleDefinition basis = WeaponContactSession(0, 0, 0, null, targetHp: 10_000).Capture().Definition;
        byte[] resistance = Enumerable.Repeat((byte)100, 40).ToArray();
        resistance[1] = 199;
        resistance[3] = 200;
        resistance[8] = 255;
        BattleCombatantDefinition actor = basis.Combatants[0] with { IsPlayer = !targetIsPlayer };
        BattleCombatantDefinition target = basis.Combatants[1] with { IsPlayer = targetIsPlayer, ModelId = targetIsPlayer ? 3 : 1, NativeStatus0 = 8, NativeStatusResistances = resistance };
        BattleDefinition selected = basis with { Tuning = new() { ShowStatusImmunityFeedback = true }, Combatants = [actor, target] };
        BattleNativeAction attack = Action(attackType, 0) with { Power = 40, StatusAttack = 20, Statuses0 = 10, Statuses1 = 1 };
        BattleSession session = new(selected, BattleAtbMode.Normal);
        BattleSession stock = new(selected with { Tuning = new() }, BattleAtbMode.Normal);

        NativeBattleContactHalf selectedContact = Resolve(session, attack).Primary;
        NativeBattleContactHalf stockContact = Resolve(stock, attack).Primary;

        Assert.Equal((byte)3, selectedContact.ImmuneStatusIndex);
        Assert.Equal(stockContact, selectedContact with { ImmuneStatusIndex = null });
        Assert.Equal(stock.Capture().NativeGlobalRandomCalls, session.Capture().NativeGlobalRandomCalls);
        Assert.DoesNotContain(session.Events, entry => entry.Kind == "StatusImmunityFeedback");
        Assert.Null(Resolve(new BattleSession(selected, BattleAtbMode.Normal), attack with { StatusAttack = 255, Statuses1 = 0 }).Primary.ImmuneStatusIndex);
    }

    [Fact]
    public void ImmunityNamesSkipUnnamedBitsAndUseNativeMiscAndMagicSlots()
    {
        byte[] resistances = Enumerable.Repeat((byte)200, 40).ToArray();
        Assert.Equal((byte)32, NativeBattleStatusImmunity.Select(resistances, 0x80, (1u << 20) | (1u << 24), 1));
        Assert.Null(NativeBattleStatusImmunity.Select(resistances, 0x80, 1u << 20, 1));
        Assert.Equal(125, NativeBattleStatusImmunity.MiscNameIndex(0));
        Assert.Equal(87, NativeBattleStatusImmunity.MiscNameIndex(22));
        Assert.Null(NativeBattleStatusImmunity.MiscNameIndex(23));
        Assert.Equal(124, NativeBattleStatusImmunity.MiscNameIndex(24));
    }

    [Theory]
    [InlineData((byte)1)]
    [InlineData((byte)2)]
    public void MultiElementContactUsesTheMeanDefenseWithOneRounding(byte attackType)
    {
        BattleDefinition basis = WeaponContactSession(0, 0, 0, null, targetHp: 10_000).Capture().Definition;
        BattleCombatantDefinition actor = basis.Combatants[0];
        BattleCombatantDefinition target = basis.Combatants[1] with { ElementDefenses = [1000, 701, 850, 800, 800, 800, 800, 800] };
        BattleDefinition chosen = basis with { NativeDamageStages = new(null, null, null, null) { AverageElementDefense = true }, Combatants = [actor, target] };
        BattleNativeAction attack = Action(attackType, 0) with { Power = 40, Element = 3, ElementPercent = 100, Hit = 255, Critical = 0 };
        BattleSession session = new(chosen, BattleAtbMode.Normal);
        BattleSession reference = new(chosen with { NativeDamageStages = null }, BattleAtbMode.Normal);
        Assert.Equal(Resolve(reference, attack with { Element = 4 }).Primary.PresentedAmount, Resolve(session, attack).Primary.PresentedAmount);
    }

    [Fact]
    public void SelectedCommonFormulasKeepIntegerStagesBeforeVariance()
    {
        Assert.Equal(93, NativeBattleDamage.Physical(36, 44, 13, 30, defenseBase: 285));
        Assert.Equal(76, NativeBattleDamage.Magic(28, 62, 6, 30, false, defenseBase: 285, doubleCasterStat: true));
        Assert.Equal(38, NativeBattleDamage.Magic(28, 62, 6, 30, true, defenseBase: 285, doubleCasterStat: true));
        Assert.Equal(42, NativeBattleDamage.Magic(28, 62, 6, 30, false));
    }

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
    [InlineData(65_535, 65_535)]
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
    [InlineData((byte)253, (short)25, (byte)255, (byte)0, true, 4, 256, false)]
    [InlineData((byte)253, (short)0, (byte)255, (byte)255, true, 4, 410, false)]
    [InlineData((byte)248, (short)25, (byte)255, (byte)255, true, 4, 410, false)]
    [InlineData((byte)251, (short)1, (byte)255, (byte)255, true, 4, 512, false)]
    [InlineData((byte)243, (short)25, (byte)255, (byte)255, true, 4, 410, false)]
    [InlineData((byte)253, (short)25, (byte)0, (byte)0, true, 4, 256, true)]
    [InlineData((byte)253, (short)25, (byte)0, (byte)255, false, 2, 256, false)]
    public void GunbladeSharedPhysicalRollsAccuracyAndCriticalBeforeIntegerDamage(byte command, short timing, byte hit, byte critical, bool enabled, int timingBase, int criticalScale, bool missed)
    {
        NativeBattleRandomState initial = NativeBattleRandomState.ForecastPhase(53);
        BattleDefinition definition = new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamageStages = enabled ? new(null, null, null, null) { GunbladeSharedPhysical = new(4, 410), SharedPhysicalAuraRandomBase = 300 } : null,
            InitialRandom = initial,
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 0, Attack = 41, NativeStatus1 = 0x100 },
                new() { Id = "target", Name = "Target", MaximumHp = 10000, CurrentHp = 10000, Defense = 47 }
            ]
        };
        BattleSession session = new(definition, BattleAtbMode.Normal);
        BattleSession resumed = session.ForkForContinuation();
        BattleNativeAction attack = Action(10, 0) with { Command = command, Power = 17, Hit = hit, Critical = critical };
        if (enabled)
        {
            initial = initial.Draw(out _);
        }
        byte hitFlags = (byte)((timing >= 20 || enabled && !missed && critical != 0 ? 2 : 0) | (missed ? 4 : 0));
        int expected = 0;
        if (!missed)
        {
            initial = initial.Draw(out byte roll);
            int accumulator = 4 * 17 * ((265 - 47) * (41 + 41 * 41 / 16) / 256) / 128;
            int result = (roll % 33 + (enabled ? 300 : 240)) * (timing / 20 + timingBase) * accumulator / 256;
            expected = (result * criticalScale >> 8) * (command == 243 ? 3 : 1);
        }

        NativeBattleContactPacket contact = Resolve(session, attack, timing: timing);

        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(hitFlags, contact.Primary.HitFlags & 6);
        Assert.Equal(10000 - expected, session.Combatants[1].CurrentHp);
        Assert.Equal(contact, Resolve(resumed, attack, timing: timing));
        Assert.Equal(initial.Indexes.ToArray(), resumed.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData(null, null, false, 0, 2)]
    [InlineData(1, null, false, 23, 2)]
    [InlineData(null, 4, false, 0, 4)]
    [InlineData(1, 4, false, 23, 4)]
    [InlineData(1, 4, true, 0, 5)]
    public void LegacyGunbladeClausesApplyOnlyWhenTheirDispatcherIsReached(int? vitalityShift, int? timingOperand, bool redirected, int vitality, int timingBase)
    {
        NativeBattleRandomState initial = NativeBattleRandomState.ForecastPhase(53);
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamageStages = new(null, null, null, null)
            {
                GunbladeSharedPhysical = redirected ? new(5, 410) : null,
                LegacyGunbladeVitalityShift = vitalityShift,
                LegacyGunbladeTimingBase = timingOperand
            },
            InitialRandom = initial,
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 0, Attack = 41 },
                new() { Id = "target", Name = "Target", MaximumHp = 10000, CurrentHp = 10000, Defense = 47, NativeStatus1 = 0x1000000 }
            ]
        }, BattleAtbMode.Normal);
        BattleSession resumed = session.ForkForContinuation();
        BattleNativeAction attack = Action(10, 0) with { Command = 253, Power = 17 };
        if (redirected)
        {
            initial = initial.Draw(out _);
        }
        NativeBattleRandomState expectedNext = initial.Draw(out byte roll);
        int accumulator = 4 * 17 * ((265 - vitality) * (41 + 41 * 41 / 16) / 256) / 128;
        int expected = (roll % 33 + 240) * (1 + timingBase) * accumulator / 256;

        NativeBattleContactPacket contact = Resolve(session, attack, timing: 25);

        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(10000 - expected, session.Combatants[1].CurrentHp);
        Assert.Equal(contact, Resolve(resumed, attack, timing: 25));
        Assert.Equal(expectedNext.Indexes.ToArray(), resumed.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData(8, 10, true, true, 16)]
    [InlineData(8, 8, false, true, 8)]
    [InlineData(8, 8, true, false, 8)]
    [InlineData(7, 8, true, true, 0)]
    public void WeaponSetupPowerUsesTheSavedWeaponAndAddsBothConditions(byte savedWeapon, int displayWeapon, bool doom, bool lowHP, int addition)
    {
        NativeBattleRandomState random = NativeBattleRandomState.ForecastPhase(53);
        BattleSession session = new(WeaponSetupDefinition(savedWeapon, displayWeapon, random, doom, lowHP), BattleAtbMode.Normal);
        BattleNativeAction attack = Action(1, 0) with { Command = 1, KernelSection = 4, KernelIndex = displayWeapon, Power = 17 };
        NativeBattleContactPacket contact = Resolve(session, attack);
        _ = random.Draw(out _).Draw(out byte roll);
        int expected = NativeBattleDamage.Physical(41, 47, 17 + addition, roll);
        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(10000 - expected, session.Combatants[1].CurrentHp);
    }

    [Theory]
    [InlineData((byte)0, (byte)0, false, 25, true)]
    [InlineData((byte)0, (byte)0, true, 0, true)]
    [InlineData((byte)0, (byte)0, true, 25, false)]
    [InlineData((byte)1, (byte)0, true, 0, true)]
    [InlineData((byte)1, (byte)0, true, 0, false)]
    [InlineData((byte)3, (byte)0, true, 0, true)]
    [InlineData((byte)7, (byte)0, true, 0, true)]
    [InlineData((byte)1, (byte)1, true, 0, true)]
    public void WeaponTypeRedirectRetainsSharedSelectorAndPriorLegacyTiming(byte ammo, byte step, bool shared, short legacyTiming, bool sameLevel)
    {
        NativeBattleRandomState random = NativeBattleRandomState.ForecastPhase(53);
        BattleDefinition basis = WeaponSetupDefinition(10, 10, random, false, false);
        NativeBattleRetainedMemory memory = basis.NativeRetainedMemory!;
        NativeBattleWeaponSetupMemory weaponMemory = memory.ActionScratch.WeaponSetupMemory! with { ShotAmmo = ammo, ShotStep = step, LastGunbladeTiming = legacyTiming };
        BattleDefinition definition = basis with
        {
            NativeRetainedMemory = memory with { ActionScratch = memory.ActionScratch with { WeaponSetupMemory = weaponMemory } },
            NativeDamageStages = new(null, null, null, null) { GunbladeSharedPhysical = shared ? new(4, 410) : null, LegacyGunbladeTimingBase = 4 },
            Combatants = [basis.Combatants[0], basis.Combatants[1] with { CurrentHp = 2000, Level = sameLevel ? 20 : 19 }]
        };
        BattleSession session = new(definition, BattleAtbMode.Normal);
        BattleSession resumed = session.ForkForContinuation();
        BattleNativeAction attack = Action(1, 0) with { Command = 1, KernelSection = 4, KernelIndex = 10, Power = 17 };
        session.Combatants[1].NativeRemainingHits = 0;
        resumed.Combatants[1].NativeRemainingHits = 0;
        NativeBattleContactPacket contact = Resolve(session, attack);
        int power = sameLevel ? 37 : 17;
        int expected;
        if (!shared)
        {
            random = random.Draw(out byte legacyRoll);
            expected = NativeGunbladeAttack.Damage(41, 47, power, legacyRoll, legacyTiming, 4, 240);
        }
        else
        {
            random = random.Draw(out _);
            if (ammo == 0 && step == 0)
            {
                random = random.Draw(out byte physicalRoll);
                expected = NativeBattleDamage.Physical(41, 47, power, physicalRoll);
            }
            else
            {
                expected = step != 0 || ammo == 7 ? 3 : ammo == 1 ? power * 2000 / 16 : 5000;
            }
        }
        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(contact, Resolve(resumed, attack));
        Assert.Equal(random.Indexes.ToArray(), resumed.Capture().Random!.Indexes.ToArray());
    }

    private static BattleDefinition WeaponSetupDefinition(byte savedWeapon, int displayWeapon, NativeBattleRandomState random, bool doom, bool lowHP)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals.Records[1] = vitals.Records[1] with { Weapon = savedWeapon };
        return new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            MagicVitals = vitals,
            InitialRandom = random,
            NativeWeaponDamage = new(null, null)
            {
                WeaponSetupPower =
                [
                    new(new(1, 8), null, 8, new(0x400, 8), null, null, null),
                    new(new(1, 10), null, null, null, 20, 0, null)
                ]
            },
            WeaponSetupAttackTypes = ImmutableDictionary<byte, byte>.Empty.Add(0, 10),
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", ModelId = 1, MagicRecordId = 1, IsPlayer = true, WeaponId = displayWeapon, Attack = 41, CurrentHp = lowHP ? 249 : 1000, MaximumHp = 1000, Level = 20, NativeStatus1 = doom ? 0x400u : 0 },
                new() { Id = "target", Name = "Target", MaximumHp = 10000, CurrentHp = 10000, Defense = 47, Level = 20 }
            ]
        };
    }

    [Theory]
    [InlineData((byte)0, null, false, 0)]
    [InlineData((byte)2, null, false, 10)]
    [InlineData((byte)6, null, false, 20)]
    [InlineData((byte)2, 9, true, 10)]
    [InlineData((byte)2, 11, true, 0)]
    [InlineData((byte)2, 9, false, 0)]
    public void PartyKnockoutPowerReadsOccupiedAndVacantPhysicalRows(byte vacantKnockouts, int? otherModel, bool otherKo, int bonus)
    {
        NativeBattleRandomState random = NativeBattleRandomState.ForecastPhase(53);
        BattleDefinition basis = WeaponSetupDefinition(0, 0, random, false, false);
        NativeBattleRetainedMemory memory = basis.NativeRetainedMemory!;
        List<BattleCombatantDefinition> roster =
        [
            basis.Combatants[0] with { ModelId = 8, MagicRecordId = null },
            basis.Combatants[1]
        ];
        if (otherModel is int model)
        {
            roster.Insert(1, new() { Id = "other", Name = "Other", ModelId = model, IsPlayer = true, CurrentHp = otherKo ? 0 : 100, NativeStatus0 = otherKo ? (ushort)1 : (ushort)0 });
        }
        BattleDefinition definition = basis with
        {
            NativeRetainedMemory = memory with { ActionScratch = memory.ActionScratch with { WeaponSetupMemory = memory.ActionScratch.WeaponSetupMemory! with { PartySlotKnockouts = vacantKnockouts } } },
            MagicVitals = null,
            Combatants = roster.ToArray(),
            NativeWeaponDamage = new(null, null)
            {
                WeaponSetupPower = [new(null, 8, null, null, null, null, new(10, 10))]
            }
        };
        BattleSession session = new(definition, BattleAtbMode.Normal);
        BattleSession resumed = session.ForkForContinuation();
        BattleNativeAction attack = Action(1, 0) with { Command = 1, KernelSection = 4, KernelIndex = 0, Power = 17 };
        NativeBattleContactPacket contact = Resolve(session, attack);
        _ = random.Draw(out _).Draw(out byte roll);
        Assert.Equal(NativeBattleDamage.Physical(41, 47, 17 + bonus, roll), contact.Primary.PresentedAmount);
        Assert.Equal(contact, Resolve(resumed, attack));
    }

    [Theory]
    [InlineData((byte)128, true, 47)]
    [InlineData((byte)240, true, 47)]
    [InlineData((byte)254, true, 0)]
    [InlineData((byte)127, true, 0)]
    [InlineData((byte)239, false, 0)]
    public void GunbladeDispatchKeepsSignedCommandRangeAligned(byte command, bool enabled, int expectedVitality)
    {
        NativeBattleRandomState initial = NativeBattleRandomState.ForecastPhase(53);
        NativeBattleRandomState expectedNext = initial.Draw(out _).Draw(out byte roll);
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamageStages = enabled ? new(null, null, null, null) { GunbladeSharedPhysical = new(4, 410) } : null,
            InitialRandom = initial,
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1, Attack = 41 },
                new() { Id = "target", Name = "Target", MaximumHp = 10000, CurrentHp = 10000, Defense = 47 }
            ]
        }, BattleAtbMode.Normal);
        BattleSession resumed = session.ForkForContinuation();
        BattleNativeAction attack = Action(36, 0) with { Command = command, Power = 17 };
        int expected = (roll % 33 + 240) * (17 * ((265 - expectedVitality) * (41 + 41 * 41 / 16) / 256) / 16) / 256;

        NativeBattleContactPacket contact = Resolve(session, attack);

        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(contact, Resolve(resumed, attack));
        Assert.Equal(expectedNext.Indexes.ToArray(), resumed.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData((byte)1, true, true, true, 125, 240)]
    [InlineData((byte)9, true, true, true, 125, 240)]
    [InlineData((byte)36, true, true, true, 100, 300)]
    [InlineData((byte)1, false, true, true, 100, 240)]
    [InlineData((byte)1, true, false, true, 100, 240)]
    [InlineData((byte)36, true, true, false, 100, 240)]
    [InlineData((byte)36, false, true, true, 100, 240)]
    public void PartyAuraBoostsPhysicalAccumulatorOrSharedRandomBase(byte type, bool party, bool aura, bool enabled, int expectedPercent, int expectedRandomBase)
    {
        NativeBattleRandomState initial = NativeBattleRandomState.ForecastPhase(53);
        NativeBattleRandomState expectedNext = initial.Draw(out _).Draw(out byte roll);
        BattleDefinition definition = new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamageStages = enabled ? new(null, null, null, null) { PhysicalAuraPowerPercent = 125, SharedPhysicalAuraRandomBase = 300 } : null,
            InitialRandom = initial,
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = party, ModelId = 1, Attack = 41, NativeStatus1 = aura ? 0x100u : 0 },
                new() { Id = "target", Name = "Target", IsPlayer = !party, MaximumHp = 10000, CurrentHp = 10000, Defense = 47 }
            ]
        };
        BattleSession session = new(definition, BattleAtbMode.Normal);
        BattleSession resumed = session.ForkForContinuation();
        BattleNativeAction attack = Action(type, 0) with { Power = 17 };
        int vitality = type == 36 ? 0 : 47;
        int strength = session.Combatants[0].Attack;
        int accumulator = 17 * ((265 - vitality) * (strength + strength * strength / 16) / 256) / 16;
        int expected = (roll % 33 + expectedRandomBase) * (accumulator * expectedPercent / 100) / 256;

        NativeBattleContactPacket contact = Resolve(session, attack);

        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(10000 - expected, session.Combatants[1].CurrentHp);
        Assert.Equal(contact, Resolve(resumed, attack));
        Assert.Equal(expectedNext.Indexes.ToArray(), resumed.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData((byte)1, false)]
    [InlineData((byte)36, false)]
    [InlineData((byte)2, false)]
    [InlineData((byte)11, false)]
    [InlineData((byte)3, false)]
    [InlineData((byte)3, true)]
    public void SelectedVarianceRetainsFormulaOrderAndRandomConsumptionAfterRestore(byte type, bool useHealingStat)
    {
        NativeBattleRandomState initial = NativeBattleRandomState.ForecastPhase(0);
        BattleDefinition definition = new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamageStages = new(null, null, null, null) { DamageVarianceRadius = 10 },
            Tuning = new() { HealingStat = useHealingStat ? new(1, 2, 1, 4, 7) : null },
            InitialRandom = initial,
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1, Attack = 41, Magic = 47, Spirit = 31, Luck = 0 },
                new() { Id = "target", Name = "Target", MaximumHp = 10000, CurrentHp = 5000, Defense = 47, Spirit = 65 }
            ]
        };
        BattleSession session = new(definition, BattleAtbMode.Normal);
        BattleSession resumed = session.ForkForContinuation();
        bool physical = type is 1 or 36;
        NativeBattleRandomState beforeVariance = physical ? initial.Draw(out _) : initial;
        NativeBattleRandomState next = beforeVariance.Draw(out byte roll);
        int numerator = roll % 21 + 246;
        const byte power = 40;
        int expected = type switch
        {
            1 or 36 => power * ((265 - (type == 36 ? 0 : 47)) * (41 + 41 * 41 / 16) / 256) / 16,
            2 => power * ((265 - 65) * (power + 47) / 4) / 256,
            11 => power * ((265 - 65) * power / 8) / 256,
            3 when useHealingStat => -(power * (47 + 2 * 31) / 4 + 7),
            3 => -power * ((power + 47) / 2),
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
        BattleNativeAction attack = Action(type, physical ? (byte)0 : (byte)1) with { Power = power };
        NativeBattleContactPacket contact = Resolve(session, attack);
        Assert.Equal(5000 - expected * numerator / 256, session.Combatants[1].CurrentHp);
        Assert.Equal(contact, Resolve(resumed, attack));
        Assert.Equal(next.Indexes.ToArray(), resumed.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData((byte)1, 5, (byte)0x10, -1111)]
    [InlineData((byte)1, 5, (byte)0x10, 120)]
    [InlineData((byte)2, 6, (byte)0x20, -1111)]
    [InlineData((byte)2, 6, (byte)0x20, 120)]
    public void BarrierChargesExpireAfterLastReducedHitAndSurviveRestore(byte type, int bit, byte flash, short duration)
    {
        uint mask = 1u << bit;
        BattleDefinition definition = new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamageStages = new(null, null, null, null) { BarrierLimits = new(3, 3, 1) },
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1, Attack = 41, Magic = 47 },
                new() { Id = "target", Name = "Target", MaximumHp = 10000, CurrentHp = 10000, Defense = 47, Spirit = 65, NativeStatus1 = mask }
            ]
        };
        BattleSession session = new(definition, BattleAtbMode.Normal);
        BattleSession unlimited = new(definition with { NativeDamageStages = null }, BattleAtbMode.Normal);
        BattleNativeAction attack = Action(type, type == 1 ? (byte)0 : (byte)1) with { Power = 30, HitCount = 3 };
        BattleCombatant target = session.Combatants[1];
        target.NativeStatusTimers[bit] = duration;
        NativeBattleContactPacket first = Resolve(session, attack);
        Assert.False(first.Primary.BrokeBarrier);
        Assert.Equal(Resolve(unlimited, attack).Primary.PresentedAmount, first.Primary.PresentedAmount);

        target.NativeStatus1 |= mask;
        target.NativeStatusTimers[bit] = duration;
        BattleSession resumed = session.ForkForContinuation();
        for (int hit = 2; hit <= 3; hit++)
        {
            NativeBattleContactPacket packet = Resolve(session, attack);
            Assert.Equal(Resolve(unlimited, attack).Primary.PresentedAmount, packet.Primary.PresentedAmount);
            Assert.Equal(flash, packet.Primary.Flags2 & 0x30);
            Assert.Equal(hit == 3, packet.Primary.BrokeBarrier);
            Assert.Equal(hit == 3 ? 0u : mask, target.NativeStatus1 & mask);
            Assert.Equal(packet, Resolve(resumed, attack));
        }
        Assert.Equal(-1111, target.NativeStatusTimers[bit]);
        Assert.Equal(default, target.NativeBarrierHits);
        Assert.True(Resolve(session, attack).Primary.PresentedAmount > Resolve(unlimited, attack).Primary.PresentedAmount);
        Assert.Equal(session.Capture().Random!.Indexes.ToArray(), unlimited.Capture().Random!.Indexes.ToArray());
        target.NativeStatus1 |= mask;
        Assert.False(Resolve(session, attack).Primary.BrokeBarrier);
        Assert.NotEqual(default, target.NativeBarrierHits);
        target.NativeStatus1 &= ~mask;
        Assert.Equal(default, target.NativeBarrierHits);
    }

    [Theory]
    [InlineData(null, 4325)]
    [InlineData(2, 1730)]
    public void KamikazeScalesMaximumHpRatherThanCurrentHp(int? multiplier, int expected)
    {
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamageStages = multiplier is null ? null : new(null, null, null, null) { KamikazeMaxHpMultiplier = multiplier },
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 1, MaximumHp = 865, CurrentHp = 201 },
                new() { Id = "target", Name = "Target", MaximumHp = 10000, CurrentHp = 10000 }
            ]
        }, BattleAtbMode.Normal);
        BattleSession resumed = session.ForkForContinuation();
        BattleNativeAction attack = Action(18, 8);

        NativeBattleContactPacket contact = Resolve(session, attack);

        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(10000 - expected, session.Combatants[1].CurrentHp);
        Assert.Equal(contact, Resolve(resumed, attack));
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
        var (prepared, timing) = ((BattleNativeAction, short))typeof(BattleSession).GetMethod("PrepareNativeTriggerHit", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(restored, [actor, restored.Combatants[1], (byte)1, receipt, false])!;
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

    [Theory]
    [InlineData(true, 0, 237, 21, 16, 20, 26)]
    [InlineData(true, 0, 237, 21, 24, 20, 26)]
    [InlineData(true, 0, 237, 21, 8, 20, 20)]
    [InlineData(false, 0, 237, 21, 16, 20, 20)]
    [InlineData(true, 3, 237, 21, 16, 20, 20)]
    [InlineData(true, 0, 2, 1, 16, 20, 20)]
    [InlineData(true, 0, 237, 21, 16, 255, 261)]
    public void AssignedGuardianPowerChecksTheRequestSourceAndKeepsTheNativeIntegerOperand(bool assigned, int actorSlot, byte command, int section, byte element, byte power, int expected)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = assigned ? (ushort)0x800 : (ushort)0 } };
        BattleDefinition basis = WeaponContactSession(2, 12, 0, null, targetHp: 10_000).Capture().Definition;
        BattleCombatantDefinition actor = basis.Combatants[0] with { MagicRecordId = 0 };
        BattleDefinition definition = basis with { MagicVitals = vitals, Combatants = [actor, basis.Combatants[1]] };
        BattleSession selected = new(definition with { NativeDamageStages = new(null, null, null, null) { GuardianActionPower = [new(11, 237, 21, 16, 6)] } }, BattleAtbMode.Normal);
        selected.Combatants[0].BindRosterSlot(BattleRosterSlot.Ally(actorSlot));
        BattleNativeAction action = Action(2, 1) with { Command = command, KernelSection = section, Element = element, Power = power };
        MethodInfo prepare = typeof(BattleSession).GetMethod("PrepareNativeFormulaOperands", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var (actual, prepared) = ((int Power, BattleNativeAction Action))prepare.Invoke(selected, [selected.Combatants[0], action])!;
        Assert.Equal(expected, actual);
        Assert.Equal(action, prepared);
        if (expected <= byte.MaxValue)
        {
            BattleSession equivalent = new(definition, BattleAtbMode.Normal);
            Assert.Equal(Resolve(equivalent, action with { Power = (byte)expected }), Resolve(selected, action));
        }
    }

    [Theory]
    [InlineData(3, false, 0x8000u, 4, 33, true, 4, 33, 4, 0x8000u)]
    [InlineData(4, false, 0x8000u, 4, 33, false, 4, 33, 0, 0x1000u)]
    [InlineData(5, true, 0x8800u, 1, 254, false, 50, 3, 1, 0x8800u)]
    [InlineData(5, false, 0x8800u, 1, 254, false, 4, 254, 1, 0x8800u)]
    public void Shared_magic_dispatch_preserves_word_owners_and_cardinal_chance_wrap(int assigned, bool cardinal, uint battleStatuses, ushort savedStatuses, byte chance, bool ignoreSpirit, int power, byte finalChance, ushort finalSaved, uint finalBattle)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeCharacterVital character = vitals.Records[0];
        vitals.Records[0] = character with { Junction = character.Junction with { GuardianForces = (ushort)(1 << assigned) } };
        BattleDefinition basis = WeaponContactSession(4, cardinal ? 22 : 23, 0, null).Capture().Definition;
        BattleSession session = new(basis with
        {
            MagicVitals = vitals,
            Combatants = [basis.Combatants[0] with { MagicRecordId = 0 }, basis.Combatants[1]],
            NativeDamagePreparation = new() { MagicDispatch = new(3, 4, 0x10), DeathMagicWeapon = new(new(4, 22), 50, 5) }
        }, BattleAtbMode.Normal);
        var native = Action(2, 0) with { Statuses1 = battleStatuses, Statuses0 = savedStatuses, StatusAttack = chance };
        var result = Assert.IsType<(int Power, BattleNativeAction Action, bool IgnoreSpirit)>(DetachedExpandedAiFixture.InvokeBattle(session, "PrepareSharedMagicDispatch", session.Combatants[0], native, 4, session.Combatants[1].CurrentHp, session.Combatants[1].MaximumHp));
        Assert.Equal((power, ignoreSpirit, finalChance, finalSaved, finalBattle), (result.Power, result.IgnoreSpirit, result.Action.StatusAttack, result.Action.Statuses0, result.Action.Statuses1));
    }

    [Theory]
    [InlineData(0, 6, 0, 15, 16, 11, 9198)]
    [InlineData(0, 6, 0x10000000u, 15, 16, 11, 11496)]
    [InlineData(0, 6, 0x12000000u, 15, 16, 11, 9198)]
    [InlineData(0, 5, 0, 15, 16, 11, 3198)]
    [InlineData(0, 6, 0, 8, 16, 11, 4599)]
    [InlineData(0, 6, 0, 15, 2, 11, 4599)]
    public void Missing_hp_magic_runs_before_weapon_math_and_before_status_and_guardian_scales(int characterId, int weapon, uint statuses, byte command, byte element, int guardian, int expected)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeCharacterVital character = vitals.Records[0];
        vitals.Records[0] = character with { Junction = character.Junction with { GuardianForces = (ushort)(1 << guardian) } };
        BattleDefinition basis = WeaponContactSession(characterId, weapon, 0, null).Capture().Definition;
        BattleSession session = new(basis with
        {
            MagicVitals = vitals,
            Combatants = [basis.Combatants[0] with { MagicRecordId = 0, CurrentHp = 401, NativeStatus1 = statuses }, basis.Combatants[1]],
            NativeDamagePreparation = new()
            {
                MissingHpMagic = new(7, 1000, new(0, 6), 3000),
                MagicBaseScale = new(0x10000000u, 0x02000000u, 5, 2, 11, 15, 16, 2, true)
            }
        }, BattleAtbMode.Normal);
        var native = Action(2, 0) with { Command = command, Element = element };
        int result = Assert.IsType<int>(DetachedExpandedAiFixture.InvokeBattle(session, "CalculateSharedMagicFormula", session.Combatants[0], native, 100, 99, 7, 20, 33));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(false, 299)]
    [InlineData(true, 599)]
    public void Missing_hp_magic_contact_consumes_one_roll_and_turned_on_base_stage_skips_original_enemy_half(bool scale, int expected)
    {
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeDamagePreparation = new()
            {
                MissingHpMagic = new(7, 1000, new(0, 6), 3000),
                MagicBaseScale = scale ? new(0x10000000u, 0x02000000u, 5, 2, 11, 15, 16, 2, true) : null
            },
            Combatants =
            [
                new() { Id = "target", Name = "Target", IsPlayer = true, MaximumHp = 1600, CurrentHp = 1600 },
                new() { Id = "actor", Name = "Actor", MaximumHp = 1000, CurrentHp = 401 }
            ]
        }, BattleAtbMode.Normal);
        BattleNativeAction attack = Action(2, 0) with { Power = 7 };
        NativeBattleRandomState? before = session.Capture().Random;
        NativeBattleContactPacket amount = Resolve(session, attack);
        Assert.Equal(expected, amount.Primary.PresentedAmount);
        Assert.Equal(1600 - expected, session.Combatants[0].CurrentHp);
        Assert.Equal(before!.Draw(out _).Indexes.ToArray(), session.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData(1, 0x40, 0u, 200)]
    [InlineData(128, 0x40, 0u, 200)]
    [InlineData(2, 0x40, 0u, 100)]
    [InlineData(1, 0, 0u, 100)]
    [InlineData(1, 0x40, 0x80000u, 25)]
    [InlineData(0, 0, 0x80000u, 25)]
    public void Zombie_weakness_respects_effective_element_and_guard_skips_the_elemental_branch(byte element, ushort savedStatuses, uint battleStatuses, int expected)
    {
        BattleDefinition source = WeaponContactSession(0, 6, savedStatuses, null, targetStatuses: battleStatuses).Capture().Definition;
        BattleSession session = new(source with { NativeDamagePreparation = new() { ZombieMagic = new(129, 700, 0x80000, 1) } }, BattleAtbMode.Normal);
        int damage = Assert.IsType<int>(DetachedExpandedAiFixture.InvokeBattle(session, "ApplySharedMagicTargetDefense", session.Combatants[1], Action(2, 1) with { Element = element }, 100, battleStatuses));
        Assert.Equal(expected, damage);
    }

    [Theory]
    [InlineData(21, 4, 4, 20, false, 200)]
    [InlineData(21, 4, 4, 20, true, 400)]
    [InlineData(32, 4, 4, 20, true, 500)]
    [InlineData(32, 3, 5, 26, true, 400)]
    [InlineData(32, 3, 5, 27, true, 300)]
    [InlineData(32, 4, 5, 26, true, 400)]
    public void Native_recovery_scopes_shell_removal_and_equipped_power_to_their_own_formulas(byte type, byte power, int character, int weapon, bool enabled, int expected)
    {
        BattleDefinition source = WeaponContactSession(character, weapon, 0, null).Capture().Definition;
        BattleSession session = new(source with
        {
            NativeDamagePreparation = enabled ? new() { IgnoreCurativeShell = true, PercentageHealingWeapons = [new(new(4, 20), 4, 1), new(new(5, 26), 3, 1)] } : null,
            Combatants = [source.Combatants[0], source.Combatants[1] with { CurrentHp = 400, MaximumHp = 1600, NativeStatus1 = 0x40 }]
        }, BattleAtbMode.Normal);
        BattleNativeAction action = Action(type, 1) with { Command = 2, Power = power };
        NativeBattleContactPacket contact = Resolve(session, action);
        Assert.Equal(400 + expected, session.Combatants[1].CurrentHp);
        Assert.Equal(type == 21 && !enabled, (contact.Primary.Flags2 & 0x20) != 0);
    }

    [Theory]
    [InlineData(2, 14, 1, 1234999u, 1851)]
    [InlineData(2, 14, 1, 8000000u, 10000)]
    [InlineData(2, 13, 1, 8000000u, 8000)]
    [InlineData(2, 14, 2, 1234999u, 2468)]
    [InlineData(3, 14, 1, 1234999u, 1234)]
    public void Elapsed_magic_applies_exeter_scaling_only_after_the_native_product(int character, int weapon, int power, uint counter, int expected)
    {
        BattleDefinition basis = WeaponContactSession(character, weapon, 0, null).Capture().Definition;
        BattleSession session = new(basis with { NativeDamagePreparation = new() { ElapsedMagicWeapon = new(new(2, 14), 1, 3, 1, 10000) } }, BattleAtbMode.Normal);
        Assert.Equal(expected, DetachedExpandedAiFixture.InvokeBattle(session, "CalculateElapsedMagicDamage", session.Combatants[0], power, counter));
    }

    [Theory]
    [InlineData(15, 15, 250, 30, 200)]
    [InlineData(16, 15, 250, 30, 300)]
    [InlineData(17, 15, 250, 30, 400)]
    [InlineData(18, 15, 250, 30, 500)]
    [InlineData(14, 15, 250, 30, 100)]
    [InlineData(18, 2, 250, 30, 100)]
    [InlineData(18, 15, 251, 30, 100)]
    [InlineData(18, 15, 250, 29, 100)]
    public void Laser_Eye_reads_the_saved_Quistis_weapon_even_when_Quistis_is_not_in_the_battle(byte weapon, byte command, byte status, int targetLevel, int expected)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals.Records[3] = vitals.Records[3] with { Weapon = weapon };
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            MagicVitals = vitals,
            NativeDamagePreparation = new() { LevelMatchedMagic = new(15, 250, 3, 15, [2, 3, 4, 5]) },
            Combatants = [new() { Id = "actor", Name = "Caster", IsPlayer = true, ModelId = 0, Level = 30 }, new() { Id = "target", Name = "Target", Level = targetLevel }]
        }, BattleAtbMode.Normal);
        Assert.Equal(expected, DetachedExpandedAiFixture.InvokeBattle(session, "ApplyNativeLevelMatchedMagicDamage", session.Combatants[0], session.Combatants[1], command, status, 100));
    }

    [Theory]
    [InlineData(false, 99, 1000)]
    [InlineData(true, 99, 2000)]
    [InlineData(true, 100, 4000)]
    public void Fixed_summon_multiplier_retains_the_original_thousand_point_steps(bool enabled, int level, int expected)
    {
        BattleDefinition basis = WeaponContactSession(0, 0, 0, null, targetHp: 12000).Capture().Definition;
        BattleSession session = new(basis with { NativeDamagePreparation = enabled ? new() { FixedSummonMultiplier = 2 } : null }, BattleAtbMode.Normal);
        NativeBattleContactPacket receipt = Resolve(session, Action(29, 0) with { Power = 10 }, level: level);
        Assert.Equal(expected, receipt.Primary.PresentedAmount);
        Assert.Equal(12000 - expected, session.Combatants[1].CurrentHp);
    }

    [Theory]
    [InlineData(16, 16, false, false, 20, false)]
    [InlineData(16, 16, false, true, 20, false)]
    [InlineData(16, 16, true, false, 40, true)]
    [InlineData(16, 16, true, true, 40, false)]
    [InlineData(13, 4, true, true, 10, false)]
    public void Level_change_contact_controls_original_immunity_and_success_text_independently(byte type, byte power, bool ignoreImmunity, bool suppressText, int expectedLevel, bool expectedText)
    {
        ImmutableArray<NativeBattleDrawSlot> drawBand = [new(0, 0), new(0, 0), new(0, 0), new(0, 0)];
        ExpandedEnemyLevelProfile levels = new([.. Enumerable.Repeat(new ExpandedEnemyLevel(1000, [10, 10, 10, 10, 10, 10], 0), 100)], [drawBand, drawBand, drawBand]);
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeMessageSpeed = 0,
            NativeDamagePreparation = new() { IgnoreLevelChangeImmunity = ignoreImmunity, SuppressLevelChangeText = suppressText },
            ExpandedEnemyLevels = ImmutableSortedDictionary<int, ExpandedEnemyLevelProfile>.Empty.Add(2, levels),
            Combatants =
            [
                new() { Id = "actor", Name = "Actor", IsPlayer = true, ModelId = 0 },
                new() { Id = "target", Name = "Target", ModelId = 2, Level = 20, MaximumHp = 1000, CurrentHp = 1000, NativeCombatantFlags = 0x8000 }
            ]
        }, BattleAtbMode.Normal);
        BattleSession restored = session.ForkForContinuation();
        BattleNativeAction action = Action(type, 0) with { Command = type == 16 ? (byte)34 : (byte)33, Power = power, StatusAttack = 255 };
        foreach (BattleSession candidate in new[] { session, restored })
        {
            NativeBattleRandomState before = candidate.Capture().Random!;
            _ = Resolve(candidate, action);
            Assert.Equal(expectedLevel, candidate.Combatants[1].Level);
            Assert.Equal(expectedText, candidate.Events.Any(item => item.LevelChange is not null));
            Assert.Equal(ignoreImmunity, candidate.Events.Any(item => item.Kind == "LevelChanged"));
            Assert.Equal((ignoreImmunity ? before.Draw(out _) : before).Indexes.ToArray(), candidate.Capture().Random!.Indexes.ToArray());
        }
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

    [Theory]
    [InlineData(BattleExtensionKind.Magic, "target.maxHp * power / 100", 1000)]
    [InlineData(BattleExtensionKind.Physical, "actor.str * power + 2", 302)]
    [Trait("Category", "GameplayRegression")]
    public void NamedDamageUsesBoundKindAndExpression(BattleExtensionKind kind, string expression, int expected)
    {
        BattleSession session = WeaponContactSession(0, 5, 0, null, targetHp: 10_000);
        BattleNativeAction action = Action(37, 0) with { Power = 10, Extension = new("test.action", kind, expression) };
        NativeBattleContactPacket contact = Resolve(session, action);
        Assert.Equal(expected, contact.Primary.PresentedAmount);
        Assert.Equal(10_000 - expected, session.Combatants[1].CurrentHp);
    }

    [Theory]
    [InlineData(false, 100)]
    [InlineData(true, 200)]
    [Trait("Category", "GameplayRegression")]
    public void MissingHpFormulaReceivesTheSelectedPower(bool enabled, int expected)
    {
        BattleDefinition basis = FixedRecoverySession(false, null, false).Capture().Definition;
        BattleFormulaRules? rules = enabled ? new() { MissingHpHealing = "power * (actor.maxHp - actor.hp)" } : null;
        BattleSession session = new(basis with { FormulaRules = rules }, BattleAtbMode.Normal);
        Assert.Equal(expected, Resolve(session, Action(25, 2)).Primary.PresentedAmount);
        Assert.Equal(400 + expected, session.Combatants[1].CurrentHp);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void CoverAppliesConfiguredFormulaToDamageBeforeCap()
    {
        BattleDefinition basis = WeaponContactSession(0, 5, 0, null, targetHp: 10_000).Capture().Definition;
        BattleSession session = new(basis with { FormulaRules = new() { Cover = new("100", "amount * 90 / 100") } }, BattleAtbMode.Normal);
        BattleNativeAction action = Action(27, 0) with { Command = 1, KernelSection = 4, Power = 9, Hit = 1 };
        NativeBattleContactPacket contact = Resolve(session, action, new BattlePartyActorModel(new("protector")));
        Assert.Equal(809, contact.Primary.PresentedAmount);
    }

    [Theory]
    [InlineData(1, 33, true, 264)]
    [InlineData(7, 25, true, 400)]
    [InlineData(1, 33, false, 100)]
    [InlineData(7, 25, false, 200)]
    [Trait("Category", "GameplayRegression")]
    public void RevivalReadsTheBoundRecordAndOnlyDoublesItems(int section, byte percent, bool enabled, int expected)
    {
        BattleDefinition basis = FixedRecoverySession(true, Rules(2), false).ReadDefinition();
        BattleSession session = new(basis with
        {
            FormulaRules = enabled ? new() { Revival = new(Magic: true, Items: true) } : null,
            NativeFieldBattleRules = 0,
            Combatants = [basis.Combatants[0], basis.Combatants[1] with { CurrentHp = 0, NativeStatus0 = 1 }]
        }, BattleAtbMode.Normal);
        byte[] record = new byte[section == 1 ? 60 : 24];
        record[section == 1 ? 15 : 12] = percent;
        BattleNativeAction action = Action(5, 0) with { Command = section == 1 ? (byte)2 : (byte)4, KernelSection = section, RawRecord = [.. record] };
        Assert.Equal(expected, Resolve(session, action).Primary.PresentedAmount);
        Assert.Equal(expected, session.Combatants[1].CurrentHp);
    }

    private static BattleNativeAction Action(byte attackType, byte attackFlags)
    {
        return new(8, 0, -1, -1) { MagicId = 0, AttackType = attackType, Power = 2, HitCount = 1, AttackFlags = attackFlags, TargetFlags = 0, PowerModifier = 0, LevelModifier = 0, DamagePresentation = 4, Element = 0, ElementPercent = 0, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = 0, RawRecord = [], SupplementalRecord = [] };
    }

    private static NativeBattleContactPacket Resolve(BattleSession session, BattleNativeAction native, BattleModelOwner? coverSource = null, int level = 1, short? timing = null)
    {
        BattleCombatant actor = session.Combatants.Single(item => item.Id == "actor");
        BattleCombatant target = session.Combatants.Single(item => item.Id == "target");
        BattleActionPresentation presentation = new(actor.Id, target.Id, BattleActionPhase.Windup, new BattleTargetRequest(new BattleTargetSelection.Explicit([target.IsPlayer ? new BattlePartyActorReference(target.Id) : new BattleEnemyActorReference(target.Id)]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None), BattleAbility.Attack, 0) { NativeAction = native, NativeQueuedCommand = native.Command, GunbladeTriggerTiming = timing };
        BattleActionDefinition action = new(BattleAbility.Attack, 0, "Contact", BattleActionEffect.Native, 20, false, Level: level) { NativeAction = native };
        typeof(BattleSession).GetMethod("BeginNativeReactionBatch", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(session, []);
        return (NativeBattleContactPacket)typeof(BattleSession).GetMethod("ResolveInstalledNativeHitWithContact", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(session, [actor, target, presentation, action, native, coverSource, false, null])!;
    }
}
