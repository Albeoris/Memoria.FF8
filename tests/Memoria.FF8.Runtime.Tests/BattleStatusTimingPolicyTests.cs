using System.Collections.Immutable;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class BattleStatusTimingPolicyTests
{
    [Theory]
    [InlineData(true, 200, 8)]
    [InlineData(false, 160, 56)]
    public void AppliedSavedStatusesUseSideDurationsAndExpireOnTheNativeClock(bool party, int expectedSavedDuration, int expectedBattleDuration)
    {
        BattleStatusDurationRule duration = new(1, 4)
        {
            EnemyDurations = [.. Enumerable.Repeat((byte)7, 14)],
            SavedStatuses = [new(16, 25, 20), new(8, 25, 20)]
        };
        BattleSession session = new(new()
        {
            StatusTimingPolicy = new(StatusDuration: duration, ClearBattleExitSavedStatuses: 24),
            NativeStatusRules = new(1, [.. Enumerable.Repeat((byte)1, 14)]),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, NativeStatusResistances = new byte[40] }, new() { Id = "enemy", Name = "Enemy", NativeStatusResistances = new byte[40] }]
        }, BattleAtbMode.Normal);
        BattleCombatant target = session.Combatants.Single(c => c.IsPlayer == party);
        bool Apply(int index, uint mask, bool battle) => Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(session, "TryApplyNativeStatus", target, index, mask, battle, 0, 0, (byte)255, false));
        Assert.True(Apply(3, 8, false));
        Assert.True(Apply(4, 16, false));
        Assert.False(Apply(4, 16, false));
        Assert.Equal(expectedSavedDuration, target.NativeStatusTimers[14]);
        Assert.Equal(expectedSavedDuration, target.NativeStatusTimers[15]);
        Assert.Equal(0, target.PersistentStatus & 24);
        Assert.True(Apply(11, 8, true));
        Assert.Equal(expectedBattleDuration, target.NativeStatusTimers[3]);
        DetachedExpandedAiFixture.InvokeBattle(session, "DispatchNativeStatusTimers");
        Assert.Equal(expectedSavedDuration, target.NativeStatusTimers[14]);
        target.NativeStatus1 &= ~8u;
        target.NativeStatusTimers[14] = 2;
        DetachedExpandedAiFixture.InvokeBattle(session, "DispatchNativeStatusTimers");
        Assert.Equal(0, target.NativeStatusTimers[14]);
        BattleSession restored = BattleSession.Restore(session.Capture());
        DetachedExpandedAiFixture.InvokeBattle(restored, "DispatchNativeStatusTimers");
        BattleCombatant continued = restored.Combatants.Single(c => c.IsPlayer == party);
        Assert.Equal(8, continued.NativeStatus0 & 24);
        Assert.Equal(-1111, continued.NativeStatusTimers[14]);
        Assert.Equal(expectedSavedDuration - 4, continued.NativeStatusTimers[15]);
    }

    [Theory]
    [InlineData(false, 24, 0x300, 0x300, true)]
    [InlineData(false, 25, 0x200, 0x200, false)]
    [InlineData(true, 24, 0x300, 0x300, true)]
    [InlineData(true, 25, 0x300, 0x300, true)]
    [InlineData(true, 26, 0x200, 0x200, false)]
    [InlineData(true, 50, 0x200, 0x000, false)]
    [InlineData(true, 51, 0x000, 0x000, false)]
    public void LowHitPointsUseNativeCommitRecoveryAndDisplayBoundaries(bool inclusive, int hp, int commit, int recovery, bool critical)
    {
        BattleSession session = new(new()
        {
            StatusTimingPolicy = inclusive ? new(InclusiveLowHitPointThreshold: true) : null,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, CurrentHp = 100, MaximumHp = 101 }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        BattleCombatant caster = session.Combatants[0];
        caster.CurrentHp = hp;
        Assert.Equal(commit, caster.NativeStatus0 & 0x300);
        Assert.Equal(critical, session.ReadVitalAppearance(caster.Id).Critical);
        caster.SetRecoveredHitPoints(hp);
        Assert.Equal(recovery, caster.NativeStatus0 & 0x300);
        BattleSession restored = DetachedExpandedAiFixture.Restore(session.Capture());
        Assert.Equal(recovery, restored.Combatants[0].NativeStatus0 & 0x300);
        Assert.Equal(hp, restored.Combatants[0].CurrentHp);
    }

    [Theory]
    [InlineData(false, 0x800u, 1)]
    [InlineData(false, 0x20000u, 2)]
    [InlineData(true, 0x800u, 2)]
    [InlineData(true, 0x20000u, 1)]
    [InlineData(true, 0x20800u, 2)]
    public void DoubleUsesTheSelectedRepeatBitAndReleasesInvincibility(bool alias, uint raw, int count)
    {
        BattleNativeAction spell = new(2, 1, 1, 1)
        {
            Name = "Fixture", MagicId = 0, AttackType = 2, Power = 10, HitCount = 1, TargetFlags = 0x54, AttackFlags = 1, DamagePresentation = 0,
            Element = 0, ElementPercent = 0, StatusAttack = 255, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        BattleSession session = new(new()
        {
            StatusTimingPolicy = alias ? new(DoubleStatus: new()) : null,
            NativeStatusRules = new(1, [.. new byte[14]]),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, NativeStatus1 = raw, MagicStocks = [new(1, 10)] }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        BattleCombatant caster = session.Combatants[0];
        BattleCombatant enemy = session.Combatants[1];
        Assert.Equal(count, session.GetPlayerMagicCastCounts(caster.Id, 1).Count);
        Assert.Equal(count == 2, (session.ReadStatusPresentation(caster.Id).Battle & 0x20000) != 0);
        bool applied = Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(session, "TryApplyNativeStatus", enemy, 19, 0x800u, true, 0, 0, (byte)255, false));
        Assert.Equal(alias, applied);
        bool blocked = Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(session, "NativeMagicContactBlocked", spell, (ushort)0, raw));
        Assert.Equal(!alias && (raw & 0x800) != 0, blocked);
        BattleSession restored = DetachedExpandedAiFixture.Restore(session.Capture());
        Assert.Equal(caster.NativeStatus1, restored.Combatants[0].NativeStatus1);
        Assert.Equal(count, restored.GetPlayerMagicCastCounts(caster.Id, 1).Count);
    }

    [Theory]
    [InlineData(0x20000u, 2u, false, false)]
    [InlineData(0x08000000u, 0x1000000u, true, false)]
    [InlineData(0x4u, 2u, false, true)]
    [InlineData(0x20000u, 2u, true, true)]
    public void StatusProtectionUsesRawOwnersAndConsumesTheOriginalChanceRoll(uint owner, uint incoming, bool battle, bool applied)
    {
        BattleSession session = new(new()
        {
            StatusTimingPolicy = new(StatusProtection: new(0x08020000, 0x7F, 0x0101D60D)),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeStatusRules = new(1, [.. new byte[14]]),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy", NativeStatus1 = owner, NativeStatusResistances = new byte[40] }]
        }, BattleAtbMode.Normal);
        BattleCombatant target = session.Combatants[1];
        int bit = System.Numerics.BitOperations.TrailingZeroCount(incoming);
        BattleSnapshot before = session.Capture();
        bool result = Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(session, "TryApplyNativeStatus", target, battle ? bit + 8 : bit, incoming, battle, 0, 0, (byte)200, false));
        Assert.Equal(applied, result);
        NativeBattleRandomState expected = before.Random!.Draw(out _);
        Assert.Equal(expected.Lane, session.Capture().Random!.Lane);
        Assert.Equal(expected.Indexes.ToArray(), session.Capture().Random!.Indexes.ToArray());
        Assert.Equal(applied, ((battle ? target.NativeStatus1 : target.NativeStatus0) & incoming) != 0);
    }

    [Theory]
    [InlineData("enemy", 0x20000u, false)]
    [InlineData("enemy", 0x40000u, false)]
    [InlineData("enemy", 0x10u, true)]
    [InlineData("listed", 0x40000u, true)]
    [InlineData("party", 0x20000u, true)]
    public void EnemyModelStatusProtectionPreservesTheChanceRollAndTheSelectedRecipient(string id, uint mask, bool applied)
    {
        BattleSession session = new(new()
        {
            StatusTimingPolicy = new(EnemyStatusProtections: [new(0x60000, [65])]),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeStatusRules = new(1, [.. new byte[14]]),
            Combatants = [
                new() { Id = "party", Name = "Party", IsPlayer = true, ModelId = 0, NativeStatusResistances = new byte[40] },
                new() { Id = "listed", Name = "Listed", ModelId = 65, NativeStatusResistances = new byte[40] },
                new() { Id = "enemy", Name = "Enemy", ModelId = 0, NativeStatusResistances = new byte[40] }]
        }, BattleAtbMode.Normal);
        BattleSnapshot before = session.Capture();
        foreach (BattleSession resumed in new[] { session, BattleSession.Restore(before) })
        {
            BattleCombatant target = resumed.Combatants.Single(actor => actor.Id == id);
            int resistanceIndex = 8 + System.Numerics.BitOperations.TrailingZeroCount(mask);
            bool result = Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(resumed, "TryApplyNativeStatus", target, resistanceIndex, mask, true, 0, 0, (byte)200, false));
            Assert.Equal(applied, result);
            Assert.Equal(applied, (target.NativeStatus1 & mask) != 0);
            Assert.Equal(before.Random!.Draw(out _).Indexes.ToArray(), resumed.Capture().Random!.Indexes.ToArray());
        }
    }

    [Theory]
    [InlineData(true, 0x0800u, true)]
    [InlineData(true, 0x0400u, false)]
    [InlineData(false, 0x0800u, false)]
    public void EquippedAutoDoubleCreatesAProtectedRepeatOwnerAtEntry(bool enabled, uint passive, bool active)
    {
        BattleNativePlayerStatRules rules = BuildRules(passive);
        BattleNativeCharacterGrowth growth = new(0, [.. new byte[6]]);
        int hp = rules.Project([], growth).MaximumHp;
        BattleSession session = new(new()
        {
            StatusTimingPolicy = enabled ? new(DoubleStatus: new(0x0800)) : null,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, NativePlayerStatRules = rules, NativeGrowth = growth, MaximumHp = hp, CurrentHp = hp,
                    NativeStatusResistances = rules.ProjectStatusResistances([]).ToArray(), MagicStocks = [new(1, 10)] },
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.Normal);
        BattleCombatant caster = session.Combatants[0];
        Assert.Equal(active, (caster.NativeStatus1 & 0x800) != 0);
        Assert.Equal(active ? 2 : 1, session.GetPlayerMagicCastCounts(caster.Id, 1).Count);
        Assert.Equal(-1111, caster.NativeStatusTimers[11]);
        DetachedExpandedAiFixture.InvokeBattle(session, "RemoveNativeStatuses", caster, (ushort)0, 0x800u, true);
        Assert.Equal(active, (caster.NativeStatus1 & 0x800) != 0);
    }

    [Theory]
    [InlineData(65, 0x80u, 0)]
    [InlineData(66, 0x100u, 1)]
    [InlineData(67, 0x200u, 2)]
    [InlineData(68, 0x400u, 3)]
    [InlineData(69, 0x800u, 4)]
    public void ReusedAbilityFlagsSuppressOnlyEffectiveLevelUpBonuses(int ability, uint mask, int statistic)
    {
        BattleNativeCharacterGrowth growth = new(0, [.. new byte[6]]);
        growth = growth.Add(NativeStatBonusSources.LevelUp, 30, [1, 2, 3, 4, 0, 0], false);
        growth = growth.Add(NativeStatBonusSources.Items, 10, [5, 6, 7, 8, 0, 0], false);
        Assert.Equal(mask, BattleNativeCharacterGrowth.LevelUpAbilityBonusFlag(ability));

        BattleNativeCharacterGrowth original = growth.Effective(true, 6, (uint)ability);
        BattleNativeCharacterGrowth suppressed = growth.Effective(true, 6, (uint)ability, mask);
        Assert.Equal(10, suppressed.HitPointBonus);
        Assert.Equal(new byte[] { 5, 6, 7, 8, 0, 0 }, suppressed.StatBonuses.ToArray());
        Assert.Equal(statistic == 0 ? 150 : 0, original.HitPointBonus - suppressed.HitPointBonus);
        if (statistic > 0)
        {
            Assert.Equal(5, original.StatBonuses[statistic - 1] - suppressed.StatBonuses[statistic - 1]);
        }
        BattleNativeCharacterGrowth recorded = growth.Effective(false, 6, (uint)ability, mask);
        Assert.Equal(40, recorded.HitPointBonus);
        Assert.Equal(new byte[] { 6, 8, 10, 12, 0, 0 }, recorded.StatBonuses.ToArray());
    }

    [Theory]
    [InlineData(65, 0x80u, 0)]
    [InlineData(66, 0x100u, 1)]
    [InlineData(67, 0x200u, 2)]
    [InlineData(68, 0x400u, 3)]
    [InlineData(69, 0x800u, 4)]
    public void NewBattleExperienceRespectsOnlyTheSelectedReusedAbility(int ability, uint mask, int statistic)
    {
        NativeCharacterVitals initial = MagicSystemFixture.Create();
        uint[] flags = new uint[20];
        flags[ability - 58] = mask;
        NativeBattleExperienceDefinition experience = new(initial.KernelSha256, [.. flags]);
        var old = initial.Records[0];
        initial.Records[0] = old with { Junction = old.Junction with { Abilities = (uint)ability } };
        ushort levelTwo = checked((ushort)NativeStatDefinitions.ExperienceForLevel(2, initial.Definitions.Characters[0]));
        var awards = new Dictionary<byte, ushort> { [0] = levelTwo };
        NativeCharacterVitals control = initial.AwardBattleExperience(awards, new Dictionary<byte, ushort>(), experience);
        NativeCharacterVitals admitted = initial with { Definitions = initial.Definitions with { SuppressedLevelUpBonusFlags = mask } };
        NativeCharacterVitals suppressed = admitted.AwardBattleExperience(awards, new Dictionary<byte, ushort>(), experience);
        Assert.Equal(control.Records[0].Experience, suppressed.Records[0].Experience);
        Assert.Equal(old.Growth.HitPointBonus, suppressed.Records[0].Growth.HitPointBonus);
        Assert.Equal(old.Growth.StatBonuses.ToArray(), suppressed.Records[0].Growth.StatBonuses.ToArray());
        if (statistic == 0)
        {
            Assert.Equal(30, control.Records[0].Growth.HitPointBonus - suppressed.Records[0].Growth.HitPointBonus);
        }
        else
        {
            Assert.Equal(1, control.Records[0].Growth.StatBonuses[statistic - 1] - suppressed.Records[0].Growth.StatBonuses[statistic - 1]);
        }
    }

    [Theory]
    [InlineData(true, true, false, 10)]
    [InlineData(true, false, false, 5)]
    [InlineData(false, true, false, 5)]
    [InlineData(true, true, true, -10)]
    public void RegenOwnerCommitsTheExactIntegerAmountForHealingAndZombie(bool enabled, bool assigned, bool zombie, int delta)
    {
        BattleSession session = CreateHosted(new()
        {
            StatusTimingPolicy = enabled ? new(RegenAmount: new(10, 10)) : null,
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, CurrentHp = 50, MaximumHp = 109, NativeStatus0 = zombie ? (ushort)0x40 : (ushort)0, EquipmentIds = assigned ? [10] : [9] },
                new() { Id = "enemy", Name = "Enemy" }
            ]
        });
        BattleCombatant caster = session.Combatants[0];
        ApplyPeriodicContact(session, caster, 4);
        Assert.Equal(50 + delta, caster.CurrentHp);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void PoisonMitigationUsesTheEnemyFlagAfterTheExistingRoll(bool enabled, bool flagged)
    {
        BattleDefinition Make(uint flag, bool rule) => new()
        {
            StatusTimingPolicy = rule ? new(PoisonMitigation: new(2)) : null,
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true },
                new() { Id = "enemy", Name = "Enemy", CurrentHp = 1000, MaximumHp = 1000, NativeCombatantFlags = flag }
            ]
        };
        BattleSession control = CreateHosted(Make(0, false));
        BattleSession actual = CreateHosted(Make(flagged ? 0x10000u : 0u, enabled));
        ApplyPeriodicContact(control, control.Combatants[1], 2);
        ApplyPeriodicContact(actual, actual.Combatants[1], 2);
        int stockDamage = 1000 - control.Combatants[1].CurrentHp;
        Assert.InRange(stockDamage, 50, 90);
        Assert.Equal(enabled && flagged ? stockDamage / 2 : stockDamage, 1000 - actual.Combatants[1].CurrentHp);
        Assert.Equal(control.Capture().Random!.Lane, actual.Capture().Random!.Lane);
        Assert.Equal(control.Capture().Random!.Indexes.ToArray(), actual.Capture().Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData(false, 2, 0x300u, 0x100u)]
    [InlineData(true, 2, 0x300u, 0x300u)]
    [InlineData(true, 1, 0x300u, 0x100u)]
    public void MagicalAuraKeepsCurseOnlyUnderTheSelectedRule(bool enabled, int type, uint combined, uint expected)
    {
        BattleNativeAction action = new(2, 1, 1, 1)
        {
            Name = "Aura", MagicId = 0, AttackType = (byte)type, Power = 0, HitCount = 1, TargetFlags = 0x54, AttackFlags = 1, DamagePresentation = 0,
            Element = 0, ElementPercent = null, StatusAttack = 255, Statuses0 = 0, Statuses1 = 0x100, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        BattleSession session = new(new()
        {
            StatusTimingPolicy = enabled ? new(AllowMagicalAuraAndCurseTogether: true) : null,
            NativeStatusRules = new(1, [.. new byte[14]]),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true },
                new() { Id = "enemy", Name = "Enemy", NativeStatus1 = 0x200 }]
        }, BattleAtbMode.Normal);
        BattleCombatant caster = session.Combatants[0];
        BattleCombatant recipient = session.Combatants[1];
        DetachedExpandedAiFixture.InvokeBattle(session, "ApplyNativeActionStatuses", caster, recipient, action, false);
        Assert.Equal(expected, recipient.NativeStatus1 & combined);
    }

    [Theory]
    [InlineData(false, 1001, 2, 2)]
    [InlineData(true, 1001, 2, 0)]
    [InlineData(true, 1001, 3, 3)]
    [InlineData(true, 1000, 3, 0)]
    [InlineData(true, 1000, 1, 1)]
    public void AutoPotionUsesTheSelectedHighDeficitPriority(bool enabled, int missing, int available, int expected)
    {
        BattleSession session = new(new()
        {
            StatusTimingPolicy = enabled ? new(AutoPotionHighMissingHpItems: [3, 1]) : null,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Items = [new(available, 1)],
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        Assert.Equal(expected, Assert.IsType<int>(DetachedExpandedAiFixture.InvokeBattle(session, "SelectNativeAutoPotionItem", "party", missing)));
        Assert.Equal(1, Assert.Single(session.Items).Count);
    }

    [Theory]
    [InlineData(false, (ushort)2, false)]
    [InlineData(false, (ushort)4, true)]
    [InlineData(true, (ushort)1, true)]
    [InlineData(true, (ushort)2, true)]
    [InlineData(true, (ushort)4, false)]
    [InlineData(true, (ushort)0x20, false)]
    public void EnemyCounterSavedStatusSwitchRetainsTheDispatchKoGateAndBlocksPoison(bool enabled, ushort saved, bool blocked)
    {
        BattleSession session = new(new()
        {
            StatusTimingPolicy = enabled ? new(EnemyCounterStatus: new(BlockedSavedStatuses: 2)) : null,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy", NativeStatus0 = saved }]
        }, BattleAtbMode.Normal);
        Assert.Equal(blocked, Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(session, "BlocksNativeEnemyCounter", session.Combatants[1])));
    }

    [Theory]
    [InlineData(true, 1u, 0, 0u, false)]
    [InlineData(true, 8u, 0, 0u, false)]
    [InlineData(true, 0x10000u, 0, 0u, true)]
    [InlineData(true, 1u, 4, 0u, true)]
    [InlineData(true, 8u, 0, 0x4000u, true)]
    [InlineData(false, 1u, 0, 0u, true)]
    [InlineData(false, 8u, 0, 0u, true)]
    public void EnemyCounterSwitchMovesTheStatusGateWithoutReleasingOtherHolds(bool enabled, uint battle, ushort saved, uint flags, bool blocked)
    {
        BattleSession session = new(new()
        {
            StatusTimingPolicy = enabled ? new(EnemyCounterStatus: new(0x10000)) : null,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true },
                new() { Id = "enemy", Name = "Enemy", NativeStatus0 = saved, NativeStatus1 = battle, NativeCombatantFlags = flags }]
        }, BattleAtbMode.Normal);
        Assert.Equal(blocked, Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(session, "BlocksNativeEnemyCounter", session.Combatants[1])));
        BattleSession restored = DetachedExpandedAiFixture.Restore(session.Capture());
        Assert.Equal(blocked, Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(restored, "BlocksNativeEnemyCounter", restored.Combatants[1])));
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 8)]
    public void ReturnDamageConsumesTheRetainedWordOnceAtTheSelectedRatio(bool enabled, int expected)
    {
        BattleSession session = CreateHosted(new()
        {
            StatusTimingPolicy = enabled ? new(ReturnDamageDivisor: 2) : null,
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, CurrentHp = 100, MaximumHp = 100 }, new() { Id = "enemy", Name = "Enemy" }]
        });
        session.Combatants[0].NativeReturnDamage = 17;
        BattleSession restored = DetachedExpandedAiFixture.Restore(session.Capture());
        BattleCombatant recipient = restored.Combatants[0];
        Assert.Equal((ushort)17, recipient.NativeReturnDamage);
        ApplyPeriodicContact(restored, recipient, 5);
        Assert.Equal(100 - expected, recipient.CurrentHp);
        Assert.Equal((ushort)0, recipient.NativeReturnDamage);
        ApplyPeriodicContact(restored, recipient, 5);
        Assert.Equal(100 - expected, recipient.CurrentHp);
    }

    [Theory]
    [InlineData(true, false, 1000)]
    [InlineData(false, false, 700)]
    [InlineData(true, true, 700)]
    [InlineData(false, true, 800)]
    [InlineData(true, true, 900)]
    [InlineData(false, true, 1000)]
    public void PoisonElementalAffinityUsesTheExistingRollAndSignedResult(bool party, bool enabled, int defense)
    {
        BattleCombatantDefinition Target(string id) => new() { Id = id, Name = id, IsPlayer = party, MaximumHp = 1000, CurrentHp = 500, ElementDefenses = [900, 900, 900, 900, defense, 900, 900, 900] };
        BattleCombatantDefinition other = new() { Id = "other", Name = "Other", IsPlayer = !party, MaximumHp = 1000, CurrentHp = 500 };
        BattleSession session = CreateHosted(new()
        {
            Tuning = new() { UsePoisonElementalAffinity = enabled },
            Combatants = party ? [Target("poisoned"), other] : [other, Target("poisoned")]
        });
        BattleCombatant recipient = Assert.Single(session.Combatants, candidate => candidate.Id == "poisoned");
        NativeBattleRandomState expectedRandom = Assert.IsType<NativeBattleRandomState>(session.Capture().Random).Draw(out byte roll);
        int baseDamage = (roll % 5 + 5) * 10;
        int expected = enabled ? baseDamage * (900 - defense) / 100 : baseDamage;
        ApplyPeriodicContact(session, recipient, 2);
        Assert.Equal(500 - expected, recipient.CurrentHp);
        NativeBattleRandomState actualRandom = Assert.IsType<NativeBattleRandomState>(session.Capture().Random);
        Assert.Equal(expectedRandom.Lane, actualRandom.Lane);
        Assert.Equal(expectedRandom.Indexes.AsSpan(), actualRandom.Indexes.AsSpan());
        BattleSession restored = DetachedExpandedAiFixture.Restore(session.Capture());
        Assert.Equal(enabled, restored.Capture().Definition.Tuning.UsePoisonElementalAffinity);
        Assert.Equal(recipient.CurrentHp, Assert.Single(restored.Combatants, candidate => candidate.Id == "poisoned").CurrentHp);
    }

    [Theory]
    [InlineData(false, 800, 2)]
    [InlineData(true, 800, 2)]
    [InlineData(false, 900, 2)]
    [InlineData(true, 900, 2)]
    [InlineData(false, 1000, 2)]
    [InlineData(true, 1000, 2)]
    [InlineData(true, 800, 30)]
    public void ReturnDamageSourcesMagicBeforeShellAndAffinityWithSelectedRouting(bool enabled, int elementDefense, byte attackType)
    {
        BattleSession session = CreateReturnDamageBattle(enabled, elementDefense, 0x40);
        BattleCombatant caster = session.Combatants[1];
        BattleCombatant recipient = session.Combatants[0];
        var (native, action, command) = ReturnDamageContact(caster, recipient, attackType, element: 1);
        Assert.IsType<NativeBattleRandomState>(session.Capture().Random).Draw(out byte draw);
        int spirit = session.ReadEffectiveStat(recipient.Id, BattleStatId.Spirit);
        int power = native.Power + (native.Formula?.TargetMissingHpPower?.Bonus(recipient.CurrentHp, recipient.MaximumHp) ?? 0);
        int formula = NativeBattleDamage.Magic(caster.Magic, spirit, power, draw, false, session.Difficulty, defenseBase: 285, doubleCasterStat: true);
        int restoredMagnitude = formula * 285 / (285 - spirit);
        int before = recipient.CurrentHp;
        InvokeReturnDamageContact(session, caster, recipient, native, action, command);
        Assert.Equal(before - NativeBattleDamage.Element(formula / 2, 1, elementDefense, false, 0), recipient.CurrentHp);
        ushort amount = enabled ? (ushort)restoredMagnitude : (ushort)Math.Max(0, before - recipient.CurrentHp);
        Assert.Equal(amount, recipient.NativeReturnDamage);

        BattleSession restored = DetachedExpandedAiFixture.Restore(session.Capture());
        Assert.Equal(enabled, restored.Capture().Definition.Tuning.UsePreMitigationReturnDamage);
        Assert.Equal(amount, restored.Combatants[0].NativeReturnDamage);
        restored.Combatants[0].NativeReturnDamage = 65_530;
        int beforeSecond = restored.Combatants[0].CurrentHp;
        InvokeReturnDamageContact(restored, restored.Combatants[1], restored.Combatants[0], native, action, command);
        ushort expected = enabled ? ushort.MaxValue : unchecked((ushort)(65_530 + Math.Max(0, beforeSecond - restored.Combatants[0].CurrentHp)));
        Assert.Equal(expected, restored.Combatants[0].NativeReturnDamage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReturnDamageDoesNotReuseARecordAcrossPhysicalHitsOrMisses(bool enabled)
    {
        BattleSession session = CreateReturnDamageBattle(enabled, 800, 0x20);
        BattleCombatant recipient = session.Combatants[0];
        BattleCombatant source = session.Combatants[1];
        var (native, action, command) = ReturnDamageContact(source, recipient, attackType: 1, element: 0);
        (BattleCombatant[], BattleModelOwner?)[] hits = [([recipient], null), ([recipient], null)];
        NativeBattleRandomState random = Assert.IsType<NativeBattleRandomState>(session.Capture().Random);
        int vitality = session.ReadEffectiveStat(recipient.Id, BattleStatId.Vitality);
        int expected = 0;
        for (int hit = 0; hit < 2; hit++)
        {
            random = random.Draw(out byte critical);
            random = random.Draw(out byte variance);
            int raw = NativeBattleDamage.Physical(source.Attack, vitality, native.Power, variance, defenseBase: 285);
            bool doubled = NativeBattleDamage.PhysicalCritical(native.Critical.GetValueOrDefault(), source.Luck, critical);
            int multiplier = doubled ? 2 : 1;
            expected += enabled ? (raw * multiplier) * 285 / (285 - vitality) : (raw / 2) * multiplier;
        }
        DetachedExpandedAiFixture.InvokeBattle(session, "ExecuteNativeContactPlan", source, command, action, native, hits, false, null, null);
        Assert.Equal((ushort)expected, recipient.NativeReturnDamage);
        int afterHits = recipient.CurrentHp;

        BattleNativeAction miss = native with { Hit = 0 };
        InvokeReturnDamageContact(session, source, recipient, miss, action with { NativeAction = miss }, command with { NativeAction = miss });
        Assert.Equal(afterHits, recipient.CurrentHp);
        Assert.Equal((ushort)expected, recipient.NativeReturnDamage);
        recipient.NativeStatus1 |= 0x800;
        InvokeReturnDamageContact(session, source, recipient, native, action, command);
        Assert.Equal(afterHits, recipient.CurrentHp);
        Assert.Equal((ushort)expected, recipient.NativeReturnDamage);
    }

    [Fact]
    public void ReturnDamageLeavesUnrecordedFixedDamageOnTheOriginalPath()
    {
        BattleSession session = CreateReturnDamageBattle(enabled: true, elementDefense: 800, status: 0);
        BattleCombatant caster = session.Combatants[1];
        BattleCombatant recipient = session.Combatants[0];
        recipient.NativeReturnDamage = 65_530;
        var (native, action, command) = ReturnDamageContact(caster, recipient, attackType: 27, element: 0);
        int amount = native.Power * 100 - native.Hit.GetValueOrDefault();
        int before = recipient.CurrentHp;
        InvokeReturnDamageContact(session, caster, recipient, native, action, command);
        Assert.Equal(before - amount, recipient.CurrentHp);
        Assert.Equal(unchecked((ushort)(65_530 + amount)), recipient.NativeReturnDamage);
    }

    private static BattleSession CreateReturnDamageBattle(bool enabled, int elementDefense, uint status)
    {
        BattleNativePlayerStatRules rules = BuildRules(8);
        BattleNativeCharacterGrowth growth = new(9_000, [0, 100, 0, 80, 0, 0]);
        int hp = rules.Project([], growth).MaximumHp;
        return CreateHosted(new()
        {
            Tuning = new() { UsePreMitigationReturnDamage = enabled },
            NativeDamageStages = new(null, null, null, null) { PhysicalDefenseBase = 285, MagicDefenseBase = 285, MagicDoublesCasterStat = true, HalveEnemyMagicDamage = false },
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, NativePlayerStatRules = rules, NativeGrowth = growth, NativeStatusResistances = rules.ProjectStatusResistances([]).ToArray(), NativeStatus1 = status,
                    CurrentHp = hp / 2, MaximumHp = hp, ElementDefenses = [elementDefense, 800, 800, 800, 800, 800, 800, 800], Evasion = 150 },
                new() { Id = "enemy", Name = "Enemy", Attack = 100, Magic = 90, Luck = 0 }
            ]
        });
    }

    private static (BattleNativeAction Native, BattleActionDefinition Action, BattleActionPresentation Command) ReturnDamageContact(BattleCombatant source, BattleCombatant target, byte attackType, byte element)
    {
        BattleNativeAction native = new(8, 41, -1, -1)
        {
            Name = "Incoming", MagicId = 0, AttackType = attackType, Power = 40, HitCount = attackType == 1 ? (byte)2 : (byte)1, TargetFlags = 0,
            AttackFlags = attackType == 1 ? (byte)0 : (byte)1, DamagePresentation = 0, Element = element, ElementPercent = 100, Hit = 255,
            Critical = 0, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = [],
            Formula = attackType == 30 ? new(BattleActionDamageFormula.Magic, BattleActionStatusOperation.Apply) { TargetMissingHpPower = new(18, 90) } : null
        };
        BattleActionDefinition action = new(BattleAbility.EnemyAbility, 41, native.Name!, BattleActionEffect.Native, 0, true) { NativeAction = native };
        BattleActionPresentation command = new(source.Id, target.Id, BattleActionPhase.Recovery, BattleTargetRequest.None, BattleAbility.EnemyAbility, 41) { NativeQueuedCommand = 8, NativeAction = native };
        return (native, action, command);
    }

    private static void InvokeReturnDamageContact(BattleSession session, BattleCombatant caster, BattleCombatant recipient, BattleNativeAction native, BattleActionDefinition action, BattleActionPresentation command)
    {
        DetachedExpandedAiFixture.InvokeBattle(session, "ResolveInstalledNativeHitWithContact", caster, recipient, command, action, native, null, false, null);
    }

    private static void ApplyPeriodicContact(BattleSession session, BattleCombatant recipient, ushort id)
    {
        BattleNativeAction native = new(0, id, -1, -1)
        {
            Name = "Periodic status", MagicId = 0, AttackType = 0, Power = 0, HitCount = 1, TargetFlags = null, AttackFlags = 3, DamagePresentation = id == 2 ? (byte)5 : (byte)0,
            Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        BattleActionPresentation command = new(recipient.Id, recipient.Id, BattleActionPhase.Recovery, BattleTargetRequest.None, BattleAbility.EnemyAbility, id) { NativeQueuedCommand = 0, NativeAction = native };
        BattleActionDefinition action = new(command.Ability, id, native.Name!, BattleActionEffect.Native, 0, true) { NativeAction = native };
        _ = DetachedExpandedAiFixture.InvokeBattle(session, "ResolveInstalledNativeHitWithContact", recipient, recipient, command, action, native, null, false, null);
    }

    [Theory]
    [InlineData(true, (ushort)2)]
    [InlineData(false, (ushort)0x1C82)]
    public void BattleExitClearsOnlySelectedTemporarySavedFlagsWithoutAlteringBattleSnapshot(bool enabled, ushort persistent)
    {
        const ushort raw = 0x1CA2;
        BattleSession session = new(new()
        {
            StatusTimingPolicy = enabled ? new(ClearBattleExitSavedStatuses: 0x1C80) : null,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, NativeStatus0 = raw }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        BattleCombatant caster = session.Combatants[0];
        Assert.Equal(raw, caster.NativeStatus0);
        Assert.Equal(persistent, caster.PersistentStatus);
        BattleCombatant restored = DetachedExpandedAiFixture.Restore(session.Capture()).Combatants[0];
        Assert.Equal(raw, restored.NativeStatus0);
        Assert.Equal(persistent, restored.PersistentStatus);
    }

    [Theory]
    [InlineData(true, 4, (byte)1, (byte)101, 0u, (byte)116)]
    [InlineData(true, 1, (byte)2, (byte)238, 0u, (byte)253)]
    [InlineData(true, 19, (byte)15, (byte)150, 0x8000u, (byte)150)]
    [InlineData(true, 21, (byte)237, (byte)110, 0u, (byte)125)]
    [InlineData(true, 7, (byte)4, (byte)130, 0x80u, (byte)130)]
    [InlineData(true, 7, (byte)4, (byte)130, 0x8000u, (byte)145)]
    [InlineData(true, 1, (byte)2, (byte)100, 0u, (byte)100)]
    [InlineData(true, 1, (byte)2, (byte)239, 0u, (byte)239)]
    [InlineData(true, 3, (byte)8, (byte)120, 0u, (byte)120)]
    [InlineData(false, 1, (byte)2, (byte)120, 0u, (byte)120)]
    public void GuardianStatusBonusUsesTheSelectedRecordFlagsChanceAndAssignedActor(bool assigned, int section, byte command, byte chance, uint statuses, byte expected)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        if (assigned)
        {
            NativeCharacterVital character = vitals.Records[0];
            vitals.Records[0] = character with { Junction = character.Junction with { GuardianForces = 1 << 9 } };
        }
        BattleSession session = new(new()
        {
            StatusTimingPolicy = new(GuardianStatusChance: new(9, 101, 238, 15)),
            MagicVitals = vitals,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, MagicRecordId = 0 }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        BattleNativeAction action = new(command, 1, section, 1)
        {
            MagicId = 0, AttackType = 2, Power = 1, HitCount = 1, TargetFlags = 0x54, AttackFlags = 0x80, DamagePresentation = 0,
            Element = 0, ElementPercent = 0, StatusAttack = chance, Statuses0 = 0, Statuses1 = statuses, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        NativeBattleRandomState? before = session.Capture().Random;
        Assert.Equal(expected, Assert.IsType<byte>(DetachedExpandedAiFixture.InvokeBattle(session, "ResolveNativeStatusChance", session.Combatants[0], action)));
        DetachedExpandedAiFixture.AssertSameRandom(before, session.Capture().Random);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReassignedReflectionGuardNoLongerBlocksTheEnemyCounterOrOverwritesTheBit(bool expandedTypes)
    {
        BattleSession session = new(new()
        {
            Tuning = new() { UseExpandedEnemyTypes = expandedTypes },
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        BattleCombatant enemy = session.Combatants[1];
        DetachedExpandedAiFixture.InvokeBattle(session, "SetNativeReflectionReactionHold", enemy, true);
        Assert.Equal(!expandedTypes, (enemy.NativeCombatantFlags & 0x4000) != 0);

        enemy.NativeCombatantFlags |= 0x4000;
        Assert.Equal(!expandedTypes, Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(session, "BlocksNativeEnemyCounter", enemy)));
        DetachedExpandedAiFixture.InvokeBattle(session, "SetNativeReflectionReactionHold", enemy, false);
        Assert.Equal(expandedTypes, (enemy.NativeCombatantFlags & 0x4000) != 0);
    }

    [Theory]
    [InlineData(true, false, 0x40000u, true)]
    [InlineData(true, false, 0x20000u, false)]
    [InlineData(true, true, 0x40000u, false)]
    [InlineData(false, false, 0x40000u, false)]
    public void EnemyTripleCriticalStillConsumesTheOriginalRoll(bool enabled, bool player, uint status, bool critical)
    {
        BattleSession session = new(new()
        {
            StatusTimingPolicy = enabled ? new(EnemyCriticalStatusMask: 0x40000) : null,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, NativeStatus1 = status, Luck = 0 },
                new() { Id = "enemy", Name = "Enemy", NativeStatus1 = status, Luck = 0 }]
        }, BattleAtbMode.Normal);
        BattleNativeAction action = new(8, 1, 3, 1)
        {
            MagicId = 0, AttackType = 1, Power = 1, HitCount = 1, TargetFlags = 0x54, AttackFlags = 1, DamagePresentation = 0,
            Element = 0, ElementPercent = 0, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = 0, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        NativeBattleRandomState expected = session.Capture().Random!.Draw(out _);
        Assert.Equal(critical, Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(session, "NativePhysicalCritical", session.Combatants[player ? 0 : 1], action)));
        DetachedExpandedAiFixture.AssertSameRandom(expected, session.Capture().Random);
    }

    [Fact]
    public void AuthoredFatigueUsesTheResolvedContactAndBelongsToTheAttacker()
    {
        BattleNativeAction spell = new(2, 1, 1, 1)
        {
            Name = "Fixture", MagicId = 0, AttackType = 2, Power = 5, HitCount = 1, TargetFlags = 0x54, AttackFlags = 1, DamagePresentation = 0,
            Element = 0, ElementPercent = 0, StatusAttack = 255, Statuses0 = 0, Statuses1 = 4, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        BattleSession session = CreateHosted(new()
        {
            StatusTimingPolicy = new(new([2], 45), StatusDuration: new(4, 2)),
            NativeStatusRules = new(1, [.. Enumerable.Repeat((byte)30, 14)]),
            NativeActions = [spell],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Fixture", BattleActionEffect.Damage, 5, false) { NativeAction = spell }],
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Magic], MagicStocks = [new(1, 1)] },
                new() { Id = "enemy", Name = "Enemy", CurrentHp = 10000, MaximumHp = 10000 }
            ]
        });
        session.QueueAction("party", "enemy", BattleAbility.Magic, 1);
        BattleSession restored = session.ForkForContinuation();
        for (int callback = 0; callback < 20 && session.Presentation!.NativeActionPackets.ActionCount == 0; callback++)
        {
            StepHosted(session);
            StepHosted(restored);
        }
        Assert.Equal(450, session.Combatants[0].NativeStatusTimers[9]);
        Assert.Equal(-1111, session.Combatants[1].NativeStatusTimers[9]);
        Assert.Equal(300, session.Combatants[1].NativeStatusTimers[2]);
        Assert.Equal(450, restored.Combatants[0].NativeStatusTimers[9]);
        DetachedExpandedAiFixture.AssertSameContinuation(session, restored);
    }

    [Theory]
    [InlineData(0, false, 15, 15, 0, true, false, false, true, 360)]
    [InlineData(5, false, 251, 5, 0, true, false, false, true, 810)]
    [InlineData(5, true, 251, 250, 0, true, false, false, true, 486)]
    [InlineData(5, true, 241, 241, 0, false, false, false, true, 486)]
    [InlineData(0, true, 22, 22, 0, false, false, false, true, 216)]
    [InlineData(2, false, 2, 16, 0, false, false, false, true, 540)]
    [InlineData(2, false, 19, 19, 0, true, false, true, false, -1111)]
    [InlineData(2, false, 19, 19, 4, false, false, true, false, -1111)]
    [InlineData(2, false, 19, 19, 0, true, true, true, false, 78)]
    [InlineData(2, false, 19, 19, 4, false, true, true, false, 78)]
    [InlineData(2, false, 19, 19, 4, false, true, false, true, 78)]
    [InlineData(2, false, 19, 19, 5, false, true, true, true, 78)]
    [InlineData(2, false, 19, 19, 5, false, false, false, true, 540)]
    [InlineData(2, false, 2, 2, 0, false, false, false, false, -1111)]
    public void FatigueObservesCommandExemptionAndAssignedGuardianForce(byte speed, bool assigned, byte nativeCommand, byte queuedCommand, ushort id, bool physical, bool cursedBefore, bool clear, bool cursedAfter, short expected)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        if (assigned)
        {
            NativeCharacterVital character = vitals.Records[0];
            vitals.Records[0] = character with { Junction = character.Junction with { GuardianForces = 1 << 12 } };
        }
        BattleStatusTimingPolicy policy = new(new([15, 16, 17, 18, 19, 20, 21, 22, 237, 241, 251], 45, 12, 27, [new(19, Physical: true, ClearExisting: clear), new(19, 4, false, clear)]));
        BattleSession session = new(new()
        {
            StatusTimingPolicy = policy,
            MagicVitals = vitals,
            NativeStatusRules = new(speed, [.. new byte[14]]),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, MagicRecordId = 0 }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        BattleCombatant caster = session.Combatants[0];
        if (cursedBefore)
        {
            caster.NativeStatus1 |= 0x200;
            caster.NativeStatusTimers[9] = 78;
            caster.NativePresentationStatus = new(0, 0x200);
        }
        BattleNativeAction action = new(nativeCommand, id, 1, id)
        {
            MagicId = 0, AttackType = physical ? (byte)1 : (byte)2, Power = 1, HitCount = 1, TargetFlags = 0x54, AttackFlags = 1, DamagePresentation = 0,
            Element = 0, ElementPercent = 0, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        BattleActionPresentation contact = new(caster.Id, "enemy", BattleActionPhase.Recovery, BattleTargetRequest.None, BattleAbility.LimitBreak, id) { NativeQueuedCommand = queuedCommand, NativeAction = action };
        DetachedExpandedAiFixture.InvokeBattle(session, "ApplyActionFatigue", caster, contact, action, physical);
        Assert.Equal(expected, caster.NativeStatusTimers[9]);
        Assert.Equal(cursedAfter, (caster.NativeStatus1 & 0x200) != 0);
        Assert.Equal(cursedAfter, (caster.NativePresentationStatus.Battle.GetValueOrDefault() & 0x200) != 0);
        if (cursedAfter)
        {
            caster.NativeStatusTimers[9]--;
            BattleSession restored = DetachedExpandedAiFixture.Restore(session.Capture());
            BattleCombatant restoredCaster = restored.Combatants[0];
            DetachedExpandedAiFixture.InvokeBattle(restored, "ApplyActionFatigue", restoredCaster, contact, action, physical);
            Assert.Equal(expected - 1, restoredCaster.NativeStatusTimers[9]);
        }
    }

    [Fact]
    public void AutoRegenRenewsTheRealTimerAndSharesNoOwnershipWithOrdinaryRegen()
    {
        BattleNativePlayerStatRules equipped = BuildRules();
        BattleNativeCharacterGrowth growth = new(0, [.. new byte[6]]);
        int hp = equipped.Project([], growth).MaximumHp;
        BattleSession session = new(new()
        {
            StatusTimingPolicy = new(AutoRegen: new(0x2000, 976, ReplacesBattleStatusMask: 0x40), PreserveCurseWhenIncapacitated: true),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, NativePlayerStatRules = equipped, NativeGrowth = growth, CurrentHp = hp, MaximumHp = hp,
                    NativeStatusResistances = equipped.ProjectStatusResistances([]).ToArray(), NativeStatus1 = 0x40 },
                new() { Id = "guest", Name = "Guest", IsPlayer = true },
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.Normal);
        BattleCombatant automatic = session.Combatants[0];
        BattleCombatant ordinary = session.Combatants[1];
        Assert.Equal(0x10u, automatic.NativeStatus1 & 0x50);
        Assert.Equal(976, automatic.NativeStatusTimers[4]);
        ordinary.NativeStatus1 |= 0x10;
        ordinary.NativeStatusTimers[4] = 100;
        DetachedExpandedAiFixture.InvokeBattle(session, "RemoveNativeStatuses", automatic, (ushort)0, 0x10u, true);
        DetachedExpandedAiFixture.InvokeBattle(session, "RemoveNativeStatuses", ordinary, (ushort)0, 0x10u, true);
        Assert.Equal(976, automatic.NativeStatusTimers[4]);
        Assert.Equal(-1111, ordinary.NativeStatusTimers[4]);

        automatic.NativeStatusTimers[4] = 0;
        automatic.NativeStatus0 |= 1;
        automatic.NativeStatus1 |= 0x200;
        automatic.NativeStatusTimers[9] = 51;
        DetachedExpandedAiFixture.InvokeBattle(session, "RemoveNativeStatuses", automatic, (ushort)0, 0x210u, true);
        DetachedExpandedAiFixture.InvokeBattle(session, "DispatchNativeStatusTimers");
        Assert.Equal(0, automatic.NativeStatusTimers[4]);
        Assert.Equal(51, automatic.NativeStatusTimers[9]);
        BattleSession restored = DetachedExpandedAiFixture.Restore(session.Capture());
        BattleCombatant recipient = restored.Combatants[0];
        recipient.NativeStatus0 &= 0xFFFE;
        DetachedExpandedAiFixture.InvokeBattle(restored, "DispatchNativeStatusTimers");
        Assert.Equal(976, recipient.NativeStatusTimers[4]);
        Assert.Equal(49, recipient.NativeStatusTimers[9]);
        Assert.Equal(0x210u, recipient.NativeStatus1 & 0x210);
        DetachedExpandedAiFixture.InvokeBattle(restored, "RemoveNativeStatuses", recipient, (ushort)0, 0x200u, true);
        Assert.Equal(0u, recipient.NativeStatus1 & 0x200);
        Assert.Equal(49, recipient.NativeStatusTimers[9]);
    }

    [Theory]
    [InlineData(0x4000u, 0x60u)]
    [InlineData(0x0400u, 0x2000u)]
    [InlineData(0x4400u, 0x2060u)]
    [InlineData(0u, 0u)]
    public void BattleEntryStatusesFollowTheirOwnEquippedPassive(uint passive, uint expected)
    {
        BattleNativePlayerStatRules equipped = BuildRules(passive);
        BattleNativeCharacterGrowth growth = new(0, [.. new byte[6]]);
        int hp = equipped.Project([], growth).MaximumHp;
        BattleSession session = new(new()
        {
            StatusTimingPolicy = new(AutoStatuses: [new(0x4000, 0x60), new(0x0400, 0x2000)]),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, NativePlayerStatRules = equipped, NativeGrowth = growth, CurrentHp = hp, MaximumHp = hp,
                    NativeStatusResistances = equipped.ProjectStatusResistances([]).ToArray() },
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.Normal);
        BattleCombatant caster = session.Combatants[0];
        Assert.Equal(expected, caster.NativeStatus1 & 0x2060);
        DetachedExpandedAiFixture.InvokeBattle(session, "RemoveNativeStatuses", caster, (ushort)0, 0x2060u, true);
        Assert.Equal(expected, caster.NativeStatus1 & 0x2060);
        Assert.Equal(expected, DetachedExpandedAiFixture.Restore(session.Capture()).Combatants[0].NativeStatus1 & 0x2060);
    }

    private static BattleNativePlayerStatRules BuildRules(uint passive = 0x2000)
    {
        byte[] record = new byte[36];
        for (int offset = 12; offset < 36; offset += 4)
        {
            record[offset + 1] = 1;
            record[offset + 3] = 1;
        }
        return new(0, 1, [.. record], [.. new byte[12]], [.. Enumerable.Repeat(ImmutableArray.CreateRange(new byte[60]), 57)],
            [.. Enumerable.Repeat(ImmutableArray.CreateRange(new byte[8]), 19)], [.. new byte[20]], 0, MagicSystemFixture.Create().Definitions)
        {
            NativeStatusPassiveFlags = passive
        };
    }

    [Theory]
    [InlineData(BattleWaitInteraction.Commands, false, true)]
    [InlineData(BattleWaitInteraction.ActionList, false, true)]
    [InlineData(BattleWaitInteraction.Target, false, false)]
    [InlineData(BattleWaitInteraction.MagicCastCount, false, false)]
    [InlineData(BattleWaitInteraction.SlotSearch, false, true)]
    [InlineData(BattleWaitInteraction.Target, true, true)]
    public void WaitClockUsesItsInteractionAndEscapeOwner(BattleWaitInteraction interaction, bool escape, bool waitAllows)
    {
        BattleWaitTimingRule policy = new(false, true, true, false, false);
        NativeBattleUiServices ui = NativeBattleUiServices.Initialize() with { WaitInteraction = interaction };
        NativeBattleUiServices restored = System.Text.Json.JsonSerializer.Deserialize<NativeBattleUiServices>(System.Text.Json.JsonSerializer.Serialize(ui))!;
        Assert.Equal(waitAllows, restored.AllowsAtb(1, true, policy, escape));
        Assert.True(restored.AllowsAtb(0, true, policy, escape));
        Assert.True(restored.AllowsAtb(1, false, policy, escape));
    }

    [Theory]
    [InlineData(0, 0, 0, 24000)]
    [InlineData(1, 1000, 212, 28000)]
    [InlineData(5, 333, 124, 44000)]
    [InlineData(2, 70, 16, 32000)]
    public void TimingBiasRetainsIntegerGaugeAndSummonChargeOrder(byte speed, ushort compatibility, ushort summonTicks, int maximum)
    {
        BattleAtbTimingRule atb = new(6, 50);
        BattleSummonTimingRule summon = new(4, 70, 3, 4);
        Assert.Equal(summonTicks, summon.Apply(speed, compatibility));
        BattleSession session = CreateHosted(new()
        {
            StatusTimingPolicy = new(Atb: atb, Summon: summon),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, Speed = 40 }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal, nativeBattleSpeed: speed);
        BattleCombatant caster = session.Combatants[0];
        Assert.Equal(maximum, caster.NativeAtb!.Maximum);
        StepHosted(session);
        Assert.Equal(45, caster.NativeAtb!.Current);
        BattleSession restored = session.ForkForContinuation();
        Assert.Equal(caster.NativeAtb, restored.Combatants[0].NativeAtb);
    }

    [Theory]
    [InlineData(0, 0, 14)]
    [InlineData(0, 34, 28)]
    [InlineData(0, 84, 78)]
    [InlineData(0, 85, 51)]
    [InlineData(200, 127, 100)]
    public void AssignedGuardianForceChangesThePreClampEntryRoll(int speed, byte random, int expectedPercent)
    {
        BattleInitialAtbRule rule = new(13, 48, 50, 28, 25);
        Assert.True(rule.AppliesTo(2, [13]));
        Assert.False(rule.AppliesTo(3, [13]));
        Assert.False(rule.AppliesTo(2, [12]));
        Assert.Equal(expectedPercent * (BattleSession.AtbMaximum / 100), BattleInitialAtb.Calculate(speed, random, rule));
    }

    [Theory]
    [InlineData(false, false, 0, 1)]
    [InlineData(true, false, 2500, 1)]
    [InlineData(true, true, 2500, 1)]
    [InlineData(true, false, 2500, 2)]
    public void AssignedGuardianForceRetainsQuarterGaugeAtAmbushAndRestore(bool assigned, bool knockedOut, int expectedPercentUnits, byte advantage)
    {
        BattleNativePlayerStatRules rules = BuildRules(0);
        BattleNativeCharacterGrowth growth = new(0, [.. new byte[6]]);
        int hp = rules.Project([], growth).MaximumHp;
        BattleSession session = new(new()
        {
            StatusTimingPolicy = new(InitialAtb: new(13, 48, 50, 28, 25)),
            NativeEntry = new(advantage == 1 ? (byte)0x20 : (byte)0x40, 0),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, NativePlayerStatRules = rules, NativeGrowth = growth,
                    EquipmentIds = assigned ? [13] : [], NativeStatus0 = knockedOut ? (ushort)1 : (ushort)0, CurrentHp = knockedOut ? 0 : hp, MaximumHp = hp,
                    NativeStatusResistances = rules.ProjectStatusResistances([]).ToArray() },
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.Normal);
        Assert.Equal(advantage, session.NativeEntryAdvantage);
        int expected = expectedPercentUnits * (BattleSession.AtbMaximum / 100) / 100;
        Assert.Equal(expected, session.Combatants[0].Atb);
        Assert.Equal(expected, DetachedExpandedAiFixture.Restore(session.Capture()).Combatants[0].Atb);
    }

    [Theory]
    [InlineData(true, 0x0200u, (ushort)0x80, true)]
    [InlineData(true, 0u, (ushort)0, false)]
    [InlineData(false, 0x0200u, (ushort)0, false)]
    public void AutoBerserkKeepsItsOwnMarkerAndUsesCompelledBehavior(bool enabled, uint passive, ushort marker, bool compelled)
    {
        BattleNativePlayerStatRules rules = BuildRules(passive);
        BattleNativeCharacterGrowth growth = new(0, [.. new byte[6]]);
        int hp = rules.Project([], growth).MaximumHp;
        BattleSession session = new(new()
        {
            StatusTimingPolicy = enabled ? new(AutoBerserk: new(0x0200)) : null,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, NativePlayerStatRules = rules, NativeGrowth = growth, MaximumHp = hp, CurrentHp = hp,
                    NativeStatusResistances = rules.ProjectStatusResistances([]).ToArray() },
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.Normal);
        BattleCombatant caster = session.Combatants[0];
        Assert.Equal(marker, caster.NativeStatus0);
        Assert.Equal(compelled, caster.IsBerserk);
        Assert.Equal(compelled, (session.ReadStatusPresentation(caster.Id).Saved & 0x20) != 0);
        Assert.Equal(0, caster.PersistentStatus);
        bool applied = Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(session, "TryApplyNativeStatus", caster, 5, 0x20u, false, 0, 0, (byte)255, false));
        Assert.Equal(!compelled, applied);
        DetachedExpandedAiFixture.InvokeBattle(session, "RemoveNativeStatuses", caster, (ushort)0x20, 0u, true);
        Assert.Equal(marker, caster.NativeStatus0);
        BattleSession restored = DetachedExpandedAiFixture.Restore(session.Capture());
        Assert.Equal(compelled, restored.Combatants[0].IsBerserk);
        Assert.Equal(marker, restored.Combatants[0].NativeStatus0);
    }
}
