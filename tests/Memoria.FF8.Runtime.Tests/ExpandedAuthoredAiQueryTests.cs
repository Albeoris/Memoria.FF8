using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class ExpandedAuthoredAiQueryTests
{
    [Fact]
    public void ModelQueriesKeepOriginalOwnershipThroughReleaseAndReplacement()
    {
        byte[] initial = [.. Probe(8, 0, 44, 220), .. Probe(9, 0, 44, 221), 0];
        byte[] afterRelease = [.. Probe(8, 0, 44, 222), .. Probe(9, 0, 44, 223), 0];
        byte[] afterReplacement = [.. Probe(8, 0, 44, 224), .. Probe(9, 0, 44, 225), .. Probe(8, 0, 3, 226), .. Probe(9, 0, 3, 227), 0];
        BattleSession battle = Start(initial, turn: afterRelease, counter: afterReplacement, additionalModel: 31);
        DetachedExpandedAiFixture.InvokeBattle(battle, "ApplyExpandedModelRelease", Actor(battle, "original"));
        ExecuteTurn(battle);
        Allocate(battle, sceneSlot: 2, physicalSlot: 4);
        DetachedExpandedAiFixture.InterpretScalarCallback(battle, "caller", 2);
        BattleCombatant caller = Actor(battle, "caller");
        Assert.Equal(new uint[] { 1, 1, 1, 0, 0, 0, 1, 1 }, caller.AiVariables);
        Assert.Null(Actor(battle, "original").NativeActorIndex);
        Assert.Equal(4, Actor(battle, "native-allocation-1").NativeActorIndex);
        Assert.Null(Actor(battle, "additional").NativeActorIndex);
        Assert.True(Actor(battle, "additional").IsAlive);
    }

    [Fact]
    public void Model255IncludesAnInactiveOriginalAllyButExcludesAnInactiveAddedAlly()
    {
        BattleSession battle = Start([0], turn: [.. Probe(8, 0, 255, 220), 0]);
        Actor(battle, "ally-3").IsActive = false;
        ExecuteTurn(battle);
        Assert.Equal(0u, Actor(battle, "caller").AiVariables[0]);

        BattleSession original = Start([0], turn: [.. Probe(8, 0, 255, 220), 0]);
        Actor(original, "ally-0").IsActive = false;
        ExecuteTurn(original);
        Assert.Equal(1u, Actor(original, "caller").AiVariables[0]);
    }

    [Theory]
    [InlineData("original", true)]
    [InlineData("additional", false)]
    [InlineData("ally-3", true)]
    public void LastAttackerModelComparesOwnedIdentity(string attackerId, bool matches)
    {
        byte model = attackerId == "ally-3" ? (byte)3 : (byte)44;
        BattleSession battle = Start([0], turn: [.. Probe(10, 203, model, 220), 0], hiddenOriginal: true);
        BattleSnapshot saved = battle.Capture();
        BattleSession restored = Restore(saved with
        {
            Combatants = saved.Combatants.Select(actor => actor.Id == "caller"
                ? actor with { NativeParticipant = actor.NativeParticipant! with { LastAttackerId = attackerId } }
                : actor).ToArray()
        });
        ExecuteTurn(restored);
        Assert.Equal(matches ? 1u : 0u, Actor(restored, "caller").AiVariables[0]);
    }

    [Theory]
    [InlineData(80, 44, BattleTargetSide.Enemies, 4, null)]
    [InlineData(150, 44, BattleTargetSide.Allies, 15, null)]
    [InlineData(80, 201, BattleTargetSide.Enemies, null, "additional")]
    public void FilterAllNormalizesToAnAuthoredSideAndRecordsTheFirstMatch(int originalAllyHp, byte selector, BattleTargetSide side, int? originalOperand, string? firstMatch)
    {
        BattleSession battle = Start([38, 1, selector, 0, 203, 7, 1, 6, 0], originalAllyHp: originalAllyHp, configure: fixture =>
        {
            Actor(fixture, "ally-3").CurrentHp = 80;
            Actor(fixture, "additional").CurrentHp = selector == 201 ? 300 : 80;
        });
        BattleAttackCommand command = Assert.Single(battle.QueuedActions);
        Assert.Equal(side, Assert.IsType<BattleTargetSelection.SideGroup>(command.TargetRequest.Selection).Side);
        BattlePreviousTarget? previous = Actor(battle, "caller").PreviousAiTarget;
        if (originalOperand is int operand)
        {
            Assert.Equal(operand, Assert.IsType<NativeBattleTargetRequestAdapter.OriginalPreviousOperand>(previous).Operand);
        }
        else
        {
            Assert.Equal(firstMatch, Assert.IsType<BattlePreviousTarget.Actor>(previous).Reference.ActorId);
        }
        string[] expected = side == BattleTargetSide.Allies
            ? ["ally-0", "ally-1", "ally-2", "ally-3"]
            : ["caller", "original", "additional"];
        Assert.Equal(expected, Targets(battle, command.TargetRequest));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FreshPartyGroupUsesLateRawAvailabilityAndRestoresWithoutDrawing(bool originalSlots)
    {
        BattleNativeAction action = Action() with { AttackType = 1, AttackFlags = 0x83, Hit = 255 };
        BattleSession battle = Start([4, 204, 7, 1, 6, 0], allyStatuses: true, action: action, originalSlots: originalSlots);
        BattleSnapshot saved = battle.Capture();
        BattleAttackCommand queued = Assert.Single(saved.QueuedActions);
        BattleTargetRequest request = queued.TargetRequest;
        Assert.Equal(BattleTargetSide.Allies, Assert.IsType<BattleTargetSelection.SideGroup>(request.Selection).Side);
        Assert.True(request.AllowsKnockedOutAllies);
        string[] expected = ["ally-0", "ally-1", "ally-2", "ally-3"];
        Assert.Equal(expected, Targets(battle, request));
        BattleSession restored = Restore(saved);
        Assert.Equal(JsonSerializer.Serialize(saved.Random), JsonSerializer.Serialize(restored.Capture().Random));
        Assert.Equal(expected, Targets(restored, request));
        Assert.Equal(JsonSerializer.Serialize(saved.Random), JsonSerializer.Serialize(restored.Capture().Random));
        AssertPreparedContacts(battle, restored, expected);
    }

    [Fact]
    public void EnemyGroupResolvesAddedAndNewlyAllocatedActors()
    {
        BattleSession battle = Start([4, 205, 7, 1, 6, 0]);
        Allocate(battle, sceneSlot: 2, physicalSlot: 5);
        BattleSnapshot saved = battle.Capture();
        BattleTargetRequest request = Assert.Single(saved.QueuedActions).TargetRequest;
        Assert.Equal(BattleTargetSide.Enemies, Assert.IsType<BattleTargetSelection.SideGroup>(request.Selection).Side);
        string[] expected = ["caller", "original", "native-allocation-1", "additional"];
        BattleSession restored = Restore(saved);
        Assert.Equal(expected, Targets(battle, request));
        Assert.Equal(expected, Targets(restored, request));
        AssertPreparedContacts(battle, restored, expected);
    }

    [Fact]
    public void AllGroupResolvesBothLogicalSides()
    {
        BattleSession battle = Start([4, 206, 7, 1, 6, 0]);
        BattleTargetRequest request = Assert.Single(battle.QueuedActions).TargetRequest;
        Assert.Equal(BattleTargetSide.Both, Assert.IsType<BattleTargetSelection.SideGroup>(request.Selection).Side);
        Assert.Equal(new[] { "ally-0", "ally-1", "ally-2", "ally-3", "caller", "original", "additional" }, Targets(battle, request));
    }

    [Fact]
    public void Selector208QueuesBeforeAlliesAreEligibleAndSelectsAtHitPlanning()
    {
        BattleSession battle = Start([4, 208, 7, 1, 6, 0], noEligibleAllies: true);
        BattleTargetRequest request = Assert.Single(battle.QueuedActions).TargetRequest;
        NativeBattleRandomState? before = battle.Capture().Random;
        Assert.Equal(BattleSide.Allies, Assert.IsType<BattleTargetSelection.RandomOnSide>(request.Selection).Side);
        Assert.Equal(0, Assert.IsType<NativeBattleTargetRequestAdapter.OriginalPreviousOperand>(Actor(battle, "caller").PreviousAiTarget).Operand);
        Assert.Empty(Targets(battle, request));

        Actor(battle, "ally-3").Untargetable = false;
        Assert.Equal("ally-3", Assert.Single(Targets(battle, request)));
        DetachedExpandedAiFixture.AssertSameRandom(before, battle.Capture().Random);
        AssertPreparedContacts(battle, Restore(battle.Capture()), ["ally-3"]);
    }

    [Fact]
    public void Selector209ResolvesTheCurrentOriginalAllocationAfterTheSlotIsReused()
    {
        BattleSession battle = Start([0], turn: [4, 209, 7, 1, 6, 0]);
        Allocate(battle, sceneSlot: 2, physicalSlot: 4);
        ExecuteTurn(battle);
        BattleTargetRequest request = Assert.Single(battle.QueuedActions).TargetRequest;
        Assert.IsType<NativeBattleTargetRequestAdapter.DeferredOperands>(request.Selection);
        Assert.Equal("native-allocation-1", Assert.Single(Targets(battle, request)));
        Allocate(battle, sceneSlot: 2, physicalSlot: 4);
        Assert.Null(Actor(battle, "native-allocation-1").Slot);
        Assert.Equal("native-allocation-2", Assert.Single(Targets(battle, request)));
        Assert.Equal(4, Assert.IsType<NativeBattleTargetRequestAdapter.OriginalPreviousOperand>(Actor(battle, "caller").PreviousAiTarget).Operand);
        BattleSession restored = Restore(battle.Capture());
        Assert.Equal("native-allocation-2", Assert.Single(Targets(restored, Assert.Single(restored.QueuedActions).TargetRequest)));
    }

    [Fact]
    public void DrawReadsFirstOriginalAllocationFromThePreviousQueuedGroup()
    {
        BattleSession battle = Start([4, 204, 7, 1, 6, 41, 0], drawStocks: true);
        BattleSnapshot saved = battle.Capture();
        BattleCombatant caller = Actor(battle, "caller");
        Assert.False(Actor(battle, "ally-0").IsAlive);
        Assert.Equal(0, Assert.IsType<NativeBattleTargetRequestAdapter.OriginalPreviousOperand>(caller.PreviousAiTarget).Operand);
        Assert.Equal((byte)1, caller.NativeDrawnSpell);
        BattleSession restored = Restore(saved);
        Assert.Equal(0, Assert.IsType<NativeBattleTargetRequestAdapter.OriginalPreviousOperand>(Actor(restored, "caller").PreviousAiTarget).Operand);
        Assert.Equal((byte)1, Actor(restored, "caller").NativeDrawnSpell);
        AssertPreparedContacts(battle, restored, ["ally-1", "ally-2", "ally-3"]);
    }

    private static byte[] Probe(byte subject, byte selector, byte value, byte variable)
    {
        return [2, subject, selector, 0, value, 0, 3, 0, 14, variable, 1];
    }

    private static BattleSession Start(byte[] init, byte[]? turn = null, bool hiddenOriginal = false, int originalAllyHp = 80, bool allyStatuses = false, BattleNativeAction? action = null, bool originalSlots = true, bool drawStocks = false, bool noEligibleAllies = false, byte[]? counter = null, int additionalModel = 28, Action<BattleSession>? configure = null)
    {
        BattleCombatantDefinition[] allies = Enumerable.Range(0, 4).Select(index => new BattleCombatantDefinition
        {
            Id = $"ally-{index}", Name = $"Ally {index}", ModelId = index, IsPlayer = true, MaximumHp = 300, NativeDeathCount = 0, InitialUntargetable = noEligibleAllies,
            CurrentHp = drawStocks && index == 0 ? 0 : index == 0 ? originalAllyHp : allyStatuses && index == 1 ? 0 : index == 3 ? 250 : 80,
            NativeStatus0 = drawStocks && index == 0 ? (ushort)1 : allyStatuses ? (ushort)(index == 1 ? 1 : index == 2 ? 4 : 0) : (ushort)0,
            NativeMagicInventory = drawStocks && index is 0 or 3 ? [new NativeMagicStock(index == 0 ? (byte)1 : (byte)2, 10), .. Enumerable.Repeat(new NativeMagicStock(0, 0), 31)] : null
        }).ToArray();
        NativeBattleEnemyLevel level = new(100, 10, 10, 10, 10, 10, new int[8], [], [], 0);
        NativeBattleEnemyTemplate template = new(5, Enumerable.Repeat(level, 101).ToArray())
        {
            NativeStatusAllocation = new(0, 0, Enumerable.Repeat((byte)100, 40).ToImmutableArray())
        };
        BattleCombatantDefinition Original(string id, int slot, int model, bool active) => new()
        {
            Id = id, Name = id, SceneSlot = slot, ModelId = model, InitialActive = active, Level = 5, NativeTemplate = originalSlots ? template : null,
            MaximumHp = level.MaximumHp, CurrentHp = level.MaximumHp, Attack = level.Strength, Defense = level.Vitality,
            Magic = level.Magic, Spirit = level.Spirit, Speed = level.Speed, Evasion = level.Evasion, ElementDefenses = level.ElementDefenses
        };
        BattleCombatantDefinition caller = Original("caller", 0, 29, true) with
        {
            InitialAtb = turn is null ? 0 : BattleSession.AtbMaximum,
            NativeAi = new([init, turn ?? [0], counter ?? [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, [])
        };
        BattleCombatantDefinition original = Original("original", 1, 28, true) with { InitialHidden = hiddenOriginal, InitialUntargetable = hiddenOriginal };
        BattleCombatantDefinition added = new()
        {
            Id = "additional", Name = "Additional", SceneSlot = 8, ModelId = additionalModel, Level = 5, MaximumHp = 300, CurrentHp = 300,
            NativeTemplate = template with { Levels = Enumerable.Repeat(level with { MaximumHp = 300 }, 101).ToArray() },
            RewardSlot = 8, Rewards = new(10, 0, 20, 30, 255, false, 0, Enumerable.Repeat(new BattleStock(0, 0), 12).ToImmutableArray())
        };
        BattleCombatantDefinition[] enemies = originalSlots ? [caller, original, Original("reserve", 2, 30, false), added] : [caller, original];
        string?[] messages = new string?[119];
        messages[11] = " ";
        messages[19] = "Draw";
        messages[118] = "!";
        BattleSession battle = new(new BattleDefinition
        {
            UsesOriginalEnemySlots = originalSlots, Combatants = [.. allies, .. enemies],
            AddedEnemySources = originalSlots ? ImmutableSortedDictionary<int, BattleEnemyRosterSource>.Empty.Add(8, new(2, 0, new string('A', 64))) : null,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(), InitialRandom = NativeBattleRandomState.ForecastPhase(3),
            NativeActions = [action ?? Action(), Action() with { Command = 2, Name = "Fire" }],
            NativeGlobalMessages = messages, NativeMessageSpeed = 0
        }, BattleAtbMode.Normal);
        foreach (BattleCombatant actor in battle.Combatants.Where(actor => actor.Slot is not null && actor.NativeTemplate is not null))
        {
            actor.BindNativeLevel(actor.Level);
        }
        configure?.Invoke(battle);
        DetachedExpandedAiFixture.InterpretLeadingInitializers(battle);
        return battle;
    }

    private static BattleNativeAction Action()
    {
        return new(8, 1, 3, 0)
        {
            Name = "Zero contact", MagicId = 0, AttackType = 0, Power = 0, HitCount = 1, TargetFlags = null, AttackFlags = 3, DamagePresentation = 0,
            Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null,
            LevelModifier = null, RawRecord = [.. new byte[20]], SupplementalRecord = []
        };
    }

    private static BattleCombatant Actor(BattleSession battle, string id) => Assert.Single(battle.Combatants, actor => actor.Id == id);

    private static string[] Targets(BattleSession battle, BattleTargetRequest request)
    {
        return Assert.IsType<BattleCombatant[]>(DetachedExpandedAiFixture.InvokeBattle(battle, "ResolveBattleTargets", request, false)).Select(actor => actor.Id).ToArray();
    }

    private static BattleSession Restore(BattleSnapshot saved) => BattleSession.Restore(saved);

    private static void ExecuteTurn(BattleSession battle)
    {
        DetachedExpandedAiFixture.InterpretScalarCallback(battle, "caller", 1);
        Assert.Equal((byte)1, Actor(battle, "caller").AiTurnCount);
    }

    private static void Allocate(BattleSession battle, int sceneSlot, byte physicalSlot)
    {
        int generation = battle.Capture().NativeAllocations.Length + 1;
        NativeBattleEnemyAllocation allocation = new($"native-allocation-{generation}", sceneSlot, generation);
        BattleRosterMutation mutation = new(new BattleEnemyActorReference("caller"), [new(allocation, NativeBattleSlots.Decode(physicalSlot), NativeBattleModelSlot.Decode(physicalSlot), ReplaceOccupant: true)]);
        DetachedExpandedAiFixture.InvokeBattle(battle, "ApplyRosterMutation", mutation);
        BattleCombatant actor = Actor(battle, allocation.Id);
        DetachedExpandedAiFixture.InvokeBattle(battle, "InitializeNativeAllocatedStatistics", actor);
        DetachedExpandedAiFixture.InvokeBattle(battle, "RecordLastNativeAllocation", actor);
    }

    private static void AssertPreparedContacts(BattleSession battle, BattleSession restored, string[] expected)
    {
        var (targets, liveRandom) = PrepareContacts(battle);
        var (restoredTargets, restoredRandom) = PrepareContacts(restored);
        Assert.Equal(expected, targets);
        Assert.Equal(targets, restoredTargets);
        DetachedExpandedAiFixture.AssertSameRandom(liveRandom, restoredRandom);
    }

    private static (string[] Targets, NativeBattleRandomState? Random) PrepareContacts(BattleSession battle)
    {
        var (candidate, invocation) = DetachedExpandedAiFixture.PrepareQueuedInvocation(battle);
        return (invocation.Contacts.Select(contact => contact.RecipientId).ToArray(), candidate.Capture().Random);
    }
}
