using System.Collections.Immutable;
using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.EncounterModelLoadOwnershipTests;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class BattleEncounterAllocationTests
{
    [Fact]
    public void CopiesReserveTogetherPreserveExistingAllyAndActivateAfterArrival()
    {
        BattleSession battle = Create(1);
        BattleSnapshot before = battle.Capture();
        BattleEncounterAllocationState batch = LoadCopies(battle, "support", "assault");
        Assert.Equal(BattleEncounterAllocationPhase.Ready, batch.Phase);
        Assert.Equal(4, battle.Combatants.Count(actor => !actor.IsPlayer));
        Assert.True(battle.Combatants.Single(actor => actor.Id == "ally-0").IsActive);
        Assert.All(batch.ActorIds, id =>
        {
            BattleCombatant copy = battle.Combatants.Single(actor => actor.Id == id);
            Assert.False(copy.IsActive);
            Assert.True(copy.Hidden);
            Assert.True(copy.Untargetable);
            Assert.True(copy.Suspended);
            Assert.Equal(250, copy.MaximumHp);
            Assert.Equal(250, copy.CurrentHp);
            Assert.Equal(17, copy.Level);
            Assert.Equal(0, copy.Atb);
            Assert.All(battle.GetCombatantDefinition(id).NativeAi!.Scripts, script => Assert.Equal(new byte[] { 0 }, script));
            Assert.Empty(battle.GetCombatantDefinition(id).NativeAi!.Texts);
            Assert.Null(battle.GetCombatantDefinition(id).Rewards);
            Assert.Null(battle.GetCombatantDefinition(id).NativeMug);
        });
        Assert.Equal(JsonSerializer.Serialize(before.Random), JsonSerializer.Serialize(battle.Capture().Random));
        Assert.Equal(new[] { 5, 6 }, battle.Capture().Combatants.Where(actor => batch.ActorIds.Contains(actor.Id)).Select(actor => (int)actor.NativeParticipant!.OriginalSlot!.Value.Offset));
        battle.BeginEncounterAllocationArrival();
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(BattleEncounterAllocationPhase.Arriving, restored.EncounterAllocation!.Phase);
        restored.CompleteEncounterAllocationArrival();
        restored.CompleteEncounterAllocationArrival();
        Assert.All(batch.ActorIds, id => Assert.True(restored.Combatants.Single(actor => actor.Id == id).IsAlive));
        Assert.Single(restored.Events, item => item.Kind == "EncounterSpawn");
        Assert.Equal(2, restored.Capture().NativeAllocations.Length);
        Assert.Equal(batch.ActorIds, restored.BeginEncounterAllocation("fixture.summon", "original", "support", "assault").ActorIds);
    }

    [Fact]
    public void CapacityFailurePublishesNoActorAndDoesNotEvictExistingEnemies()
    {
        BattleSession battle = Create(ExpandedBattleFormation.MaximumEnemies - 2);
        string before = JsonSerializer.Serialize(battle.Capture());
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => battle.BeginEncounterAllocation("fixture.summon", "original", "support", "assault"));
        Assert.Contains("free enemy roster positions", error.Message);
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Fact]
    public void ResolvedCopyHpDoesNotReprojectFromNativeLevelTableOnRestore()
    {
        BattleSession battle = Create(0, 100);
        BattleEncounterAllocationState batch = LoadCopies(battle, "support", "assault");
        BattleSession restored = battle.ForkForContinuation();
        Assert.All(batch.ActorIds, id => Assert.Equal(250, restored.Combatants.Single(actor => actor.Id == id).MaximumHp));
    }

    [Fact]
    public void CopiesRetainImmutableInnateStatusesWithoutLivePoisonOrDouble()
    {
        BattleDefinition definition = Create(0).ReadDefinition();
        BattleCombatantDefinition original = definition.Combatants.Single(actor => actor.Id == "original");
        NativeBattleEnemyTemplate template = original.NativeTemplate! with { NativeStatusAllocation = new(0x40, 0x2020, original.NativeTemplate!.NativeStatusAllocation!.Resistances) };
        BattleSession battle = CreateAllocationHost(definition with { Combatants = definition.Combatants.Select(actor => actor.Id == "original" ? actor with { NativeTemplate = template, NativeStatus0 = 0x42, NativeStatus1 = 0x22020 } : actor).ToArray() });
        BattleEncounterAllocationState batch = LoadCopies(battle, "support", "assault");
        BattleSnapshot copies = battle.Capture();
        foreach (string id in batch.ActorIds)
        {
            NativeBattleStatusSnapshot status = copies.Combatants.Single(actor => actor.Id == id).NativeStatus!;
            Assert.Equal(0x40, status.Saved & 0x42);
            Assert.Equal(0x2020u, status.Battle & 0x22020);
        }
    }

    [Theory]
    [InlineData(1.0, 312)]
    [InlineData(1.5, 468)]
    public void TemplateHpMultiplierUsesComposedOriginalMaximumOnceAndRestoresResolvedCopies(double multiplier, int expectedMaximum)
    {
        BattleDefinition baseline = Create(0).ReadDefinition();
        BattleCombatantDefinition original = baseline.Combatants.Single(actor => actor.Id == "original");
        NativeBattleEnemyLevel level = original.NativeTemplate!.Levels[original.Level];
        original = original with { MaximumHp = EncounterActorProperties.ScaleMaximumHp(original.MaximumHp, 1.25), MaximumHpMultiplier = 1.25, CurrentHp = 80, Speed = level.Speed, Attack = level.Strength, Defense = level.Vitality, Magic = level.Magic, Spirit = level.Spirit, Evasion = level.Evasion, ElementDefenses = level.ElementDefenses.ToArray() };
        EncounterCompiledDefinition mod = new("fixture.encounter", "Classic", "fixture-hp", "original", 11,
            ImmutableDictionary<string, EncounterCompiledPolicy>.Empty.Add("fixture/policy", new("fixture/policy", [])), ImmutableDictionary<string, string>.Empty,
            ImmutableDictionary<string, EncounterCompiledTemplate>.Empty.Add("fixture/support", new("fixture/support", "original", "fixture/family", "fixture/policy", "fixture/arrival")),
            ImmutableDictionary<string, ImmutableArray<string>>.Empty, ImmutableDictionary<string, EncounterCompiledPresentation>.Empty, ImmutableDictionary<string, EncounterCompiledDamageRoute>.Empty, ImmutableDictionary<string, EncounterCompiledEventGate>.Empty, ImmutableDictionary<string, EncounterCompiledPlacement>.Empty,
            ImmutableDictionary<string, double>.Empty.Add("original/stats.maximumHpMultiplier", 1.25).Add("fixture/support/stats.maximumHpMultiplier", multiplier));
        BattleSession battle = CreateAllocationHost(baseline with { Combatants = baseline.Combatants.Select(actor => actor.Id == "original" ? original : actor).ToArray(), EncounterMod = mod });
        BattleEncounterAllocationState batch = LoadCopies(battle, "fixture/support", "assault");
        BattleCombatant support = battle.Combatants.Single(actor => actor.Id == batch.ActorIds[0]);
        Assert.Equal(expectedMaximum, support.MaximumHp);
        Assert.Equal(expectedMaximum, support.CurrentHp);
        Assert.Equal(312, battle.Combatants.Single(actor => actor.Id == batch.ActorIds[1]).MaximumHp);
        Assert.Equal(80, battle.Combatants.Single(actor => actor.Id == "original").CurrentHp);
        BattleSnapshot snapshot = battle.Capture();
        Assert.Equal(1, snapshot.NativeAllocations[0].ResolvedDefinition!.MaximumHpMultiplier);
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(expectedMaximum, restored.Combatants.Single(actor => actor.Id == support.Id).MaximumHp);
        Assert.Equal(expectedMaximum, restored.Combatants.Single(actor => actor.Id == support.Id).CurrentHp);
        Assert.Equal(312, restored.Combatants.Single(actor => actor.Id == "original").MaximumHp);
        Assert.Equal(80, restored.Combatants.Single(actor => actor.Id == "original").CurrentHp);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EncounterCopyRestoresLevelProjectionAndRequiresInstalledLevelTablesForChanges(bool expanded)
    {
        BattleDefinition definition = Create(0, projectedHp: 100).ReadDefinition();
        BattleNativeAction levelUp = definition.NativeActions[0] with { Command = 34, ActionId = 0, Name = "Level Up", AttackType = 16, Power = 16, KernelSection = 10, StatusAttack = 255, TargetFlags = 0x50 };
        BattleNativeAction levelDown = levelUp with { Command = 33, Name = "Level Down", AttackType = 13, Power = 4 };
        BattleCombatantDefinition party = definition.Combatants[0] with { InitialAtb = BattleSession.AtbMaximum, NativeCommands = [new(33, "Level Down", 0x50, 0), new(34, "Level Up", 0x50, 0)] };
        BattleCombatantDefinition source = definition.Combatants[1];
        NativeBattleEnemyTemplate template = source.NativeTemplate!;
        NativeBattleEnemyLevel[] levels = template.Levels.ToArray();
        levels[source.Level] = levels[source.Level] with { MaximumHp = 250 };
        source = source with { NativeTemplate = template with { Levels = levels } };
        ImmutableArray<NativeBattleDrawSlot> drawBand = [new(0, 0), new(0, 0), new(0, 0), new(0, 0)];
        ExpandedEnemyLevelProfile profile = new([.. levels.Skip(1).Select(level => new ExpandedEnemyLevel(level.MaximumHp, [10, 10, 10, 10, 10, 10], 0))], [drawBand, drawBand, drawBand]);
        string?[] messages = new string?[96];
        messages[11] = " 0123456789";
        messages[88] = " Level ";
        messages[89] = "raised";
        messages[90] = "lowered";
        definition = definition with
        {
            Combatants = [party, source],
            UsesOriginalEnemySlots = expanded,
            NativeActions = [definition.NativeActions[0], levelUp, levelDown],
            ExpandedEnemyLevels = expanded ? ImmutableSortedDictionary<int, ExpandedEnemyLevelProfile>.Empty.Add(source.ModelId, profile) : null,
            NativeGlobalMessages = messages,
            NativeMessageSpeed = 0,
            NativeFieldBattleMode = 0x200
        };
        BattleSession battle = CreateAllocationHost(definition);
        CompleteQueuedCommands(battle);
        BattleEncounterAllocationState batch = LoadCopies(battle, "support");
        battle.BeginEncounterAllocationArrival();
        battle.CompleteEncounterAllocationArrival();
        string copyId = Assert.Single(batch.ActorIds);

        BattleCombatant copied = battle.Combatants.Single(actor => actor.Id == copyId);
        Assert.Equal(17, copied.Level);
        Assert.Equal(250, copied.MaximumHp);
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(250, restored.Combatants.Single(actor => actor.Id == copyId).MaximumHp);

        if (!expanded)
        {
            Assert.Throws<NotSupportedException>(() => restored.QueueNativePlayerCommand(party.Id, copyId, 34, 0));
            Assert.Empty(restored.QueuedActions);
            return;
        }

        restored.QueueNativePlayerCommand(party.Id, copyId, 34, 0);
        CompleteQueuedCommands(restored);
        restored = restored.ForkForContinuation();
        Assert.Equal(34, restored.Combatants.Single(actor => actor.Id == copyId).Level);
        Assert.Equal(100, restored.Combatants.Single(actor => actor.Id == copyId).MaximumHp);

        restored.Combatants[0].Atb = BattleSession.AtbMaximum;
        restored.QueueNativePlayerCommand(party.Id, copyId, 33, 0);
        CompleteQueuedCommands(restored);
        restored = restored.ForkForContinuation();
        Assert.Equal(17, restored.Combatants.Single(actor => actor.Id == copyId).Level);
        Assert.Equal(250, restored.Combatants.Single(actor => actor.Id == copyId).MaximumHp);
        Assert.Equal(2, restored.Events.Count(item => item.Kind == "LevelChanged" && item.TargetId == copyId));
    }

    [Fact]
    public void BerserkCopyUsesInheritedPhysicalAbilityWithoutOriginalLifecycleCallbacks()
    {
        BattleSession battle = Create(0);
        BattleEncounterAllocationState batch = LoadCopies(battle, "support", "assault");
        battle.BeginEncounterAllocationArrival();
        battle.CompleteEncounterAllocationArrival();
        BattleCombatant copy = battle.Combatants.Single(actor => actor.Id == batch.ActorIds[0]);
        copy.Atb = BattleSession.AtbMaximum;
        copy.NativeStatus0 = 0x20;
        battle = battle.ForkForContinuation();
        copy = battle.Combatants.Single(actor => actor.Id == batch.ActorIds[0]);
        DetachedExpandedAiFixture.InvokeBattle(battle, "QueueExpandedAiCallback", copy, 1, null);
        for (int frame = 0; frame < 8 && battle.Presentation!.NativeActionPackets.ActionCount == 0; frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal((byte)1, battle.Presentation!.NativeActionPackets.ActionCount);
        NativeBattleActionHeaderSlot header = battle.Presentation!.NativeActionPackets.ReadHeader(new BattleActionHeaderReference(0));
        Assert.Equal(battle.Presentation!.NativeActionPackets.ModelAliases.DecodeLiteral(4), header.Source);
        Assert.Equal((byte)8, header.Command);
        Assert.Equal((byte)7, header.Sequence);
        Assert.Equal((ushort)1, header.Action);
        Assert.Equal((byte)1, battle.Presentation!.NativeActionPackets.ExportRetained().Headers[0].ReadOriginalByte(4));
        Assert.Equal(battle.Presentation!.NativeActionPackets.ModelAliases.DecodeLiteral(0), battle.Presentation!.NativeActionPackets.ReadContact(header.FirstContact).Primary.Recipient);
        Assert.DoesNotContain(battle.Events, item => item.Kind == "Message");
        Assert.Null(battle.GetCombatantDefinition(batch.ActorIds[0]).Rewards);
    }

    private static BattleSession Create(int allies, int projectedHp = 250)
    {
        NativeBattleEnemyLevel level = new(projectedHp, 10, 10, 10, 10, 10, Enumerable.Repeat(800, 8).ToArray(), [], [], 0);
        NativeBattleEnemyTemplate template = new(17, Enumerable.Repeat(level, 101).ToArray()) { NativeStatusAllocation = new(0, 0, Enumerable.Repeat((byte)100, 40).ToImmutableArray()) };
        NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(8, 7, 1), 48).ToArray();
        BattleNativeAction physical = new(8, 1, 3, 0) { MagicId = 0, AttackType = 1, Power = 1, HitCount = 1, TargetFlags = 0, AttackFlags = 1, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = new byte[20].ToImmutableArray(), SupplementalRecord = [] };
        List<BattleCombatantDefinition> actors =
        [
            new() { Id = "party", Name = "Party", IsPlayer = true },
            new() { Id = "original", Name = "Original", SceneSlot = 0, MaximumHp = 250, CurrentHp = 80, Level = 17, NativeTemplate = template, NativeAi = new([[0], [0], [0], [0], [0]], abilities, 0, []) }
        ];
        actors.AddRange(Enumerable.Range(0, allies).Select(index => new BattleCombatantDefinition { Id = "ally-" + index, Name = "Ally", SceneSlot = index + 1 }));
        return CreateAllocationHost(new() { Combatants = actors.ToArray(), NativeActions = [physical] });
    }

    private static BattleEncounterAllocationState LoadCopies(BattleSession battle, params string[] roles)
    {
        battle.BeginEncounterAllocation("fixture.summon", "original", roles);
        foreach (string _ in roles)
        {
            CompletePreparedModelLoad(battle);
        }
        BattleEncounterAllocationState batch = Assert.IsType<BattleEncounterAllocationState>(battle.EncounterAllocation);
        Assert.Equal(BattleEncounterAllocationPhase.Ready, batch.Phase);
        return batch;
    }

    private static void CompleteQueuedCommands(BattleSession battle)
    {
        for (int callback = 0; callback < 64 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); callback++)
        {
            StepHosted(battle);
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
    }
}
