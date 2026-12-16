using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed partial class AttachedEncounterMagicTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void Compiled_normal_magic_publishes_one_native_header_group(bool doubleActive, int casts)
    {
        string directory = TestResources.GameDirectory;
        BattleRun observed = Run(directory, doubleActive, casts);
        Assert.Equal(casts, observed.Damage.Length);
        Assert.NotEmpty(observed.Headers);
    }

    [Fact]
    public void Installed_Edea_compiled_turn_publishes_the_original_opening_taunt_before_its_spell()
    {
        string directory = TestResources.GameDirectory;
        BattleRun observed = Run(directory, doubleActive: false, casts: 1, nativeTaunt: true);
        Assert.NotNull(observed.Opening);
        Assert.Single(observed.Damage);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Installed_Edea_reaches_its_own_terminal_after_party_incapacity(bool petrified, bool summonCopies)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        NativeBattleGraphicsResource resource = assets.ReadEnemyNativeGraphicsResource(88);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) => summonCopies ? BindSummonPolicy(definition, resource) : BindFirePolicy(definition, resource));
        ExpandedBattleInstalledEntry.Prepare(world, session, PrepareEdeaParty, 136, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: 4));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        DriveEdeaTerminal(world, battle, petrified, summonCopies);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Installed_Edea_attached_terminal_returns_to_the_suspended_field_request(bool petrified, bool summonCopies)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        NativeBattleGraphicsResource resource = assets.ReadEnemyNativeGraphicsResource(88);
        GameSession session = new(GameSession.Load(TestResources.FixturePath("story-battle-136")));
        using GameWorld world = new(session, directory, sharedAssets: game, expandedBattleAllyCount: 3, applyEncounterMods: (definition, context) => summonCopies ? BindSummonPolicy(definition, resource, context) : BindFirePolicy(definition, resource, context));
        world.EnsureField();

        NativeBattleCompletion request = Assert.IsType<NativeBattleCompletion>(world.Events.PendingInteractiveBattle);
        Assert.Equal((768, 0, 4, 93, (ushort)136, (ushort)18), (request.FieldId, request.ObjectId, request.ScriptId, request.Operation, request.Encounter, request.Flags));
        Assert.Null(world.Battle);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: 4));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.NotNull(battle.Presentation);
        BattleEncounterOccurrence occurrence = Assert.IsType<BattleEncounterOccurrence>(session.State.PendingBattleEncounter);
        Assert.Equal(new ScriptedBattleOwner(request.FieldId, request.ObjectId, request.ScriptId, request.Operation, request.Flags, request.ProgramHash), occurrence.ScriptedOwner);

        DriveEdeaTerminal(world, battle, petrified, summonCopies);
        Assert.Equal(request.Frame, world.Events.Frame);
        Assert.Equal(request, world.Events.PendingInteractiveBattle);
        int callbacks = checked((int)battle.NativeHostCallbacks!.Value);
        world.ApplyBattleInput(new(BattleInputKind.Return));

        Assert.Null(world.Battle);
        Assert.Null(world.Events.PendingInteractiveBattle);
        Assert.Null(session.State.PendingBattleEncounter);
        Assert.Single(session.State.AppliedBattleResultIds, id => id == occurrence.OccurrenceId);
        NativeBattleCompletion completion = Assert.Single(world.Events.Scene.NativeBattleCompletions!, entry => entry.Frame == request.Frame && entry.ObjectId == request.ObjectId && entry.ScriptId == request.ScriptId && entry.Operation == request.Operation);
        Assert.Equal((byte)4, completion.Result);
        Assert.Equal(callbacks, completion.EmulatedCombatCallbacks);
        Assert.NotNull(completion.ReturnFrame);
        Assert.Null(completion.Abandonment);
        NativeBattleFieldReturnReceipt receipt = Assert.IsType<NativeBattleFieldReturnReceipt>(world.Events.Scene.NativeBattleFieldReturn);
        Assert.Equal((request.FieldId, request.ProgramHash, request.Frame, (byte)4), (receipt.Reload.FieldId, receipt.Reload.ProgramHash, receipt.Reload.BattleEntryFrame, receipt.Reload.NativeResult));
    }

    private static void DriveEdeaTerminal(GameWorld world, BattleSession battle, bool petrified, bool summonCopies)
    {
        if (summonCopies)
        {
            StartEdeaSummon(world, battle);
            TickUntil(world, () => battle.EncounterAllocation?.Phase == BattleEncounterAllocationPhase.Complete);
        }
        else
        {
            battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        }
        TickUntil(world, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null);
        BattleCombatant[] party = battle.Combatants.Where(actor => actor.IsPlayer).ToArray();
        int[] initialHp = party.Select(actor => actor.CurrentHp).ToArray();
        foreach (BattleCombatant actor in party)
        {
            if (!petrified)
            {
                actor.CurrentHp = 0;
                actor.Atb = 0;
            }
            actor.NativeStatus0 |= petrified ? (ushort)4 : (ushort)1;
        }
        string casterId = battle.ReadDefinition().EncounterMod!.OriginalActorId;
        BattleModelOwner source = battle.ReadPresentationModelOwner(casterId);
        int eventStart = battle.Events.Count;
        TickUntil(world, () => battle.EncounterPolicies?.TerminalStarted == true);
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        Assert.False(battle.EncounterPolicies!.TerminalReached);
        bool sawTerminal = false;
        TickUntil(world, () =>
        {
            NativeBattleActionPacketsState packets = battle.Presentation!.ActionPackets;
            sawTerminal |= packets.PublishedHeaders().Any(entry => entry.Slot is { Command: 8, Action: 207, Sequence: 15 } && entry.Slot.Source == source);
            return battle.Outcome != BattleOutcome.Active;
        });
        Assert.True(sawTerminal);
        Assert.Single(battle.Events.Skip(eventStart), entry => entry.Kind == "Windup" && entry.ActorId == casterId);
        Assert.Equal(BattleOutcome.Victory, battle.Outcome);
        Assert.Equal((byte)4, battle.NativeResult);
        Assert.True(battle.EncounterPolicies.TerminalReached);
        Assert.True(battle.EncounterPolicies.CleanedUp);
        Assert.Equal(petrified ? initialHp : new int[party.Length], party.Select(actor => actor.CurrentHp).ToArray());
        TickUntil(world, () => battle.CanReturnToField && (battle.Presentation?.TerminalFinished ?? true));
        if (summonCopies)
        {
            Assert.False(battle.HasPendingEncounterRetirements);
            Assert.Equal(2, battle.EncounterAllocation!.ActorIds.Length);
            foreach (string id in battle.EncounterAllocation.ActorIds)
            {
                Assert.Single(battle.Events, entry => entry.Kind == "NativeModelRemoved" && entry.ActorId == id);
            }
        }
    }

    private static (BattleCombatant Caster, BattleCombatant ReadyParty) StartEdeaSummon(GameWorld world, BattleSession battle)
    {
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == battle.ReadDefinition().EncounterMod!.OriginalActorId);
        BattleCombatant readyParty = battle.Combatants.First(actor => actor.IsPlayer);
        foreach (BattleCombatant actor in battle.Combatants)
        {
            actor.Atb = actor == readyParty ? BattleSession.AtbMaximum : 0;
        }
        TickUntil(world, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null && battle.CanChoosePlayerCommand(readyParty.Id));
        caster.Atb = BattleSession.AtbMaximum;
        return (caster, readyParty);
    }

    [Fact]
    public void Installed_Edea_summon_loads_the_full_batch_and_releases_a_defeated_copy()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        NativeBattleGraphicsResource resource = assets.ReadEnemyNativeGraphicsResource(88);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) => BindSummonPolicy(definition, resource));
        ExpandedBattleInstalledEntry.Prepare(world, session, PrepareEdeaParty, 136, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: 4));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        var (caster, readyParty) = StartEdeaSummon(world, battle);
        int eventStart = battle.Events.Count;
        HashSet<string> loaded = [];
        bool originalControl = false;
        bool fullArrival = false;
        BattleSession? loadingFork = null;
        TickUntil(world, () =>
        {
            NativeBattleActionPacketsState packets = battle.Presentation!.ActionPackets;
            originalControl |= packets.PublishedHeaders().Any(entry => entry.Slot is { Command: 0, Action: 9, Sequence: 11, Effect: 0 } && entry.Slot.Source == battle.ReadPresentationModelOwner(caster.Id));
            if (battle.EncounterAllocation is not { } batch)
            {
                return false;
            }
            if (batch.Phase == BattleEncounterAllocationPhase.Loading)
            {
                if (loadingFork is null)
                {
                    Assert.Throws<InvalidOperationException>(() => battle.Capture());
                    loadingFork = battle.ForkForContinuation();
                    BattleSession cancelled = battle.ForkForContinuation();
                    cancelled.AbortEncounterAllocation();
                    Assert.Null(cancelled.EncounterAllocation);
                    Assert.Empty(cancelled.Capture().NativeAllocations);
                    Assert.All(batch.ActorIds, id => Assert.DoesNotContain(cancelled.Combatants, actor => actor.Id == id));
                    Assert.Equal(batch, battle.EncounterAllocation);
                }
            }
            if (loadingFork is not null && loadingFork.NativeHostCallbacks < battle.NativeHostCallbacks)
            {
                loadingFork.Tick();
            }
            NativeBattleGraphicsState graphics = battle.Presentation!.Graphics;
            foreach (string id in batch.ActorIds)
            {
                BattleCombatant actor = battle.Combatants.Single(actor => actor.Id == id);
                if (graphics.ActorModels.TryGet(battle.ReadPresentationModelOwner(id), out NativeBattleGraphicsModel? model) && model.EffectCounter97 == 2)
                {
                    loaded.Add(id);
                }
                if (batch.Phase is BattleEncounterAllocationPhase.Loading or BattleEncounterAllocationPhase.Ready or BattleEncounterAllocationPhase.Arriving)
                {
                    Assert.False(actor.IsActive);
                }
            }
            if (batch.Phase == BattleEncounterAllocationPhase.Arriving)
            {
                Assert.Equal(batch.ActorIds.Length, loaded.Count);
                Assert.Equal(batch.ActorIds.Length, battle.CaptureEncounterArrivals().Length);
                fullArrival = true;
            }
            return batch.Phase == BattleEncounterAllocationPhase.Complete;
        });
        Assert.True(originalControl);
        Assert.True(fullArrival);
        Assert.Equal(1ul, battle.EncounterPolicies!.Cursors[caster.Id].CommittedTurns);
        Assert.Null(battle.EncounterPolicies.PendingSummon);
        Assert.Equal(2, Assert.Single(battle.Events.Skip(eventStart), entry => entry.Kind == "EncounterSpawn").Amount);
        BattleSourcePlacementBinding[] sources = battle.Capture().NativeAllocations.Select(allocation => Assert.IsType<BattleSourcePlacementBinding>(allocation.TemplateSource)).ToArray();
        Assert.Equal(2, sources.Select(source => source.Group).Distinct().Count());
        Assert.All(sources, source => Assert.Equal(0, source.OriginalEnemyOrdinal));
        BattleSession fork = Assert.IsType<BattleSession>(loadingFork);
        Assert.Equal(BattleEncounterAllocationPhase.Complete, fork.EncounterAllocation!.Phase);
        BattleSnapshot sourceState = battle.Capture();
        BattleSnapshot forkState = fork.Capture();
        Assert.Equal(sources, forkState.NativeAllocations.Select(allocation => allocation.TemplateSource!));
        Assert.Equal(sourceState.NativeGlobalRandom, forkState.NativeGlobalRandom);
        Assert.Equal(sourceState.NativeGlobalRandomCalls, forkState.NativeGlobalRandomCalls);
        Assert.Equal(sourceState.NativeCrtRandom, forkState.NativeCrtRandom);
        Assert.Equal(battle.EncounterAllocation!.ActorIds.Select(id => battle.Presentation!.Graphics.ActorModels.Get(battle.ReadPresentationModelOwner(id)).ModelId4),
            fork.EncounterAllocation.ActorIds.Select(id => fork.Presentation!.Graphics.ActorModels.Get(fork.ReadPresentationModelOwner(id)).ModelId4));
        Assert.All(battle.EncounterAllocation!.ActorIds, id =>
        {
            BattleCombatant actor = battle.Combatants.Single(actor => actor.Id == id);
            Assert.True(actor.IsActive);
            Assert.False(actor.Hidden || actor.Untargetable || actor.Suspended);
            Assert.Equal(caster.Level, actor.Level);
            Assert.Equal(caster.MaximumHp, actor.CurrentHp);
        });
        BattleSession restored = BattleSession.Restore(battle.Capture());
        Assert.Equal(battle.EncounterAllocation, restored.EncounterAllocation);
        Assert.Equal(battle.EncounterAllocation.ActorIds.Select(id => battle.Combatants.Single(actor => actor.Id == id).NativeActorIndex),
            restored.EncounterAllocation!.ActorIds.Select(id => restored.Combatants.Single(actor => actor.Id == id).NativeActorIndex));

        string defeatedId = battle.EncounterAllocation.ActorIds[0];
        string livingId = battle.EncounterAllocation.ActorIds[1];
        BattleCombatant defeated = battle.Combatants.Single(actor => actor.Id == defeatedId);
        BattleRosterSlot defeatedSlot = defeated.Slot!.Value;
        int defeatedAlias = defeated.NativeActorIndex!.Value;
        BattleModelOwner defeatedOwner = battle.ReadPresentationModelOwner(defeatedId);
        BattleModelOwner livingOwner = battle.ReadPresentationModelOwner(livingId);
        int defeatedRow = ReadGraphics().ActorModels.Get(defeatedOwner).TextureResourceIndex!.Value;
        int livingRow = ReadGraphics().ActorModels.Get(livingOwner).TextureResourceIndex!.Value;
        NativeBattleModelCpuResources before = ReadCpu();
        NativeBattleModelCpuResourceRow extent = before.Rows[defeatedRow];
        bool shared = extent.Require(16) == before.Rows[livingRow].Require(16);
        int reclaimed = extent.PrivateLength4!.Value + (shared ? 0 : extent.SharedLength8!.Value);
        defeated.CurrentHp = 1;
        readyParty.Atb = BattleSession.AtbMaximum;
        TickUntil(world, () => battle.CanChoosePlayerCommand(readyParty.Id));
        int attackStart = battle.Events.Count;
        world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: readyParty.Id, TargetId: defeatedId) { ForcePhysical = true });
        bool sawRemoval = false;
        TickUntil(world, () =>
        {
            NativeBattleGraphicsState graphics = ReadGraphics();
            sawRemoval |= graphics.Descriptors.Packets.Any(packet => packet.Command == 105 && packet.ModelSubject is NativeBattleDescriptorModelSubject.ExplicitModel model && model.Owner == defeatedOwner);
            return battle.Capture().NativeAllocations.Single(allocation => allocation.Id == defeatedId).Retirement is { ResourcesReleased: true };
        });
        Assert.True(sawRemoval);
        Assert.False(defeated.IsActive);
        Assert.Null(defeated.Slot);
        Assert.Null(defeated.NativeActorIndex);
        Assert.True(battle.Combatants.Single(actor => actor.Id == livingId).IsActive);
        Assert.Equal(0, ReadGraphics().ActorModels.Get(defeatedOwner).Flags0 & 3);
        NativeBattleModelTextureCache cache = battle.Presentation!.ModelTextureCache;
        Assert.Equal((byte)0, cache.Rows[defeatedRow].Kind);
        Assert.Equal((byte)3, cache.Rows[livingRow].Kind);
        Assert.Equal(before.EnemyCursor - reclaimed, ReadCpu().EnemyCursor);
        Assert.Single(battle.Events.Skip(attackStart), entry => entry.Kind == "NativeModelRemoved" && entry.ActorId == defeatedId);
        Assert.Equal(BattleOutcome.Active, battle.Outcome);

        TickUntil(world, () => battle.ActiveAction is null && battle.Presentation!.HasActiveAction == false);
        NativeBattleEnemyAllocation defeatedAllocation = battle.Capture().NativeAllocations.Single(allocation => allocation.Id == defeatedId);
        BattleEncounterAllocationState replacement = battle.BeginEncounterAllocation("fixture.reallocation", caster.Id, defeatedAllocation.EncounterRole!);
        NativeBattleEnemyAllocation latest = battle.CaptureForContinuation().NativeAllocations.Single(allocation => allocation.Id == replacement.ActorIds[0]);
        Assert.Equal(defeatedAlias, defeatedAllocation.Retirement!.OriginalIndex);
        Assert.NotEqual(defeatedAllocation.TemplateSource!.Group, latest.TemplateSource!.Group);
        Assert.Equal(defeatedAllocation.TemplateSource.OriginalEnemyOrdinal, latest.TemplateSource.OriginalEnemyOrdinal);
        BattleSession reallocatedFork = battle.ForkForContinuation();
        Assert.Equal(latest.TemplateSource, reallocatedFork.CaptureForContinuation().NativeAllocations.Single(allocation => allocation.Id == latest.Id).TemplateSource);
        Assert.Equal(defeatedSlot, reallocatedFork.Combatants.Single(actor => actor.Id == latest.Id).Slot);
        Assert.Equal(defeatedAlias, reallocatedFork.Combatants.Single(actor => actor.Id == latest.Id).NativeActorIndex);
        Assert.Null(reallocatedFork.Combatants.Single(actor => actor.Id == defeatedId).NativeActorIndex);

        NativeBattleGraphicsState ReadGraphics() => battle.Presentation!.Graphics;
        NativeBattleModelCpuResources ReadCpu() => battle.Presentation!.ModelCpuResources;
    }

    [Fact]
    public void Installed_donor_copies_keep_unaliased_slots_and_binding_scope_through_pending_and_completed_forks()
    {
        const ushort formation = 92;
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()) with { GlobalRandom = new(917) });
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game);
        ExpandedBattleInstalledEntry.Prepare(world, session, PrepareEdeaParty, formation, allies: 3, additionalEnemies: 5);
        Assert.Equal(4, world.BattleResources.LoadEncounter(formation).Enemies.Count);
        BattleSession battle = ExpandedBattleInstalledEntry.Start(world);
        BattlePresentationProcess process = battle.Presentation!;
        TickUntil(world, () => battle.ActiveAction is null && !process.HasActiveAction && battle.QueuedActions.Count == 0);
        int entryOwners = process.PlannedModelRoster.Count;
        var sources = battle.ReadDefinition().AddedEnemySources!;
        BattleCombatant donor = battle.Combatants.First(actor => actor.IsAlive && !actor.IsPlayer && actor.SceneSlot is int scene && sources.TryGetValue(scene, out BattleEnemyRosterSource? admitted) &&
            admitted.OriginalEnemyOrdinal is int ordinal && NativeBattleSequenceDependencies.Read(assets.ReadEnemyNativeGraphicsResource(actor.ModelId)).All(reference =>
                reference.Kind != NativeBattleSequenceReferenceKind.OriginalSlot || reference.Operand < 3 || reference.Operand == 3 + ordinal));
        int donorScene = donor.SceneSlot!.Value;
        Assert.True(donorScene >= 8);
        Assert.Null(donor.NativeActorIndex);
        BattleEnemyRosterSource donorSource = sources[donorScene];
        BattleEncounterAllocationState firstBatch = battle.BeginEncounterAllocation("fixture.donor-copy", donor.Id, "donor-copy");
        string firstId = Assert.Single(firstBatch.ActorIds);
        BattleSession pending = battle.ForkForContinuation();
        BattleSession cancelled = battle.ForkForContinuation();
        cancelled.AbortEncounterAllocation();
        Assert.DoesNotContain(cancelled.Combatants, actor => actor.Id == firstId);
        CheckPlacement(pending, firstId, active: false);
        CheckPlacement(battle, firstId, active: false);
        FinishBoth(pending);
        BattleSourcePlacementBinding first = CheckPlacement(battle, firstId, active: true);
        Assert.Equal(first, CheckPlacement(pending, firstId, active: true));
        Assert.NotEqual(donorSource.GroupForSlot(donorScene), first.Group);

        BattleEncounterAllocationState nestedBatch = battle.BeginEncounterAllocation("fixture.nested-donor-copy", firstId, "nested-donor-copy");
        string nestedId = Assert.Single(nestedBatch.ActorIds);
        BattleSession nested = battle.ForkForContinuation();
        Assert.Equal(first, CheckPlacement(nested, firstId, active: true));
        FinishBoth(nested);
        BattleSourcePlacementBinding second = CheckPlacement(battle, nestedId, active: true);
        Assert.NotEqual(first.Group, second.Group);
        Assert.Equal(first.OriginalEnemyOrdinal, second.OriginalEnemyOrdinal);
        BattleSession completed = battle.ForkForContinuation();
        Assert.Equal(second, CheckPlacement(completed, nestedId, active: true));
        Assert.Equal(first, CheckPlacement(completed, firstId, active: true));
        Assert.Equal(battle.Capture().NativeGlobalRandom, completed.Capture().NativeGlobalRandom);

        BattleCombatant party = battle.Combatants.First(actor => actor.IsPlayer);
        BattleCombatant copy = battle.Combatants.Single(actor => actor.Id == firstId);
        BattleRosterSlot firstSlot = copy.Slot!.Value;
        Retire(firstId);
        Assert.Equal(firstSlot, completed.Combatants.Single(actor => actor.Id == firstId).Slot);
        string retiredId = firstId;
        BattleSourceGroupId retiredGroup = first.Group;
        for (int generation = 1; generation <= 2; generation++)
        {
            BattleEncounterAllocationState replacement = battle.BeginEncounterAllocation($"fixture.replacement-donor-copy-{generation}", donor.Id, "donor-copy");
            string replacementId = Assert.Single(replacement.ActorIds);
            BattleSession replacementFork = battle.ForkForContinuation();
            FinishBoth(replacementFork);
            BattleSourcePlacementBinding replacementBinding = CheckPlacement(replacementFork, replacementId, active: true);
            Assert.Equal(firstSlot, replacementFork.Combatants.Single(actor => actor.Id == replacementId).Slot);
            Assert.Null(replacementFork.Combatants.Single(actor => actor.Id == retiredId).Slot);
            Assert.NotEqual(retiredGroup, replacementBinding.Group);
            Assert.Equal(second, CheckPlacement(replacementFork, nestedId, active: true));
            Assert.Equal(entryOwners + 2, replacementFork.Presentation!.PlannedModelRoster.Count);
            Retire(replacementId);
            Assert.Equal(firstSlot, replacementFork.Combatants.Single(actor => actor.Id == replacementId).Slot);
            retiredId = replacementId;
            retiredGroup = replacementBinding.Group;
        }

        void Retire(string id)
        {
            BattleCombatant retiring = battle.Combatants.Single(actor => actor.Id == id);
            BattleModelOwner model = battle.ReadPresentationModelOwner(id);
            retiring.CurrentHp = 1;
            party.Atb = BattleSession.AtbMaximum;
            TickUntil(world, () => battle.CanChoosePlayerCommand(party.Id));
            world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: party.Id, TargetId: id) { ForcePhysical = true });
            TickUntil(world, () => battle.Capture().NativeAllocations.Single(allocation => allocation.Id == id).Retirement is { ResourcesReleased: true });
            Assert.Null(retiring.Slot);
            Assert.False(process.Graphics.ActorModels.Contains(model));
            Assert.False(process.PlannedModelRoster.Contains(model));
            Assert.Equal(entryOwners + 1, process.PlannedModelRoster.Count);
            TickUntil(world, () => battle.ActiveAction is null && !process.HasActiveAction && battle.QueuedActions.Count == 0);
        }

        BattleSourcePlacementBinding CheckPlacement(BattleSession owner, string id, bool active)
        {
            BattleCombatant actor = owner.Combatants.Single(member => member.Id == id);
            Assert.Equal(active, actor.IsActive);
            Assert.True(actor.Slot!.Value.Position >= 4);
            Assert.Null(actor.NativeActorIndex);
            BattleSnapshot snapshot = owner.CaptureForContinuation();
            NativeBattleEnemyAllocation allocation = snapshot.NativeAllocations.Single(candidate => candidate.Id == id);
            Assert.Equal(donorScene, allocation.SceneSlot);
            Assert.Equal(donorSource.Formation, allocation.DonorSource!.Formation);
            BattleSourcePlacementBinding binding = Assert.IsType<BattleSourcePlacementBinding>(allocation.TemplateSource);
            if (active)
            {
                BattleModelOwner model = owner.ReadPresentationModelOwner(id);
                Assert.False(owner.Presentation!.Graphics.NativeBindings.CaptureAliases(owner.Presentation.Graphics.ActorModels).TryEncodeExact(model, out _));
                Assert.Equal(model, owner.Presentation.ReadSourceBindings(owner.Presentation.Graphics, model)!.DecodeLiteral(checked((byte)(3 + binding.OriginalEnemyOrdinal!.Value))));
            }
            return binding;
        }

        void FinishBoth(BattleSession fork)
        {
            for (int callback = 0; callback < 1200 && battle.EncounterAllocation!.Phase == BattleEncounterAllocationPhase.Loading; callback++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
                fork.Tick();
            }
            Assert.Equal(BattleEncounterAllocationPhase.Ready, battle.EncounterAllocation!.Phase);
            Assert.Equal(BattleEncounterAllocationPhase.Ready, fork.EncounterAllocation!.Phase);
            Assert.Equal(battle.NativeHostCallbacks, fork.NativeHostCallbacks);
            foreach (BattleSession owner in new[] { battle, fork })
            {
                owner.BeginEncounterAllocationArrival();
                owner.CompleteEncounterAllocationArrival();
            }
        }
    }

    [Fact]
    public void Installed_template_batch_rejects_a_missing_scoped_sibling_before_allocation()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        NativeBattleGraphicsResource resource = assets.ReadEnemyNativeGraphicsResource(88);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) =>
        {
            BattleDefinition bound = BindSummonPolicy(definition, resource);
            ushort effect = bound.EncounterMod!.Policies["fire"].Rules.Single().Action.Spells.Single().NativeAction.MagicId;
            NativeBattleEffectBinding binding = bound.NativeEffectCatalog[effect - 1] with { AuthoredModelOperands = [4] };
            return bound with { NativeEffectCatalog = bound.NativeEffectCatalog.SetItem(effect - 1, binding) };
        });
        ExpandedBattleInstalledEntry.Prepare(world, session, PrepareEdeaParty, 136, allies: 3, additionalEnemies: 0);
        BattleSession battle = ExpandedBattleInstalledEntry.Start(world);
        string original = battle.ReadDefinition().EncounterMod!.OriginalActorId;
        string[] roster = battle.Combatants.Select(actor => actor.Id).ToArray();
        BattleModelRoster models = battle.Presentation!.PlannedModelRoster;

        NotSupportedException failure = Assert.Throws<NotSupportedException>(() => battle.BeginEncounterAllocation("fixture.invalid-copy", original, "first-copy", "second-copy"));
        Assert.Contains("unambiguous source sibling", failure.Message);
        Assert.Null(battle.EncounterAllocation);
        Assert.Empty(battle.Capture().NativeAllocations);
        Assert.Equal(roster, battle.Combatants.Select(actor => actor.Id));
        Assert.Same(models, battle.Presentation.PlannedModelRoster);
    }

    private sealed record BattleRun((byte Command, ushort Action, byte Sequence, ushort Effect, int Contacts, byte Repeats)[] Headers,
        (string? Target, int Amount)[] Damage, byte[] Random, EncounterNativeEventState? Opening);

    private static BattleRun Run(string directory, bool doubleActive, int casts, bool nativeTaunt = false)
    {
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        NativeBattleGraphicsResource? tauntResource = nativeTaunt ? assets.ReadEnemyNativeGraphicsResource(88) : null;
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) => BindFirePolicy(definition, tauntResource));
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            if (nativeTaunt)
            {
                PrepareEdeaParty(current);
            }
        }, nativeTaunt ? (ushort)136 : (ushort)94, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: 4));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == battle.ReadDefinition().EncounterMod!.OriginalActorId);
        BattleCombatant readyParty = battle.Combatants.First(actor => actor.IsPlayer);
        foreach (BattleCombatant actor in battle.Combatants)
        {
            actor.Atb = actor == readyParty ? BattleSession.AtbMaximum : 0;
        }
        TickUntil(world, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null && battle.CanChoosePlayerCommand(readyParty.Id));
        if (battle.SupportsPlayerLimitSelection(readyParty.Id) && !battle.HasNativeLimitSelection(readyParty.Id))
        {
            battle.SelectPlayerCommandActor(readyParty.Id);
        }
        if (doubleActive)
        {
            caster.NativeStatus1 |= 0x20000;
        }
        int start = battle.Events.Count;
        caster.Atb = BattleSession.AtbMaximum;
        NativeBattleActionHeaderSlot[] headers = [];
        HashSet<long> tokens = [];
        long? tauntCallback = null;
        long? spellCallback = null;
        ushort fireEffect = battle.ReadDefinition().NativeActions.Single(action => action.Command == 2 && action.ActionId == 1).MagicId;
        BattleModelOwner source = battle.ReadPresentationModelOwner(caster.Id);
        TickUntil(world, () =>
        {
            NativeBattleGraphicsState graphics = battle.Presentation!.Graphics;
            if (nativeTaunt && battle.Events.Skip(start).Any(entry => entry.Kind == "NativeText" && entry.ActorId == caster.Id))
            {
                tauntCallback ??= graphics.Callback;
            }
            if (nativeTaunt && graphics.OriginalEffect is { Parameters: not null } effect && effect.RequestedEffect == fireEffect)
            {
                spellCallback ??= graphics.Callback;
            }
            NativeBattleActionPacketsState packets = battle.Presentation!.ActionPackets;
            NativeBattleActionHeaderSlot[] current = packets.PublishedHeaders().Where(entry => entry.Slot.Source == source && entry.Slot.Command == 2).Select(entry => entry.Slot).ToArray();
            if (current.Length == casts)
            {
                headers = current;
            }
            if (current.Length != 0 && battle.Presentation?.ActiveActionToken is long token)
            {
                tokens.Add(token);
            }
            return headers.Length == casts && battle.Events.Skip(start).Count(entry => entry.Kind == "Damage" && entry.ActorId == caster.Id) >= casts &&
                battle.ActiveAction is null && battle.QueuedActions.Count == 0 && battle.Presentation?.HasActiveAction != true;
        });
        Assert.Equal(casts - 1, headers[0].ReadRepeatModeMinusOne());
        Assert.All(headers, header => Assert.Equal(1, header.ReadContactCount()));
        Assert.Equal(1ul, battle.EncounterPolicies!.Cursors[caster.Id].CommittedTurns);
        Assert.Empty(caster.MagicStocks);
        var damage = battle.Events.Skip(start).Where(entry => entry.Kind == "Damage" && entry.ActorId == caster.Id).Select(entry => (entry.TargetId, entry.Amount)).ToArray();
        Assert.Equal(casts, damage.Length);
        Assert.Single(tokens);
        Assert.Equal(casts, battle.Events.Skip(start).Count(entry => entry.Kind == "EffectContact" && entry.ActorId == caster.Id));
        EncounterNativeEventState? opening = null;
        if (tauntResource is not null)
        {
            EncounterNativeTextCue cue = Assert.Single(battle.ReadDefinition().EncounterMod!.NativeEvents!.Resources.Opening);
            var callbackEvents = battle.Events.Skip(start).ToArray();
            BattleEvent message = Assert.Single(callbackEvents, entry => entry.Kind == "NativeText" && entry.NativeTextIdentity == BattleTextIdentity.Enemy(caster.ModelId, cue.Text));
            Assert.Equal(caster.Id, message.ActorId);
            Assert.Equal((byte)3, message.NativeMessageMode);
            Assert.Equal(cue.Duration, message.Amount);
            Assert.Equal(tauntResource.ReadText91(cue.Text), message.Message);
            Assert.True(tauntCallback <= spellCallback, $"Taunt callback {tauntCallback}, spell callback {spellCallback}.");
            opening = battle.CaptureEncounterNativeEvents()[caster.Id];
            Assert.Equal(new EncounterNativeEventState(LastOwnTurn: 1, OpeningPending: false, OpeningCursor: 1), opening);
        }
        return new(headers.Select(header => (header.Command, header.Action, header.Sequence, header.Effect, header.ReadContactCount(), header.ReadRepeatModeMinusOne())).ToArray(), damage, battle.Capture().Random!.Indexes.ToArray(), opening);
    }

    private static BattleDefinition BindFirePolicy(BattleDefinition definition, NativeBattleGraphicsResource? tauntResource, EncounterBindingContext? context = null)
    {
        const string policyId = "fire";
        string name = tauntResource is null ? "fixture.encounter" : EncounterBindingResolver.Disc1Edea;
        EncounterBindingResult binding;
        if (tauntResource is null)
        {
            BattleCombatantDefinition actor = Assert.Single(definition.Combatants, member => !member.IsPlayer && member.InitialActive && member.ModelId == 61);
            binding = new(name, actor.Id, 11, 11, [], true);
        }
        else
        {
            binding = EncounterBindingResolver.Resolve(name, definition, context ?? new("Classic"));
        }
        EncounterPatchComposition composition = EncounterPatchComposer.Compose(new(name, "Classic", ["original"]), []);
        EncounterCompiledDefinition mod = EncounterPolicyRuntime.Compile(composition, definition, binding);
        if (tauntResource is not null)
        {
            mod = mod with { NativeEvents = EncounterNativeEventBinding.Bind(binding, definition.Combatants.Single(actor => actor.Id == binding.OriginalActorId), tauntResource), EventGates = mod.EventGates.Add("opening", new("original", "nativeTaunts", 1)) };
        }
        BattleNativeAction fire = definition.NativeActions.Single(action => action.Command == 2 && action.ActionId == 1);
        EncounterCompiledAction cast = new(EncounterCompiledActionKind.Cast, [new("Fire", fire, 0, true, false)], EncounterCompiledTargetKind.RandomOpponent, null, true, false, null, []);
        EncounterCompiledPolicy policy = new(policyId, [new("normal", 1, 1, 0, cast)]);
        return definition with { EncounterMod = mod with { Policies = mod.Policies.Add(policyId, policy), NormalActionPolicies = mod.NormalActionPolicies.Add("original", policyId) } };
    }

    private static void PrepareEdeaParty(GameSession session)
    {
        NativeCharacterVitals vitals = session.CharacterVitals!.WithGuestBattleRecords();
        NativeCharacterVital[] records = vitals.Records.Select(record => record with { MemberFlags = (ushort)(record.MemberFlags | 1), Status = 0 }).ToArray();
        session.SetCharacterVitals((vitals with { Records = records }).Rest().WithBattleParty([0, 2, 4], 3));
    }

    private static BattleDefinition BindSummonPolicy(BattleDefinition definition, NativeBattleGraphicsResource resource, EncounterBindingContext? context = null)
    {
        definition = BindFirePolicy(definition, resource, context);
        EncounterCompiledDefinition mod = definition.EncounterMod!;
        EncounterCompiledAction summon = new(EncounterCompiledActionKind.SummonGroup, [], EncounterCompiledTargetKind.Self, null, false, false, null, [new("first-copy", "left"), new("second-copy", "right")]);
        EncounterCompiledPolicy policy = new("summon", [new("first-turn", 1, 1, 0, summon)]);
        return definition with
        {
            EncounterMod = mod with
            {
                Policies = mod.Policies.Add(policy.Id, policy),
                NormalActionPolicies = mod.NormalActionPolicies.SetItem("original", policy.Id),
                Templates = mod.Templates.Add("first-copy", new("first-copy", "original", "copies", "fire", "arrival")).Add("second-copy", new("second-copy", "original", "copies", "fire", "arrival")),
                Presentations = mod.Presentations.Add("arrival", new("arrival", "002", 8, 28, 0, 1)),
                Placements = mod.Placements.Add("left", new("left", -1500, 0, 0)).Add("right", new("right", 1500, 0, 0))
            }
        };
    }

    private static void TickUntil(GameWorld world, Func<bool> condition)
    {
        for (int callback = 0; callback < 1200 && !condition(); callback++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(condition(), string.Join(", ", world.Battle!.Events.TakeLast(10).Select(entry => $"{entry.Kind}/{entry.ActorId}")));
    }
}
