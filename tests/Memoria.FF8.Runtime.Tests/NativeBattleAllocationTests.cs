using System.Collections.Immutable;
using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleAllocationTests
{
    [Fact]
    public void PhysicalRemovalPreservesTargetHpGaugeAndVisibilityWhileResettingTheCallerGauge()
    {
        NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
        BattleSession battle = CreateAllocationHost(new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true },
                new() { Id = "caller", Name = "Caller", InitialAtb = 1234, NativeAi = new([[29, 1, 0], [0], [0], [0], [0]], abilities, 0, []) },
                new() { Id = "removed", Name = "Removed", InitialAtb = 4567 }
            ]
        });
        BattleCombatant removed = battle.Combatants.Single(actor => actor.Id == "removed");
        NativeBattleAtbState expectedGauge = removed.NativeAtb!.Advance((byte)removed.Speed, 1, removed.NativeCombatantFlags, 0, 0);
        StepAllocation(battle);
        Assert.Equal(0, battle.Combatants.Single(actor => actor.Id == "caller").Atb);
        StepTo(battle, () => !removed.IsActive, "The model removal must reach its participant release callback.");
        Assert.Equal(expectedGauge.Display, removed.Atb);
        Assert.Equal(100, removed.CurrentHp);
        Assert.False(removed.IsActive);
        Assert.False(removed.Hidden);
        Assert.True(removed.Untargetable);
        Assert.Equal((ushort)1, (ushort)(battle.Capture().Combatants.Single(actor => actor.Id == "removed").NativeStatus!.Saved & 1));
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(RestoreAllocationHost(battle).Capture()));
    }

    [Fact]
    public void SameScenePrototypeCanOccupySeveralPhysicalSlotsAndRestoreWithoutReinitializing()
    {
        BattleSession battle = Create([52, 6, 52, 6, 0]);
        BattleSnapshot saved = battle.Capture();
        Assert.Equal(new[] { 4, 5 }, saved.Combatants.Where(actor => actor.Id.StartsWith("native-allocation-")).Select(actor => (int)actor.NativeParticipant!.OriginalSlot!.Value.Offset));
        Assert.Equal(2, saved.NativeAllocations.Length);
        Assert.All(saved.NativeAllocations, allocation => Assert.Equal(6, allocation.SceneSlot));
        Assert.False(battle.Combatants.Single(actor => actor.Id == "enemy-6").IsActive);
        Assert.Equal(JsonSerializer.Serialize(saved), JsonSerializer.Serialize(RestoreAllocationHost(battle).Capture()));
    }

    [Fact]
    public void Dynamic_allocation_uses_current_speed_entry_policy_and_preserves_the_single_draw()
    {
        BattleSession battle = Create([31, 6, 0], advanceClockDuringInitialization: false);
        NativeBattleRandomState expected = NativeBattleRandomState.Initialize(0).Draw(out byte entryRoll);
        BattleCombatant spawned = battle.Combatants.Single(actor => actor.Id == "native-allocation-1");
        // DispatchFrame advances existing gauges before DispatchAction drains the queued INIT callback and allocates this actor.
        int initialAtb = BattleInitialAtb.Calculate(spawned.Speed, entryRoll);
        Assert.Equal(initialAtb, spawned.Atb);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
        BattleSession restored = RestoreAllocationHost(battle, throughJson: true);
        NativeBattleAtbState expectedAdvance = spawned.NativeAtb!.Advance((byte)spawned.Speed, 1, spawned.NativeCombatantFlags, spawned.NativeStatus0, spawned.NativeStatus1);
        StepAllocation(battle);
        StepAllocation(restored);
        Assert.Equal(expectedAdvance.Display, spawned.Atb);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void ExplicitReplacementRetainsOldAllocationFactsAndUsesNewGeneration()
    {
        BattleSession battle = Create([52, 6, 59, 6, 4, 0]);
        BattleSnapshot saved = battle.Capture();
        BattleCombatant released = battle.Combatants.Single(actor => actor.Id == "native-allocation-1");
        BattleCombatant replacement = battle.Combatants.Single(actor => actor.Id == "native-allocation-2");
        Assert.False(released.IsActive);
        Assert.True(replacement.IsActive);
        Assert.Equal(4, saved.Combatants.Single(actor => actor.Id == replacement.Id).NativeParticipant!.OriginalSlot!.Value.Offset);
        Assert.Equal(replacement.Id, Assert.Single(battle.Events, item => item.Kind == "Activated").ActorId);
        Assert.Equal(2, saved.NativeAllocations[1].Generation);
        Assert.Equal(JsonSerializer.Serialize(saved), JsonSerializer.Serialize(RestoreAllocationHost(battle).Capture()));
    }

    [Fact]
    public void FifthEnemyCannotEscapeTheFourPhysicalEnemySlots()
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Create([52, 6, 52, 6, 52, 6, 52, 6, 0]));
        Assert.Contains("physical slots3..6", error.Message);
    }

    [Fact]
    public void PhysicalRemovalDoesNotInterpretItsOperandAsAScenePrototype()
    {
        BattleSession battle = Create([52, 6, 29, 1, 52, 6, 0]);
        Assert.False(battle.Combatants.Single(actor => actor.Id == "native-allocation-1").IsActive);
        Assert.True(battle.Combatants.Single(actor => actor.Id == "native-allocation-2").IsActive);
        Assert.Equal(new NativeBattleTargetRequestAdapter.OriginalPreviousOperand(4), battle.Capture().NativeLastAllocatedTarget);
    }

    [Fact]
    public void ExpandedOriginalSlotConditionAndActivationUsePackedActors()
    {
        byte[] init = [2, 15, 0, 0, 4, 0, 2, 0, 53, 4, 0];
        BattleSession battle = CreateExpanded(init, hiddenActor: true);
        BattleCombatant activated = battle.Combatants.Single(actor => actor.Id == "enemy-7");
        Assert.True(activated.IsActive);
        Assert.False(activated.Hidden);
        Assert.False(activated.Untargetable);
        Assert.False(activated.Suspended);
        Assert.Equal(7, activated.SceneSlot);
        Assert.Equal(BattleRosterSlot.Enemy(1), activated.Slot);
        Assert.Equal(1u, battle.Capture().Combatants.Single(actor => actor.Id == activated.Id).NativeParticipant!.Variables[0]);
        Assert.Equal(1, battle.Events.Count(entry => entry.Kind == "Activated" && entry.ActorId == activated.Id));
        AssertExpandedContinuation(battle);
    }

    [Fact]
    public void ExpandedReserveReplacementKeepsScenePrototypeAndRestoresWithoutReinitializing()
    {
        BattleSession battle = CreateExpanded([52, 6, 59, 6, 4, 52, 6, 0]);
        BattleCombatant prototype = battle.Combatants.Single(actor => actor.Id == "enemy-6");
        BattleCombatant released = battle.Combatants.Single(actor => actor.Id == "native-allocation-1");
        BattleCombatant replacement = battle.Combatants.Single(actor => actor.Id == "native-allocation-2");
        BattleCombatant reserved = battle.Combatants.Single(actor => actor.Id == "native-allocation-3");
        Assert.False(prototype.IsActive);
        Assert.Null(prototype.Slot);
        Assert.False(released.IsActive);
        Assert.Null(released.Slot);
        Assert.True(replacement.IsActive);
        Assert.False(replacement.Suspended);
        Assert.Equal(BattleRosterSlot.Enemy(1), replacement.Slot);
        Assert.True(reserved.IsActive);
        Assert.True(reserved.Hidden && reserved.Suspended && reserved.Untargetable);
        Assert.Equal(BattleRosterSlot.Enemy(2), reserved.Slot);
        Assert.Equal(6, replacement.SceneSlot);
        Assert.Equal(5, replacement.Level);
        BattleSnapshot snapshot = battle.Capture();
        Assert.Equal(new NativeBattleTargetRequestAdapter.OriginalPreviousOperand(5), snapshot.NativeLastAllocatedTarget);
        Assert.Equal(1u, snapshot.Combatants.Single(actor => actor.Id == replacement.Id).NativeParticipant!.Variables[0]);
        Assert.Equal(0u, snapshot.Combatants.Single(actor => actor.Id == reserved.Id).NativeParticipant!.Variables[0]);
        NativeBattleRandomState expected = NativeBattleRandomState.Initialize(0).Draw(out _).Draw(out _).Draw(out _);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(snapshot.Random));
        AssertExpandedContinuation(battle);
    }

    [Fact]
    public void ExpandedReplacementAcceptsSameBandLevelChangesAcrossPrivateRestore()
    {
        BattleSession battle = CreateExpanded([52, 6, 59, 6, 4, 0], levelCommands: true);
        battle.Combatants.Single(actor => actor.Id == "enemy-2").Suspended = true;
        BattleCombatant replacement = Assert.Single(battle.Combatants, actor => actor.Id == "native-allocation-2");
        Assert.True(replacement.IsActive);
        Assert.Equal(5, replacement.Level);

        battle.QueueNativePlayerCommand("party-0", replacement.Id, 34, 0);
        BattleSession restored = RestoreAllocationHost(battle);
        foreach (BattleSession candidate in new[] { battle, restored })
        {
            StepTo(candidate, () => candidate.ActiveAction is null && candidate.QueuedActions.Count == 0, "The queued level increase must complete.");
            Assert.Equal(10, candidate.Combatants.Single(actor => actor.Id == replacement.Id).Level);
            Assert.Single(candidate.Events, item => item.Kind == "LevelChanged" && item.TargetId == replacement.Id);
            BattleSession afterIncrease = RestoreAllocationHost(candidate);
            Assert.Equal(10, afterIncrease.Combatants.Single(actor => actor.Id == replacement.Id).Level);
            candidate.Combatants[0].Atb = BattleSession.AtbMaximum;
            candidate.QueueNativePlayerCommand("party-0", replacement.Id, 33, 0);
            StepTo(candidate, () => candidate.ActiveAction is null && candidate.QueuedActions.Count == 0, "The queued level decrease must complete.");
            Assert.Equal(5, candidate.Combatants.Single(actor => actor.Id == replacement.Id).Level);
            Assert.Equal(2, candidate.Events.Count(item => item.Kind == "LevelChanged" && item.TargetId == replacement.Id));
        }
        DetachedExpandedAiFixture.AssertSameContinuation(battle, restored);
    }

    [Fact]
    public void ExpandedDirectTargetResolvesAnOriginalPartySlotAlongsideExtraAllies()
    {
        byte[] turn = [43, 2, 7, 1, 6, 0];
        BattleSession battle = CreateExpanded([0], turn: turn);
        StepTo(battle, () => battle.ActiveAction is { NativeAction: not null, TargetRequest.Selection: NativeBattleTargetRequestAdapter.DeferredOperands }, "The selected enemy action must reach windup.");
        Assert.IsType<NativeBattleTargetRequestAdapter.DeferredOperands>(battle.ActiveAction!.TargetRequest.Selection);
        StepTo(battle, () => battle.Events.Any(entry => entry.Kind == "EffectContact"), "The deferred target must be resolved at contact.");
        Assert.Equal("party-2", Assert.Single(battle.Events, entry => entry.Kind == "EffectContact").TargetId);
        AssertExpandedContinuation(battle);
    }

    [Theory]
    [InlineData(false, "enemy-2")]
    [InlineData(true, "enemy-7")]
    public void ExpandedOpcode50RetainsUntargetableActorInOriginalSlot(bool disableReplacement, string expectedTarget)
    {
        byte[] turn = disableReplacement ? [50, 43, 4, 7, 1, 6, 0] : [43, 4, 7, 1, 6, 0];
        BattleSession battle = CreateExpanded([0], hiddenActor: true, turn: turn);
        StepTo(battle, () => battle.ActiveAction?.NativeAction is not null, "The selected enemy action must reach windup.");
        Assert.Equal(disableReplacement, battle.NativeScriptState.DisableAutomaticTargetReplacement);
        BattleSession restored = RestoreAllocationHost(battle, throughJson: true);
        for (int callback = 0; callback < 90 && !battle.Events.Any(entry => entry.Kind == "EffectContact"); callback++)
        {
            StepAllocation(battle);
            StepAllocation(restored);
        }
        Assert.Equal(expectedTarget, Assert.Single(battle.Events, entry => entry.Kind == "EffectContact").TargetId);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(true, "party-1")]
    [InlineData(false, "party-3")]
    public void ExpandedReplacementRespectsTheOriginalRangeForDirectButNotGenericSelectors(bool direct, string expectedTarget)
    {
        byte[] turn = [direct ? (byte)43 : (byte)4, 2, 7, 1, 6, 0];
        BattleSession battle = CreateExpanded([0], turn: turn, untargetableAlly: true);
        for (int callback = 0; callback < 90 && !battle.Events.Any(entry => entry.Kind == "EffectContact"); callback++)
        {
            StepAllocation(battle);
        }
        Assert.Equal(expectedTarget, Assert.Single(battle.Events, entry => entry.Kind == "EffectContact").TargetId);
    }

    [Fact]
    public void ExpandedDirectSelectionRetainsActiveTargetWhenNoPhysicalReplacementExists()
    {
        BattleSession battle = CreateExpanded([0], turn: [43, 2, 7, 1, 6, 0], untargetableOriginalAllies: 3);
        for (int callback = 0; callback < 90 && !battle.Events.Any(entry => entry.Kind == "EffectContact"); callback++)
        {
            StepAllocation(battle);
        }
        Assert.Equal("party-2", Assert.Single(battle.Events, entry => entry.Kind == "EffectContact").TargetId);
    }

    [Fact]
    public void ExpandedScriptedKoRetainsHitPointsAndTheAllocationWithoutDefeatCredit()
    {
        BattleSession battle = CreateExpanded([0], hiddenActor: true, turn: [8, 0]);
        StepTo(battle, () => battle.Events.Any(entry => entry.Kind == "Defeated"), "The authored KO must complete.");
        BattleCombatant caller = Assert.Single(battle.Combatants, actor => actor.Id == "enemy-2");
        Assert.True(caller.IsActive);
        Assert.False(caller.IsAlive);
        Assert.Equal(100, caller.CurrentHp);
        Assert.Equal(0, caller.Atb);
        Assert.Equal(BattleRosterSlot.Enemy(0), caller.Slot);
        Assert.Empty(battle.EnemyDefeats);
        Assert.Single(battle.Events, entry => entry.Kind == "Defeated" && entry.TargetId == caller.Id);
        AssertExpandedContinuation(battle);
    }

    [Fact]
    public void ExpandedDeathSequenceFreesItsSlotBeforeFirstFreeAllocationAfterJsonRestore()
    {
        BattleSession battle = CreateExpanded([8, 51, 31, 6, 0], hiddenActor: true, releasesOnDeath: true);
        BattleCombatant caller = Assert.Single(battle.Combatants, actor => actor.Id == "enemy-2");
        Assert.True(caller.IsActive);
        Assert.False(caller.IsAlive);
        BattleSession restored = RestoreAllocationHost(battle, throughJson: true);
        for (int callback = 0; callback < 90 && !battle.Events.Any(entry => entry.Kind == "NativeSpawn"); callback++)
        {
            StepAllocation(battle);
            StepAllocation(restored);
        }
        int release = Array.FindIndex(battle.Events.ToArray(), entry => entry.Kind == "NativeModelRemoved");
        int allocation = Array.FindIndex(battle.Events.ToArray(), entry => entry.Kind == "NativeSpawn");
        Assert.True(release >= 0 && allocation > release, ReadFixtureState(battle));
        Assert.False(caller.IsActive);
        Assert.Null(caller.Slot);
        Assert.Equal(BattleRosterSlot.Enemy(0), Assert.Single(battle.Combatants, actor => actor.Id == "native-allocation-1").Slot);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void ExpandedGraphicsBarrierOrdersEarlierActionThenAllocationAndActivationAcrossJson()
    {
        byte[] turn = [43, 2, 7, 1, 6, 51, 52, 6, 53, 209, 0];
        BattleSession battle = CreateExpanded([0], turn: turn);
        StepTo(battle, () => battle.ActiveAction?.NativeAction is not null, "The queued action must reach windup before the graphics barrier.");
        Assert.NotNull(battle.ActiveAction);
        Assert.DoesNotContain(battle.Combatants, actor => actor.Id == "native-allocation-1");
        BattleSession restored = RestoreAllocationHost(battle, throughJson: true);
        for (int callback = 0; callback < 120 && !battle.Events.Any(entry => entry.Kind == "Activated"); callback++)
        {
            StepAllocation(battle);
            StepAllocation(restored);
        }
        int contact = Array.FindIndex(battle.Events.ToArray(), entry => entry.Kind == "EffectContact");
        int allocation = Array.FindIndex(battle.Events.ToArray(), entry => entry.Kind == "NativeSpawn");
        int activation = Array.FindIndex(battle.Events.ToArray(), entry => entry.Kind == "Activated");
        Assert.True(contact >= 0 && allocation > contact && activation > allocation, ReadFixtureState(battle));
        BattleCombatant actor = Assert.Single(battle.Combatants, candidate => candidate.Id == "native-allocation-1");
        Assert.False(actor.Hidden);
        Assert.False(actor.Suspended);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    private static BattleSession CreateExpanded(byte[] init, bool hiddenActor = false, byte[]? turn = null, bool untargetableAlly = false, int untargetableOriginalAllies = 0, bool releasesOnDeath = false, bool levelCommands = false)
    {
        NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(8, 0, 1), 48).ToArray();
        NativeBattleEnemyLevel level = new(100, 10, 10, 10, 10, 10, new int[8], [], [], 0);
        NativeBattleEnemyTemplate template = new(5, Enumerable.Repeat(level, 101).ToArray()) { NativeStatusAllocation = new(0, 0, Enumerable.Repeat((byte)100, 40).ToImmutableArray()) };
        BattleCombatantDefinition prototype = new() { Id = "enemy-6", Name = "Prototype", SceneSlot = 6, Attack = level.Strength, Defense = level.Vitality, Magic = level.Magic, Spirit = level.Spirit, Speed = level.Speed, ElementDefenses = level.ElementDefenses, InitialActive = false, InitialHidden = true, InitialUntargetable = true, InitialSuspended = true, NativeTemplate = template, NativeAi = new([[18, 220, 1, 0], [0], [0], [0], [0]], abilities, 0, []) };
        BattleCombatantDefinition caller = prototype with { Id = "enemy-2", Name = "Caller", SceneSlot = 2, Level = 5, InitialActive = true, InitialHidden = false, InitialUntargetable = false, InitialSuspended = false, InitialAtb = turn is null ? 0 : BattleSession.AtbMaximum, NativeAi = new([init, turn ?? [0], [0], [0], [0]], abilities, 0, []) { DeathSequenceReleasesAllocation = releasesOnDeath } };
        BattleCombatantDefinition[] combatants = [.. Enumerable.Range(0, 4).Select(index => new BattleCombatantDefinition { Id = $"party-{index}", Name = $"Party {index}", IsPlayer = true, ModelId = index, InitialUntargetable = index < untargetableOriginalAllies || untargetableAlly && index == 2 }), caller, prototype];
        if (hiddenActor)
        {
            combatants = [.. combatants, prototype with { Id = "enemy-7", SceneSlot = 7, Level = 5, InitialActive = true, InitialHidden = true, InitialUntargetable = true, InitialSuspended = true }];
        }
        BattleNativeAction action = new(8, 1, 3, 0)
        {
            Name = "Test attack", MagicId = 0, AttackType = 1, Power = 10, HitCount = 1, TargetFlags = null, AttackFlags = 0, DamagePresentation = 4,
            Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = 0, PowerModifier = null,
            LevelModifier = null, RawRecord = [.. new byte[20]], SupplementalRecord = []
        };
        BattleDefinition definition = new() { UsesOriginalEnemySlots = true, NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(), Combatants = combatants, NativeActions = [action] };
        if (levelCommands)
        {
            combatants[0] = combatants[0] with { InitialAtb = BattleSession.AtbMaximum, NativeCommands = [new(33, "Level Down", 0x50, 0), new(34, "Level Up", 0x50, 0)] };
            BattleNativeAction levelUp = action with { Command = 34, ActionId = 0, Name = "Level Up", AttackType = 16, Power = 16, KernelSection = 10, StatusAttack = 255, TargetFlags = 0x50 };
            BattleNativeAction levelDown = levelUp with { Command = 33, Name = "Level Down", AttackType = 13, Power = 4 };
            ImmutableArray<NativeBattleDrawSlot> drawBand = [new(0, 0), new(0, 0), new(0, 0), new(0, 0)];
            ExpandedEnemyLevelProfile profile = new([.. Enumerable.Repeat(new ExpandedEnemyLevel(100, [10, 10, 10, 10, 10, 10], 0), 100)], [drawBand, drawBand, drawBand]);
            string?[] messages = new string?[96];
            messages[11] = " 0123456789";
            messages[88] = " Level ";
            messages[89] = "raised";
            messages[90] = "lowered";
            definition = definition with
            {
                NativeActions = [action, levelUp, levelDown],
                ExpandedEnemyLevels = ImmutableSortedDictionary<int, ExpandedEnemyLevelProfile>.Empty.Add(prototype.ModelId, profile),
                NativeGlobalMessages = messages,
                NativeMessageSpeed = 0,
                NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
                NativeFieldBattleMode = 0x200
            };
        }
        BattleSession battle = CreateAllocationHost(definition);
        DetachedExpandedAiFixture.InterpretLeadingInitializers(battle);
        if (!releasesOnDeath)
        {
            StepTo(battle, () => IsIdle(battle), "The initial callbacks must complete before the first turn.");
        }
        if (turn is not null)
        {
            DetachedExpandedAiFixture.InterpretScalarCallback(battle, "enemy-2", 1);
        }
        return battle;
    }

    private static void AssertExpandedContinuation(BattleSession battle)
    {
        BattleSession restored = RestoreAllocationHost(battle, throughJson: true);
        StepAllocation(battle);
        StepAllocation(restored);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    private static BattleSession Create(byte[] init, bool advanceClockDuringInitialization = true)
    {
        NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
        NativeBattleEnemyLevel level = new(100, 10, 10, 10, 10, 10, new int[8], [], [], 0);
        NativeBattleEnemyTemplate template = new(5, Enumerable.Repeat(level, 101).ToArray()) { NativeStatusAllocation = new(0, 0, Enumerable.Repeat((byte)100, 40).ToImmutableArray()) };
        BattleSession battle = CreateAllocationHost(new()
        {
            UsesOriginalEnemySlots = true,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "party-0", Name = "Party", IsPlayer = true },
                new() { Id = "enemy-2", Name = "Caller", SceneSlot = 2, NativeTemplate = template, NativeAi = new([init, [0], [0], [0], [0]], abilities, 0, []) },
                new() { Id = "enemy-6", Name = "Prototype", SceneSlot = 6, InitialActive = false, NativeTemplate = template, NativeAi = new([[0], [0], [0], [0], [0]], abilities, 0, []) }
            ]
        });
        DetachedExpandedAiFixture.InterpretLeadingInitializers(battle);
        StepTo(battle, () => IsIdle(battle), "The allocation callbacks must complete.", advanceClockDuringInitialization);
        return battle;
    }

    private static BattleSession CreateAllocationHost(BattleDefinition definition)
    {
        BattleSession host = CreateHosted(definition, BattleAtbMode.Normal, PrepareAllocationModel, atbSpeedMultiplier: 1, preserveSceneSlots: true);
        host.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        return host;
    }

    private static BattleSession RestoreAllocationHost(BattleSession battle, bool throughJson = false)
    {
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        if (throughJson)
        {
            BattleSnapshot logical = JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(snapshot))!;
            snapshot = logical with { QueuedActions = snapshot.QueuedActions, ActiveAction = snapshot.ActiveAction, PresentationContinuation = snapshot.PresentationContinuation, LogicalContinuation = snapshot.LogicalContinuation };
        }
        return RestoreHosted(snapshot, PrepareAllocationModel);
    }

    private static NativeBattleGraphicsBinding PrepareAllocationModel(BattleSession battle, BattleModelOwner owner, BattleRosterSlot slot)
    {
        BattleEnemyActorModel enemy = Assert.IsType<BattleEnemyActorModel>(owner);
        BattleCombatant actor = Assert.Single(battle.Combatants, actor => actor.Id == enemy.Actor.ActorId);
        byte modelId = checked((byte)(actor.ModelId + 16));
        NativeBattleGraphicsResource model = new([0, 0]) { AnimationFrames = [1], ModelLoadSources = [NativeBattleHostedSessionModelLoaderTests.EnemySource(modelId)] };
        return new(actor.Id, modelId, model) { InitialPosition = new(0, 0, 0) };
    }

    private static void StepTo(BattleSession battle, Func<bool> boundary, string description, bool advanceClock = true)
    {
        for (int frame = 0; frame < 64 && !boundary(); frame++)
        {
            StepAllocation(battle, advanceClock: advanceClock);
        }
        Assert.True(boundary(), description + " " + ReadFixtureState(battle));
    }

    private static void StepAllocation(BattleSession battle, bool advanceClock = true)
    {
        StepHosted(battle, advanceClock: advanceClock, advanceModelCallbacks: true);
    }

    private static bool IsIdle(BattleSession battle)
    {
        return battle.ActiveAction is null && battle.QueuedActions.Count == 0 && battle.Presentation!.Graphics.Descriptors.Queue.IsEmpty;
    }

    private static string ReadFixtureState(BattleSession battle)
    {
        BattlePresentationProcess process = battle.Presentation!;
        NativeBattleDescriptorState descriptors = process.Graphics.Descriptors;
        IEnumerable<string> queued = battle.QueuedActions.Select(action => action.RosterOperation?.GetType().Name ?? action.ExpandedAiCallback?.ToString() ?? action.ActorId);
        IEnumerable<string> graphics = descriptors.Queue.Select(slot => $"{descriptors.Packets[slot].Command}:{descriptors.Packets[slot].PriorityState}");
        IEnumerable<string> events = battle.Events.TakeLast(12).Select(entry => $"{entry.Kind}/{entry.ActorId}/{entry.TargetId}");
        return $"Frame {battle.Frame}; queued [{string.Join(", ", queued)}]; descriptors [{string.Join(", ", graphics)}]; loader {process.NativeModelLoader?.Task}; events [{string.Join(", ", events)}].";
    }
}
