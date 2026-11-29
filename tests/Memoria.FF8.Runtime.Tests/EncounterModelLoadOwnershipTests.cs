using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class EncounterModelLoadOwnershipTests
{
    [Fact]
    public void CurrentReservedLoadOwnerIsIndependentOfAiTargetEligibility()
    {
        BattleSession battle = Stage();
        string copyId = battle.EncounterAllocation!.ActorIds[0];
        CompletePreparedModelLoad(battle);

        BattleCombatant copy = battle.Combatants.Single(actor => actor.Id == copyId);
        Assert.False(copy.IsActive);
        Assert.True(copy.Untargetable);
        Assert.False(copy.NativeAllocationPendingStatistics);
        Assert.Equal(100, copy.CurrentHp);
        Assert.Throws<NotSupportedException>(() => FindNativeActor(battle, 4));
    }

    [Fact]
    public void CancelledOrReplacedGenerationCannotCompleteAnOldGraphicalRow()
    {
        BattleSession battle = Stage();
        BattlePresentationProcess process = battle.Presentation!;
        NativeBattleDescriptorPacket originalLoad = process.Graphics.Descriptors.Packets[process.Graphics.Descriptors.Queue[0]];
        AdvanceLoadSetup(battle);
        NativeBattleGraphicsState originalRow = process.Graphics;
        NativeBattleDescriptorPacket originalCompletion = originalRow.Descriptors.Packets[Assert.Single(originalRow.Descriptors.Queue)];

        battle.AbortEncounterAllocation();
        Assert.Contains("allocation identity", Assert.Throws<InvalidDataException>(() => CompleteNativeGraphicsModel(process, originalRow, originalCompletion)).Message);
        battle.BeginEncounterAllocation("fixture.batch", "original", "support", "assault");
        var stalePlan = Assert.IsType<NativeBattleDescriptorModelSubject.PlannedLoad>(originalLoad.ModelSubject);
        Assert.Contains("admitted generation", Assert.Throws<InvalidDataException>(() => TryRebindHostedAllocationModel(process, process.Graphics, stalePlan, process.Graphics.Descriptors.Queue[0], out _)).Message);
    }

    [Fact]
    public void InactiveOwnerMustMatchCurrentLoadAndHaveResolvedStatistics()
    {
        BattleSession battle = Stage();
        BattlePresentationProcess process = battle.Presentation!;
        NativeBattleModelLifecycleServices beforeStatistics = CaptureAllocationFrame(battle);
        AdvanceLoadSetup(battle);
        NativeBattleGraphicsState graphics = process.Graphics;
        NativeBattleDescriptorPacket completion = graphics.Descriptors.Packets[Assert.Single(graphics.Descriptors.Queue)];

        HostedFrameServices(process) = beforeStatistics;
        try
        {
            Assert.Contains("committed allocation statistics", Assert.Throws<InvalidDataException>(() => CompleteNativeGraphicsModel(process, graphics, completion)).Message);
        }
        finally
        {
            HostedFrameServices(process) = null;
        }
        FinishLoadedModel(battle, graphics, model => model);

        NativeBattleModelLifecycleServices nextAllocation = CaptureAllocationFrame(battle);
        Assert.NotEqual(beforeStatistics.Allocation!.Owner, nextAllocation.Allocation!.Owner);
        Assert.Throws<InvalidDataException>(() => ApplyHostedAllocationStatistics(battle, nextAllocation, new(beforeStatistics.Allocation.Owner, beforeStatistics.Allocation.SceneSlot)));
    }

    [Theory]
    [InlineData(4, 0, 8, false)]
    [InlineData(0, 1, 1, false)]
    [InlineData(0, 0, 8, false)]
    [InlineData(0, 0, 1, true)]
    public void EntireBatchWaitsForNativeEntryAndFadeBeforeArrival(int flags, int kind, int sequence, bool ready)
    {
        BattleSession battle = Stage();
        CompletePreparedModelLoad(battle);
        Assert.Equal(1, battle.EncounterAllocation!.LoadingIndex);
        Assert.Throws<InvalidOperationException>(battle.BeginEncounterAllocationArrival);

        CompletePreparedModelLoad(battle, model => model with { Flags2 = (ushort)flags, Kind5 = (byte)kind, Sequence = (byte)sequence });
        Assert.Equal(ready ? BattleEncounterAllocationPhase.Ready : BattleEncounterAllocationPhase.Loading, battle.EncounterAllocation.Phase);
        Assert.All(battle.EncounterAllocation.ActorIds, id => Assert.False(battle.Combatants.Single(actor => actor.Id == id).IsActive));
        if (!ready)
        {
            Assert.Throws<InvalidOperationException>(() => battle.Capture());
            Assert.Throws<InvalidOperationException>(battle.BeginEncounterAllocationArrival);
        }
    }

    internal static BattleSession CreateAllocationHost(BattleDefinition definition, BattleAtbMode mode = BattleAtbMode.Normal)
    {
        return CreateHosted(definition, mode, PrepareModelBinding);
    }

    internal static BattleSession RestoreAllocationHost(BattleSnapshot continuation)
    {
        BattleSession battle = BattleSession.Restore(continuation);
        battle.AttachRestoredPresentation(continuation.PresentationContinuation!.Resources, continuation, PrepareModelBinding);
        return battle;
    }

    private static NativeBattleGraphicsBinding PrepareModelBinding(BattleSession battle, BattleModelOwner owner, BattleRosterSlot slot)
    {
        NativeBattleGraphicsResource resource = new([0, 0]) { AnimationFrames = [1], ModelLoadSources = [new(0, false, 0, 1, "body", [])] };
        string actorId = Assert.IsType<BattleEnemyActorModel>(owner).Actor.ActorId;
        byte modelId = checked((byte)(battle.Combatants.Single(actor => actor.Id == actorId).ModelId + 16));
        return new(actorId, modelId, resource) { InitialPosition = new(0, 0, 0) };
    }

    internal static void CompletePreparedModelLoad(BattleSession battle, Func<NativeBattleGraphicsModel, NativeBattleGraphicsModel>? readiness = null)
    {
        AdvanceLoadSetup(battle);
        FinishLoadedModel(battle, battle.Presentation!.Graphics, readiness ?? (model => model));
    }

    private static void AdvanceLoadSetup(BattleSession battle)
    {
        BattlePresentationProcess process = battle.Presentation!;
        NativeBattleGraphicsState graphics = process.Graphics;
        NativeBattleModelLifecycleServices services = CaptureAllocationFrame(battle);
        Assert.Equal(new ushort[] { 102, 113 }, graphics.Descriptors.Queue.Select(slot => graphics.Descriptors.Packets[slot].Command));
        HostedFrameServices(process) = services;
        try
        {
            NativeBattleDescriptorState descriptors = graphics.Descriptors.Advance(
                (state, slot) =>
                {
                    var packet = state.Packets[slot];
                    graphics = graphics with { Descriptors = state };
                    if (packet.Command == 102)
                    {
                        var plan = Assert.IsType<NativeBattleDescriptorModelSubject.PlannedLoad>(packet.ModelSubject);
                        Assert.True(TryRebindHostedAllocationModel(process, graphics, plan, slot, out graphics));
                    }
                    else
                    {
                        Assert.Equal(0x48AD10u, packet.Argument);
                        graphics = ReachHostedNativeAllocationStatistics(process, graphics);
                    }
                    return new(graphics.Descriptors, 15);
                },
                (_, _) => throw new InvalidOperationException("Allocation setup has no pending file callbacks."),
                observeRemoval: (_, slot, packet) => ObserveHostedControlPacketRemoved(process, slot, packet));
            SetNativeGraphics(process, graphics with { Descriptors = descriptors });
        }
        finally
        {
            HostedFrameServices(process) = null;
        }
        ApplyExpandedHostedFrameReceipts(battle, services, null);
    }

    private static void FinishLoadedModel(BattleSession battle, NativeBattleGraphicsState graphics, Func<NativeBattleGraphicsModel, NativeBattleGraphicsModel> readiness)
    {
        BattlePresentationProcess process = battle.Presentation!;
        int slot = Assert.Single(graphics.Descriptors.Queue);
        NativeBattleDescriptorPacket packet = graphics.Descriptors.Packets[slot];
        Assert.Equal((ushort)103, packet.Command);
        var plan = Assert.IsType<NativeBattleDescriptorModelSubject.PlannedLoad>(packet.ModelSubject);
        Assert.False(CaptureAllocationFrame(battle).Facts[plan.Owner].PendingAllocationStatistics);

        // Supply the model row a successful synthetic file and rendering service would return.
        // The original descriptor reducer and allocation gate still own retirement and progression.
        NativeBattleGraphicsModel model = graphics.ActorModels.Get(plan.Owner) with { ModelId4 = plan.Binding.ModelId, Flags0 = 7, Flags2 = 0, Flags8 = 0, ResourceFlags44 = 0, Kind5 = 0, EffectCounter97 = 2, Sequence = 1, SequenceState = new() { Default2 = 1 } };
        NativeBattleDescriptorState descriptors = graphics.Descriptors.Advance(
            (state, reached) =>
            {
                Assert.Equal(slot, reached);
                return new(state, 15);
            },
            (_, _) => throw new InvalidOperationException("Synthetic model service has no pending file callbacks."),
            observeRemoval: (_, reached, removed) => ObserveHostedControlPacketRemoved(process, reached, removed));
        SetNativeGraphics(process, graphics with { ActorModels = graphics.ActorModels.Set(plan.Owner, readiness(model)), Descriptors = descriptors });
        ApplyExpandedHostedFrameReceipts(battle, CaptureAllocationFrame(battle), null);
    }

    internal static NativeBattleModelLifecycleServices CaptureAllocationFrame(BattleSession battle)
    {
        BattlePresentationProcess process = battle.Presentation!;
        return CaptureHostedModelLifecycleServices(battle, process.HostedPlannedModelRoster, HostedModelRegistry(process));
    }

    private static BattleSession Stage()
    {
        NativeBattleEnemyLevel level = new(100, 20, 5, 20, 5, 100, Enumerable.Repeat(800, 8).ToArray(), [], [], 0);
        NativeBattleEnemyTemplate template = new(1, Enumerable.Repeat(level, 101).ToArray()) { NativeStatusAllocation = new(0, 0, Enumerable.Repeat((byte)100, 40).ToImmutableArray()) };
        BattleSession battle = CreateAllocationHost(new() { Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "original", Name = "Original", NativeTemplate = template }] });
        battle.BeginEncounterAllocation("fixture.batch", "original", "support", "assault");
        return battle;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern BattleCombatant FindNativeActor(BattleSession battle, int index);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern bool TryRebindHostedAllocationModel(BattlePresentationProcess process, NativeBattleGraphicsState graphics, NativeBattleDescriptorModelSubject.PlannedLoad plan, int descriptorSlot, out NativeBattleGraphicsState rebound);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState ReachHostedNativeAllocationStatistics(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState CompleteNativeGraphicsModel(BattlePresentationProcess process, NativeBattleGraphicsState graphics, NativeBattleDescriptorPacket packet);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ObserveHostedControlPacketRemoved(BattlePresentationProcess process, int slot, NativeBattleDescriptorPacket packet);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleModelLifecycleServices CaptureHostedModelLifecycleServices(BattleSession battle, BattleModelRoster roster, BattlePresentationProcess.HostedModelRegistry? registry);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ApplyExpandedHostedFrameReceipts(BattleSession battle, NativeBattleModelLifecycleServices services, long? actionToken);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ApplyHostedAllocationStatistics(BattleSession battle, NativeBattleModelLifecycleServices services, NativeBattleAllocationStatisticsRequested receipt);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_NativeGraphics")]
    private static extern void SetNativeGraphics(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedFrameServices")]
    private static extern ref NativeBattleModelLifecycleServices? HostedFrameServices(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedModelRegistry")]
    private static extern ref BattlePresentationProcess.HostedModelRegistry? HostedModelRegistry(BattlePresentationProcess process);
}
