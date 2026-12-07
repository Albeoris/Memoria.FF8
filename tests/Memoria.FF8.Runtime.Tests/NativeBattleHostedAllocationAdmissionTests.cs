using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleHostedAllocationAdmissionTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly BattlePartyActorModel Ally = new(new("ally"));
    private static readonly BattleEnemyActorModel Old = new(new("enemy"));
    private static readonly BattleEnemyActorModel New = new(new("native-allocation-1"));
    private static readonly NativeBattleModelSlot Slot = NativeBattleModelSlot.Decode(3);

    [Fact]
    public void Prepared_load_keeps_old_alias_until_102_and_rejects_stale_publication()
    {
        BattlePresentationProcess child = Fixture();
        var load = Admission();
        BattlePresentationProcess.HostedDispatchControls controls = new([load.Load, new BattlePresentationProcess.HostedDispatchControl.AllocationStatistics(), new BattlePresentationProcess.HostedDispatchControl.ActivateOriginal(Slot), new BattlePresentationProcess.HostedDispatchControl.AllocationGate()], []);
        NativeBattleGraphicsState originalGraphics = child.Graphics;
        NativeBattleActionPacketsState originalPackets = child.NativeActionPackets;
        Assert.Throws<InvalidDataException>(() => child.PrepareHostedDispatch([], controls: controls));
        Assert.Same(originalGraphics, child.Graphics);
        Assert.Same(originalPackets, child.NativeActionPackets);

        var prepared = child.PrepareHostedDispatch([], controls: controls, allocations: [load]);
        var stale = child.PrepareHostedDispatch([], controls: controls, allocations: [load]);
        Assert.Equal(new ushort[] { 102, 113, 113, 10 }, prepared.Admitted.Descriptors.Queue.Select(slot => prepared.Admitted.Descriptors.Packets[slot].Command));
        Assert.False(prepared.Admitted.ActorModels.Contains(New));
        Assert.Equal(Old, prepared.Packets.ModelAliases.DecodeLiteral(3));
        child.ValidatePreparedHostedDispatch(prepared);
        child.CommitHostedDispatch(prepared);
        Assert.Throws<InvalidOperationException>(() => child.ValidatePreparedHostedDispatch(stale));
        int slot = child.Graphics.Descriptors.Queue[0];
        var plan = Assert.IsType<NativeBattleDescriptorModelSubject.PlannedLoad>(child.Graphics.Descriptors.Packets[slot].ModelSubject);
        var (reboundReady, rebound) = TryRebind(child, child.Graphics, plan, slot);
        Assert.True(reboundReady);
        Assert.False(rebound.ActorModels.Contains(Old));
        Assert.True(rebound.ActorModels.Contains(New));
        NativeBattleModelLifecycleServices frame = new(ImmutableDictionary<BattleModelOwner, NativeBattleModelActorFacts>.Empty
            .Add(Ally, new("ally", true, 1, 0, 0))
            .Add(Old, new("enemy", false, 0, 0, 0))
            .Add(New, new("native-allocation-1", false, 0, 0, 0)));
        frame.Validate(prepared.Packets.Roster, prepared.Admitted);
        frame.ValidateCurrentModels(child.HostedPlannedModelRoster, rebound);
        Assert.True(frame.Facts.ContainsKey(Old));
        Assert.Throws<InvalidDataException>(() => frame.Validate(child.HostedPlannedModelRoster, rebound));
        Assert.Throws<InvalidDataException>(() => frame.ValidateCurrentModels(child.HostedPlannedModelRoster, prepared.Admitted));
        BattleEnemyActorModel future = new(new("native-allocation-2"));
        Assert.Throws<InvalidDataException>(() => frame.ValidateCurrentModels(new([Ally, New, future]), rebound));
        Assert.Equal(New, child.NativeActionPackets.ModelAliases.DecodeLiteral(3));
        Assert.Equal(Ally, child.NativeActionPackets.ModelAliases.DecodeLiteral(0));
    }

    [Fact]
    public void Recompute_prepares_new_generation_after_existing_104_and_10_without_touching_either()
    {
        BattlePresentationProcess child = Fixture();
        NativeBattleActionHeaderPreparation source = new(Ally, 1, 0, -1, 0, 0, null);
        NativeBattleContactPacket contact = new(new(Old, 0, 1, 0, 0, 0, 0), null);
        var initial = child.PrepareHostedDispatch([new(source, [contact])], dispatchAppended: true, completion: new(0x47DE70, Ally, "ally"));
        long token = child.PublishHostedAction(initial);
        NativeBattleDescriptorState existing = child.Graphics.Descriptors;
        var load = Admission();
        BattlePresentationProcess.HostedDispatchHeader nested = new(new(New, 2, 0, -1, 13, 107, null), [new(new(Ally, 0, 1, 0, 0, 3, 0), null)]);

        Assert.Throws<InvalidDataException>(() => child.PrepareHostedContactReplacement(token, [contact], append: [nested]));
        var next = child.PrepareHostedContactReplacement(token, [contact], append: [nested], allocations: [load]);
        Assert.Same(existing, child.Graphics.Descriptors);
        Assert.Equal(Old, child.NativeActionPackets.ModelAliases.DecodeLiteral(3));
        child.PublishHostedContactReplacement(next);
        Assert.Same(existing, child.Graphics.Descriptors);
        Assert.Equal(new ushort[] { 104, 10 }, existing.Queue.Select(slot => existing.Packets[slot].Command));
        Assert.Equal(New, child.NativeActionPackets.ReadHeader(Assert.Single(next.AppendedHeaders)).Source);
        Assert.False(child.Graphics.ActorModels.Contains(New));
        Assert.Equal(Old, child.NativeActionPackets.ModelAliases.DecodeLiteral(3));
        Assert.Throws<InvalidOperationException>(() => child.ValidatePreparedHostedContactReplacement(next));
    }

    [Fact]
    public void Rebind_waits_for_reached_model_work_but_rejects_a_later_reference_to_the_retiring_owner()
    {
        BattlePresentationProcess child = Fixture();
        var load = Admission();
        var controls = new BattlePresentationProcess.HostedDispatchControls([load.Load], []);
        var prepared = child.PrepareHostedDispatch([], controls: controls, allocations: [load]);
        child.CommitHostedDispatch(prepared);
        NativeBattleGraphicsState graphics = child.Graphics;
        int slot = graphics.Descriptors.Queue[0];
        var plan = Assert.IsType<NativeBattleDescriptorModelSubject.PlannedLoad>(graphics.Descriptors.Packets[slot].ModelSubject);
        NativeBattleAuxiliaryState aux = graphics.Auxiliary.AppendModelRing(NativeBattleAuxiliaryKind.ModelStatus50A000, Old, child.NativeActionPackets.ModelAliases).State;
        var (ready, waiting) = TryRebind(child, graphics with { Auxiliary = aux }, plan, slot);
        Assert.False(ready);
        Assert.True(waiting.ActorModels.Contains(Old));
        Assert.Equal(Old, child.NativeActionPackets.ModelAliases.DecodeLiteral(3));

        List<BattleModelOwner> visited = [];
        NativeBattleAuxiliaryState drained = aux.Advance(new NativeBattleAuxiliaryInputs { ApplyModelRing = (_, model, _) => visited.Add(model) }).State;
        Assert.Equal(Old, Assert.Single(visited));
        Assert.Null(drained.Head);
        var (rebindReady, rebound) = TryRebind(child, graphics with { Auxiliary = drained }, plan, slot);
        Assert.True(rebindReady);
        Assert.True(rebound.ActorModels.Contains(New));

        BattlePresentationProcess future = Fixture();
        var conflicting = load with { LaterOwners = ImmutableHashSet.Create<BattleModelOwner>(Old) };
        var blocked = future.PrepareHostedDispatch([], controls: controls, allocations: [conflicting]);
        future.CommitHostedDispatch(blocked);
        InvalidDataException rejected = Assert.IsType<InvalidDataException>(Assert.Throws<TargetInvocationException>(() => TryRebind(future, blocked.Admitted, plan, slot)).InnerException);
        Assert.Contains("later captured work", rejected.Message);
        Assert.Equal(Old, future.NativeActionPackets.ModelAliases.DecodeLiteral(3));
    }

    [Fact]
    public void Authored_slot_activation_clears_current_generation_and_typed_activation_keeps_its_subject()
    {
        NativeBattleAiDefinition idle = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        NativeBattleEnemyLevel level = new(100, 20, 5, 20, 5, 100, Enumerable.Repeat(800, 8).ToArray(), [], [], 0);
        BattleSession logical = new(new BattleDefinition
        {
            UsesOriginalEnemySlots = true,
            NativeClockRules = new(1),
            NativeBattleSpeed = 0,
            Combatants =
            [
                new() { Id = "ally", Name = "Ally", IsPlayer = true },
                new() { Id = "enemy", Name = "Enemy", SceneSlot = 0, NativeAi = idle, NativeTemplate = new(1, Enumerable.Repeat(level, 101).ToArray()) }
            ]
        }, BattleAtbMode.Normal);
        BattleCombatant prototype = logical.Combatants.Single(actor => actor.Id == "enemy");
        MethodInfo allocate = typeof(BattleSession).GetMethod("AllocateNativeEnemy", Private)!;
        typeof(BattleSession).GetField("producingExpandedAiCallback", Private)!.SetValue(logical, true);
        BattleCombatant prior = Assert.IsType<BattleCombatant>(allocate.Invoke(logical, [prototype, 0, 3, true]));
        BattleCombatant current = Assert.IsType<BattleCombatant>(allocate.Invoke(logical, [prototype, 0, 3, true]));
        Assert.Null(prior.Slot);
        Assert.Equal(BattleRosterSlot.Enemy(0), current.Slot);
        Assert.NotEqual(prior.Id, current.Id);
        prior.NativeCombatantFlags = 0xC2;
        current.NativeCombatantFlags = 0xC3;
        BattleEnemyActorModel priorOwner = new(new(prior.Id));
        NativeBattleModelLifecycleServices services = new(ImmutableDictionary<BattleModelOwner, NativeBattleModelActorFacts>.Empty.Add(priorOwner, new(prior.Id, false, 0, 0, 0)));
        var activation = new NativeBattleModelParticipantActivated(priorOwner, prior.Id);
        MethodInfo acknowledge = typeof(BattleSession).GetMethod("AcknowledgeHostedNativeActivation", Private)!;
        int initialQueued = logical.QueuedActions.Count;

        acknowledge.Invoke(logical, [services, activation with { OriginalSlot = Slot }]);
        Assert.Equal(0xC2u, prior.NativeCombatantFlags);
        Assert.Equal(1u, current.NativeCombatantFlags);
        BattleAttackCommand initialization = Assert.Single(logical.QueuedActions.Skip(initialQueued));
        Assert.Equal(current.Id, initialization.ExpandedAiCallback?.Actor.ActorId);
        Assert.Equal((byte)0, initialization.ExpandedAiCallback?.Stage);

        current.NativeCombatantFlags = 0xC3;
        acknowledge.Invoke(logical, [services, activation]);
        Assert.Equal(0u, prior.NativeCombatantFlags);
        Assert.Equal(0xC3u, current.NativeCombatantFlags);
        Assert.Single(logical.QueuedActions.Skip(initialQueued));
    }

    [Fact]
    public void FixedModelLevelSurvivesForkBeforeAllocationAndPreservesNativeLevelDraws()
    {
        const int model = 114;
        const byte sceneLevel = 251;
        NativeBattleEnemyLevel level = new(100, 20, 5, 20, 5, 100, Enumerable.Repeat(800, 8).ToArray(), [], [], 0);
        NativeBattleEnemyTemplate template = new(sceneLevel, Enumerable.Repeat(level, 101).ToArray())
        {
            NativeStatusAllocation = new(0, 0, Enumerable.Repeat((byte)100, 40).ToImmutableArray())
        };
        BattleDefinition stockDefinition = new()
        {
            UsesOriginalEnemySlots = true,
            NativeClockRules = new(1),
            NativeBattleSpeed = 0,
            Combatants =
            [
                new() { Id = "ally", Name = "Ally", IsPlayer = true },
                new() { Id = "enemy", Name = "Omega", SceneSlot = 0, ModelId = model, NativeTemplate = template }
            ]
        };
        BattleDefinition selected = stockDefinition with { FixedEnemyLevels = ImmutableSortedDictionary<int, int>.Empty.Add(model, 100) };
        BattleSession origin = new(selected, BattleAtbMode.Normal);
        BattleSession fork = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(origin.Capture()))!);
        BattleSession stock = new(stockDefinition, BattleAtbMode.Normal);
        BattleCombatant allocated = AllocateAndConfirmStatistics(origin);
        Assert.Equal(100, allocated.Level);
        Assert.Equal(100, AllocateAndConfirmStatistics(fork).Level);
        Assert.NotEqual(100, AllocateAndConfirmStatistics(stock).Level);

        NativeBattleRandomState expected = NativeBattleRandomState.Initialize(0).Draw(out _).Draw(out _).Draw(out byte entryRoll);
        Assert.Equal(BattleInitialAtb.Calculate(allocated.Speed, entryRoll), allocated.Atb);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(origin.Capture().Random));
        Assert.Equal(JsonSerializer.Serialize(stock.Capture().Random), JsonSerializer.Serialize(origin.Capture().Random));
        Assert.Equal(JsonSerializer.Serialize(origin.Capture()), JsonSerializer.Serialize(fork.Capture()));

        static BattleCombatant AllocateAndConfirmStatistics(BattleSession battle)
        {
            BattleCombatant prototype = Assert.Single(battle.Combatants, actor => actor.Id == "enemy");
            typeof(BattleSession).GetField("producingExpandedAiCallback", Private)!.SetValue(battle, true);
            BattleCombatant allocated = Assert.IsType<BattleCombatant>(typeof(BattleSession).GetMethod("AllocateNativeEnemy", Private)!.Invoke(battle, [prototype, 0, 3, true]));
            BattleEnemyActorModel owner = new(new(allocated.Id));
            NativeBattleModelLifecycleServices services = new(ImmutableDictionary<BattleModelOwner, NativeBattleModelActorFacts>.Empty.Add(owner, new(allocated.Id, false, allocated.ModelId, 0, 0)))
            {
                Allocation = new(owner, 0, false)
            };
            typeof(BattleSession).GetMethod("ApplyHostedAllocationStatistics", Private)!.Invoke(battle, [services, new NativeBattleAllocationStatisticsRequested(owner, 0)]);
            return allocated;
        }
    }

    private static (bool Ready, NativeBattleGraphicsState Graphics) TryRebind(BattlePresentationProcess child, NativeBattleGraphicsState graphics, NativeBattleDescriptorModelSubject.PlannedLoad plan, int slot)
    {
        object?[] arguments = [graphics, plan, slot, null];
        object? ready = typeof(BattlePresentationProcess).GetMethod("TryRebindHostedAllocationModel", Private)!.Invoke(child, arguments);
        return (Assert.IsType<bool>(ready), Assert.IsType<NativeBattleGraphicsState>(arguments[3]));
    }

    private static BattlePresentationProcess.HostedModelLoadAdmission Admission()
    {
        return new(new BattlePresentationProcess.HostedDispatchControl.LoadEnemy(New, BattleRosterSlot.Enemy(0), Slot, 0, 0), new("native-allocation-1", 16, new([0, 0])) { InitialPosition = new(0, 0, 0) }, ImmutableHashSet<BattleModelOwner>.Empty, UsesOriginalSceneResource: true);
    }

    private static BattlePresentationProcess Fixture()
    {
        BattleSession logical = new(new BattleDefinition
        {
            Combatants = [new() { Id = "ally", Name = "Ally", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.TurnBased);
        BattleModelRoster roster = new([Ally, Old]);
        NativeBattleModelAliases aliases = new(roster, [(NativeBattleModelSlot.Decode(0), Ally), (Slot, Old)]);
        NativeBattleGraphicsState graphics = NativeBattleHostedTestFixture.Graphics(roster, aliases, owner => NativeBattleGraphicsModels.ClearUnloadedModel(null, null, null, null, null) with { ModelId4 = owner == Ally ? (byte)1 : (byte)16 });
        var graphicsResources = NativeBattleHostedTestFixture.CreateGraphicsDefinition(new NativeBattleGraphicsBinding("ally", 1, new([0, 0])), new NativeBattleGraphicsBinding("enemy", 16, new([0, 0])));
        BattlePresentationProcess child = NativeBattleHostedTestFixture.SeedProcess(logical, graphics with { EntryReady = true }, graphicsResources);
        typeof(BattlePresentationProcess).GetField("hostedModelRegistry", Private)!.SetValue(child, new BattlePresentationProcess.HostedModelRegistry(roster, ImmutableDictionary<BattleModelOwner, BattlePresentationProcess.HostedModelLoadAdmission>.Empty));
        typeof(BattlePresentationProcess).GetProperty(nameof(BattlePresentationProcess.NativeModelCpuResources))!.SetValue(child, NativeBattleModelCpuResources.FromColdProcess().WithPresentationRoster(roster, aliases));
        typeof(BattlePresentationProcess).GetProperty(nameof(BattlePresentationProcess.NativeModelTextureCache))!.SetValue(child, NativeBattleModelTextureCache.FromColdProcess().WithPresentationRoster(roster));
        NativeBattleEffectMemory memory = NativeBattleEffectMemory.FromColdProcess() with
        {
            Textures = NativeBattleEffectTextureState.FromColdProcess() with { PresentationTextures = ImmutableDictionary.Create<string, NativeBattlePresentationTextureBank>(StringComparer.Ordinal) },
            PrimitiveProcess = new(null, null, null, 0, null) { TextureWindowCache = NativeBattlePcTextureWindowCache.Reset4647A0(null) }
        };
        typeof(BattlePresentationProcess).GetProperty(nameof(BattlePresentationProcess.NativeEffectMemory))!.SetValue(child, memory);
        return child;
    }
}
