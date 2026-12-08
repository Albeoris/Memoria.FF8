using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleScanTests
{
    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(159)]
    [InlineData(239)]
    public void NativeScanSetsTheExactComBitAndPreservesItAcrossPrivateContinuation(int model)
    {
        BattleSession battle = Create(model);

        Hit(battle);

        NativeScannedModels history = battle.Capture().NativeScannedModels!;
        Assert.True(history.Contains(model));
        int nativeModel = model + 16;
        Assert.Equal(1u << (nativeModel % 32), history.Words[nativeModel / 32]);
        Assert.True(battle.ForkForContinuation().Capture().NativeScannedModels!.SameValue(history));
        Assert.Single(battle.Events, entry => entry.Kind == "Scan");
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void RepeatedScanUsesTheActualSavedAlwaysShowOption(bool alwaysShow, int messages)
    {
        BattleSession battle = Create(alwaysShow: alwaysShow);
        Hit(battle);
        battle = battle.ForkForContinuation();

        Hit(battle);

        Assert.Equal(messages, battle.Events.Count(entry => entry.Kind == "Scan"));
        Assert.True(battle.Capture().NativeScannedModels!.Contains(1));
    }

    [Theory]
    [InlineData(61, false, false, 3, 0)]
    [InlineData(61, true, false, 1, 1)]
    [InlineData(77, false, false, 1, 1)]
    [InlineData(61, false, true, 1, 1)]
    public void Contact_flags_use_descriptor_model_history_and_preserve_success_bit_when_known_Scan_is_suppressed(int priorModel, bool alwaysShow, bool standard, byte flags, int messages)
    {
        BattleSession battle = Create(61, alwaysShow, history: Empty().Add(priorModel), standard: standard);
        NativeBattleContactPacket packet = Hit(battle);
        Assert.Equal(flags, packet.Primary.Flags2);
        Assert.Equal(messages, battle.Events.Count(entry => entry.Kind == "Scan"));
        NativeScannedModels after = battle.Capture().NativeScannedModels!;
        Assert.True(after.Contains(61));
        Assert.True(after.Contains(priorModel));
        Assert.Equal(after.Words, battle.ForkForContinuation().Capture().NativeScannedModels!.Words);
    }

    [Fact]
    public void UnknownOldHistoryFailsAtScanInsteadOfInventingAnEmptySavedBank()
    {
        BattleSession battle = Create(known: false);

        Assert.Contains("current saved model", Assert.Throws<NotSupportedException>(() => Hit(battle)).Message);
    }

    [Fact]
    public void MissingSnapshotHistoryAndBitClearingReceiptsAreRejected()
    {
        BattleSession battle = Create();
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(battle.CaptureForContinuation() with { NativeScannedModels = null }));
        NativeScannedModels before = Empty().Add(31);
        Assert.Throws<InvalidDataException>(() => NativeScannedModels.ValidateReceipt(before, Empty()));
    }

    [Fact]
    public void Enemy_scan_records_party_affinities_without_player_model_history_across_private_continuation()
    {
        BattleDefinition definition = CreateDefinition(known: false);
        BattleCombatantDefinition party = definition.Combatants[0] with { ModelId = 0, InitialAtb = 0, ElementDefenses = [700, 800, 850, 900, 1000, 800, 800, 800] };
        NativeBattleAiDefinition ai = new([[3, 1, 4, 201, 6, 0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(2, 0, 1), 48).ToArray(), 0, []);
        BattleCombatantDefinition enemy = definition.Combatants[1] with { NativeAi = ai, NativeCombatantFlags = 0x11, InitialAtb = BattleSession.AtbMaximum };
        BattleSession battle = CreateHosted(definition with { Combatants = [party, enemy] }, BattleAtbMode.Normal);
        for (int frame = 0; frame < 40 && battle.ScanKnowledge.Observations.IsEmpty; frame++)
        {
            StepHosted(battle);
        }
        BattleScanObservation observation = Assert.Single(battle.ScanKnowledge.Observations);
        Assert.Equal(BattleObserverSide.Enemy, observation.Observer);
        Assert.Equal("party", observation.TargetId);
        Assert.Equal(2m, observation.Affinities[0].DamageMultiplier);
        Assert.True(observation.Affinities[4].Absorbs);
        Assert.Null(battle.Capture().NativeScannedModels);
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(observation.Affinities, Assert.Single(restored.ScanKnowledge.Observations).Affinities);
        StepHosted(restored);
    }

    [Fact]
    public void PartyAndEnemyWithTheSameLocalNumberSetIndependentNativeBits()
    {
        NativeScannedModels empty = NativeScannedModels.FromNativeWords([0, 0, 0, 0, 0]);
        NativeScannedModels enemy = empty.Add(false, 4);
        Assert.True(enemy.Contains(false, 4));
        Assert.False(enemy.Contains(true, 4));
        NativeScannedModels both = enemy.Add(true, 4);
        Assert.True(both.Contains(false, 4));
        Assert.True(both.Contains(true, 4));
        Assert.Equal((1u << 4) | (1u << 20), both.ToVanillaWords()[0]);
    }

    [Fact]
    public void RecentScanPromotesUnambiguousLegacyHistoryWithoutDroppingAnyEntry()
    {
        NativeScannedModels legacy = Empty() with { Words = [1u << 19, 0, 0, 0, 1u << 31] };
        BattleSession battle = Create(144, history: legacy);
        Hit(battle);
        NativeScannedModels after = battle.Capture().NativeScannedModels!;
        Assert.True(after.Contains(19));
        Assert.True(after.Contains(144));
        Assert.True(after.Contains(159));
        Assert.Equal((1u << 15) | 1u, after.Words[5]);
        Assert.Throws<NotSupportedException>(() => after.ToVanillaWords());
        NativeScannedModels.ValidateReceipt(legacy, after);
        Assert.Throws<InvalidDataException>(() => NativeScannedModels.ValidateReceipt(after, legacy));
    }

    private static NativeScannedModels Empty()
    {
        return new(NativeInputConfiguration.OriginalInitHash, ImmutableArray.Create<uint>(0, 0, 0, 0, 0));
    }

    private static NativeBattleContactPacket Hit(BattleSession battle)
    {
        BattleCombatant caster = battle.Combatants.Single(item => item.IsPlayer);
        BattleCombatant recipient = battle.Combatants.Single(item => !item.IsPlayer);
        BattleActionDefinition action = battle.ActionDefinitions.Single();
        BattleNativeAction native = action.NativeAction!;
        BattleTargetRequest target = new(new BattleTargetSelection.Explicit([new BattleEnemyActorReference(recipient.Id)]), BattleTargetEligibility.Living, false, BattleTargetReplacement.None);
        BattleActionPresentation command = new(caster.Id, recipient.Id, BattleActionPhase.Windup, target, BattleAbility.Magic, 1) { NativeAction = native, NativeQueuedCommand = 2 };
        return ResolveInstalledNativeHitWithContact(battle, caster, recipient, command, action, native, null, false, null);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleContactPacket ResolveInstalledNativeHitWithContact(BattleSession battle, BattleCombatant actor, BattleCombatant recipient, BattleActionPresentation command, BattleActionDefinition action, BattleNativeAction native, BattleModelOwner? coverSource, bool preliminary, int? hpCostAmount);

    private static BattleSession Create(int enemyModel = 1, bool alwaysShow = false, bool known = true, NativeScannedModels? history = null, bool standard = false)
    {
        return CreateHosted(CreateDefinition(enemyModel, alwaysShow, known, history, standard), BattleAtbMode.Normal);
    }

    private static BattleDefinition CreateDefinition(int enemyModel = 1, bool alwaysShow = false, bool known = true, NativeScannedModels? history = null, bool standard = false)
    {
        BattleNativeAction scan = new(2, 1, 1, 1)
        {
            MagicId = 1,
            AttackType = 12,
            Power = 0,
            HitCount = 1,
            TargetFlags = 0x50,
            AttackFlags = 1,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = null,
            StatusAttack = 0,
            Statuses0 = 0,
            Statuses1 = 0,
            Hit = null,
            Critical = null,
            PowerModifier = null,
            LevelModifier = null,
            RawRecord = [],
            SupplementalRecord = []
        };
        return new()
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Name = "Native Scan component",
            NativeScannedModels = known ? history ?? Empty() : null,
            NativeScanAlwaysShow = alwaysShow,
            Tuning = new() { UseStandardScan = standard },
            NativeActions = [scan],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Scan", BattleActionEffect.Native, 0, false) { NativeAction = scan }],
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, MagicStocks = [new(1, 2)], Abilities = [BattleAbility.Attack, BattleAbility.Magic], NativeCommands = [new(2, "Scan", 0x50, 1)] },
                new() { Id = "enemy", Name = "Enemy", ModelId = enemyModel }
            ]
        };
    }
}
