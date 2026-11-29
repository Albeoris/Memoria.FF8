using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.EncounterModelLoadOwnershipTests;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class EncounterNativeDamageRoutingTests
{
    [Theory]
    [InlineData(100, 950)]
    [InlineData(101, 950)]
    [InlineData(1, 1000)]
    public void NativeResolvedDamageProducesRecipientContactsAndNoOriginalHpLoss(int damage, int expectedHp)
    {
        BattleSession battle = Create(damage);
        NativeBattleContactPacket[] contacts = Hit(battle);
        Assert.Equal(1000, battle.Combatants.Single(actor => actor.Id == "original").CurrentHp);
        Assert.All(battle.EncounterAllocation!.ActorIds, id => Assert.Equal(expectedHp, battle.Combatants.Single(actor => actor.Id == id).CurrentHp));
        Assert.Equal(0, contacts[0].Primary.PresentedAmount);
        Assert.Equal((byte)0, contacts[0].Primary.Sequence);
        Assert.All(contacts.Skip(1), packet => Assert.Equal(damage / 2, packet.Primary.PresentedAmount));
        Assert.DoesNotContain(battle.Events, entry => entry.Kind == "Damage" && entry.TargetId == "original");
    }

    [Fact]
    public void NativeAllTargetHitFreezesRecipientsAndIncludesDirectPlusRoutedDamage()
    {
        BattleSession battle = Create(100, allTargets: true);
        NativeBattleContactPacket[] contacts = Hit(battle);
        Assert.Equal(1000, battle.Combatants.Single(actor => actor.Id == "original").CurrentHp);
        Assert.All(battle.EncounterAllocation!.ActorIds, id => Assert.Equal(850, battle.Combatants.Single(actor => actor.Id == id).CurrentHp));
        Assert.Equal(5, contacts.Length);
        Assert.Equal(new[] { 0, 50, 50, 100, 100 }, contacts.Select(packet => packet.Primary.PresentedAmount).Order().ToArray());
    }

    [Fact]
    public void LethalSharesKeepCopyKoAndDoNotRunOriginalStoryOrRewardOwners()
    {
        BattleSession battle = Create(300, maximumHp: 100);
        _ = Hit(battle);
        Assert.Equal(100, battle.Combatants.Single(actor => actor.Id == "original").CurrentHp);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        foreach (string id in battle.EncounterAllocation!.ActorIds)
        {
            Assert.Equal(0, battle.Combatants.Single(actor => actor.Id == id).CurrentHp);
            Assert.Equal(1, snapshot.Combatants.Single(actor => actor.Id == id).NativeStatus!.Saved & 1);
            Assert.Equal(0u, battle.Combatants.Single(actor => actor.Id == id).NativeCombatantFlags & 0x20);
            Assert.Null(battle.GetCombatantDefinition(id).Rewards);
        }
        Assert.Equal(2, battle.Events.Count(entry => entry.Kind == "Defeated"));
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        Assert.DoesNotContain(snapshot.QueuedActions, command => command.NativeAction?.ActionId == 264);
    }

    [Fact]
    public void LethalAllTargetContactDoesNotPublishDuplicateCopyDeaths()
    {
        BattleSession battle = Create(100, allTargets: true, maximumHp: 50);
        _ = Hit(battle);
        Assert.Equal(50, battle.Combatants.Single(actor => actor.Id == "original").CurrentHp);
        Assert.All(battle.EncounterAllocation!.ActorIds, id => Assert.Equal(0, battle.Combatants.Single(actor => actor.Id == id).CurrentHp));
        Assert.Equal(2, battle.Events.Count(entry => entry.Kind == "Defeated"));
    }

    [Fact]
    public void DefeatedCopiesReleaseTheirAllocationsWithoutEndingTheOriginalBattle()
    {
        BattleSession battle = Create(100, maximumHp: 50);
        _ = Hit(battle);
        BattleSession restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 100 && HasRetiringCopies(battle); frame++)
        {
            StepEncounter(battle);
            StepEncounter(restored);
        }
        foreach (string id in battle.EncounterAllocation!.ActorIds)
        {
            Assert.False(battle.Combatants.Single(actor => actor.Id == id).IsActive);
            Assert.Single(battle.Events, entry => entry.Kind == "NativeModelRemoved" && entry.ActorId == id);
        }
        Assert.True(battle.Combatants.Single(actor => actor.Id == "original").IsAlive);
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        Assert.Empty(battle.EnemyDefeats);
        Assert.Equal(JsonSerializer.Serialize(battle.CaptureForContinuation()), JsonSerializer.Serialize(restored.CaptureForContinuation()));
    }

    [Fact]
    public void TerminalCleanupDoesNotReleasePreviouslyRetiredCopiesAgain()
    {
        BattleSession battle = Create(100, maximumHp: 50);
        _ = Hit(battle);
        for (int frame = 0; frame < 100 && HasRetiringCopies(battle); frame++)
        {
            StepEncounter(battle);
        }
        Assert.All(battle.EncounterAllocation!.ActorIds, id => Assert.False(battle.Combatants.Single(actor => actor.Id == id).IsActive));
        int removed = battle.Events.Count(entry => entry.Kind == "NativeModelRemoved");
        Assert.Equal(2, removed);
        EncounterPolicies(battle) = new("fixture-generation", ImmutableDictionary<string, EncounterActionCursor>.Empty, TerminalStarted: true);
        CleanupEncounterPoliciesAtTerminal(battle);
        CleanupEncounterPoliciesAtTerminal(battle);
        Assert.True(battle.EncounterPolicies!.CleanedUp);
        Assert.Equal(removed, battle.Events.Count(entry => entry.Kind == "NativeModelRemoved"));
        Assert.Empty(battle.EnemyDefeats);
    }

    [Fact]
    public void TerminalCleanupPurgesOnlyRetiringCopyCallbacksFromTheCurrentQueue()
    {
        BattleSession battle = Create(100);
        string copy = battle.EncounterAllocation!.ActorIds[0];
        QueueExpandedAiCallback(battle, battle.Combatants.Single(actor => actor.Id == copy), 1, null);
        QueueExpandedAiCallback(battle, battle.Combatants.Single(actor => actor.Id == "original"), 1, null);
        battle.QueueAction("party", "original", BattleAbility.Magic, 1);
        BattleAttackCommand[] retained = battle.QueuedActions.Where(command => command.ActorId != copy).ToArray();
        Assert.Contains(battle.QueuedActions, command => command.ExpandedAiCallback?.Actor.ActorId == copy);
        Assert.Equal(2, retained.Length);

        EncounterPolicies(battle) = new("fixture-generation", ImmutableDictionary<string, EncounterActionCursor>.Empty, TerminalStarted: true);
        CleanupEncounterPoliciesAtTerminal(battle);

        Assert.Equal(retained, battle.QueuedActions);
        Assert.DoesNotContain(battle.QueuedActions, command => command.ActorId == copy);
        Assert.All(battle.EncounterAllocation.ActorIds, id => Assert.False(battle.Combatants.Single(actor => actor.Id == id).IsActive));
    }

    [Fact]
    public void NativeDrainRetainsOneSecondaryHealingContactWhenPrimaryDamageRoutes()
    {
        BattleSession battle = Create(100, drain: true);
        int before = battle.Combatants.Single(actor => actor.Id == "party").CurrentHp;
        NativeBattleContactPacket[] contacts = Hit(battle);
        NativeBattleContactHalf secondary = Assert.IsType<NativeBattleContactHalf>(Assert.Single(contacts, packet => packet.Secondary is not null).Secondary);
        Assert.Equal(new BattlePartyActorModel(new("party")), secondary.Recipient);
        Assert.True(secondary.PresentedAmount > 0);
        Assert.Equal(Math.Min(1000, before + secondary.PresentedAmount), battle.Combatants.Single(actor => actor.Id == "party").CurrentHp);
        Assert.Single(battle.Events, entry => entry.Kind == "Healing");
        Assert.Equal(1000, battle.Combatants.Single(actor => actor.Id == "original").CurrentHp);
    }

    [Fact]
    public void ExpiredDoomKeepsOriginalTerminalCallbackAndRetiresCopiesOnceAcrossRestore()
    {
        BattleSession battle = Create(100);
        NativeBattleMusicProcessState music = battle.NativeMusicProcess! with { ReturnChannel = 0 };
        SetSessionMusic(battle, music);
        SetPresentationMusic(battle.Presentation!, music);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        BattleCombatantDefinition original = snapshot.Definition.Combatants.Single(actor => actor.Id == "original");
        NativeBattleAiDefinition terminal = original.NativeAi! with { Scripts = [[0], [0], [0], [57, 0], [0]] };
        BattleNativeAction doom = new(246, 43, -1, -1) { Name = "Doom", MagicId = 9, AttackType = 0, Power = 0, HitCount = 1, TargetFlags = null, AttackFlags = 3, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = [] };
        snapshot = snapshot with
        {
            Definition = snapshot.Definition with { NativeFieldBattleMode = 0x200, NativeActions = [.. snapshot.Definition.NativeActions, doom], Combatants = snapshot.Definition.Combatants.Select(actor => actor.Id == "original" ? actor with { NativeAi = terminal } : actor).ToArray() },
            EncounterPolicies = new("fixture-generation", ImmutableDictionary<string, EncounterActionCursor>.Empty)
        };
        int index = Array.FindIndex(snapshot.Combatants, actor => actor.Id == "original");
        NativeBattleStatusSnapshot status = snapshot.Combatants[index].NativeStatus!;
        short[] timers = status.Timers.ToArray();
        timers[10] = 0;
        snapshot.Combatants[index] = snapshot.Combatants[index] with { NativeStatus = status with { Battle = status.Battle | 0x400, Timers = timers } };
        battle = RestoreHosted(snapshot);
        StepHosted(battle);
        Assert.Equal(0, battle.Combatants.Single(actor => actor.Id == "original").CurrentHp);
        Assert.All(battle.EncounterAllocation!.ActorIds, id => Assert.Equal(1000, battle.Combatants.Single(actor => actor.Id == id).CurrentHp));
        for (int frame = 0; frame < 10 && battle.ActiveAction?.NativeAction?.Command == 246; frame++)
        {
            StepEncounter(battle);
        }
        Assert.Contains(battle.QueuedActions, command => command.ExpandedAiCallback is { Stage: 3, Actor.ActorId: "original" });
        BattleSession restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 100 && battle.Outcome == BattleOutcome.Active; frame++)
        {
            StepEncounter(battle);
            StepEncounter(restored);
        }
        Assert.Equal(BattleOutcome.ScriptedExit, battle.Outcome);
        Assert.True(battle.EncounterPolicies!.CleanedUp);
        Assert.All(battle.EncounterAllocation.ActorIds, id => Assert.False(battle.Combatants.Single(actor => actor.Id == id).IsActive));
        Assert.Equal(2, battle.Events.Count(entry => entry.Kind == "NativeModelRemoved"));
        Assert.Empty(battle.EnemyDefeats);
        Assert.Equal(JsonSerializer.Serialize(battle.CaptureForContinuation()), JsonSerializer.Serialize(restored.CaptureForContinuation()));
        battle.Tick();
        Assert.Equal(2, battle.Events.Count(entry => entry.Kind == "NativeModelRemoved"));
    }

    [Fact]
    public void ExternalOriginalRemovalRetiresCopiesWithoutDuplicateCleanup()
    {
        BattleSession battle = Create(100);
        BattleSnapshot snapshot = battle.CaptureForContinuation() with { EncounterPolicies = new("fixture-generation", ImmutableDictionary<string, EncounterActionCursor>.Empty) };
        int index = Array.FindIndex(snapshot.Combatants, actor => actor.Id == "original");
        NativeBattleParticipantSnapshot participant = snapshot.Combatants[index].NativeParticipant!;
        snapshot.Combatants[index] = snapshot.Combatants[index] with { NativeParticipant = participant with { Active = false, NativeCombatantFlags = participant.NativeCombatantFlags!.Value & ~1u } };
        battle = RestoreHosted(snapshot);
        StepHosted(battle);
        Assert.True(battle.EncounterPolicies!.CleanedUp);
        Assert.All(battle.EncounterAllocation!.ActorIds, id => Assert.False(battle.Combatants.Single(actor => actor.Id == id).IsActive));
        Assert.Equal(2, battle.Events.Count(entry => entry.Kind == "NativeModelRemoved"));
        Assert.Empty(battle.EnemyDefeats);
        StepHosted(battle);
        Assert.Equal(2, battle.Events.Count(entry => entry.Kind == "NativeModelRemoved"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FourthActorImmediateCounterPreservesNativeAdmissionContactAndSnapshotAcrossSources(bool enemySource, bool enemyInit)
    {
        BattleSession battle = Create(100, allTargets: true, fourthCounter: true);
        if (enemySource)
        {
            BattleSnapshot initial = battle.CaptureForContinuation();
            byte[][] scripts = enemyInit ? [[4, 205, 12, 0, 0], [0], [0], [0], [0]] : [[0], [4, 205, 12, 0, 0], [0], [0], [0]];
            initial = initial with { Definition = initial.Definition with { Combatants = initial.Definition.Combatants.Select(actor => actor.Id == "original" ? actor with { NativeAi = actor.NativeAi! with { Scripts = scripts } } : actor).ToArray() } };
            initial.Combatants[0] = WithGauge(initial.Combatants[0], ready: false);
            int original = Array.FindIndex(initial.Combatants, actor => actor.Id == "original");
            initial.Combatants[original] = WithGauge(initial.Combatants[original], ready: !enemyInit);
            battle = RestoreHosted(initial);
            if (enemyInit)
            {
                QueueExpandedAiCallback(battle, battle.Combatants.Single(actor => actor.Id == "original"), 0, null);
            }
        }
        else
        {
            battle.QueueAction("party", "original", BattleAbility.Magic, 1);
        }
        byte expectedHeaders = enemyInit ? (byte)1 : (byte)2;
        for (int frame = 0; frame < 10 && battle.Presentation!.NativeActionPackets.ActionCount < expectedHeaders; frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal(expectedHeaders, battle.Presentation!.NativeActionPackets.ActionCount);
        Assert.Equal(enemyInit ? 1000 : 990, battle.Combatants.Single(actor => actor.Id == "party").CurrentHp);
        Assert.Equal(900, battle.Combatants.Single(actor => actor.Id == "fourth").CurrentHp);
        Assert.All(battle.EncounterAllocation!.ActorIds, id => Assert.Equal(850, battle.Combatants.Single(actor => actor.Id == id).CurrentHp));
        NativeBattleContactPacket countered = Assert.Single(battle.Presentation!.NativeActionPackets.ReadHeaderContacts(new BattleActionHeaderReference(0)), packet => packet.Primary.Recipient == new BattleEnemyActorModel(new("fourth")));
        Assert.Equal(enemyInit ? (byte)5 : (byte)18, countered.Primary.Sequence);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        if (enemyInit)
        {
            Assert.DoesNotContain(snapshot.QueuedActions, command => command.NativeAiCallbackStage == 4);
        }
        else
        {
            NativeBattleActionHeaderSlot counter = battle.Presentation.NativeActionPackets.ReadHeader(new BattleActionHeaderReference(1));
            Assert.Equal(new BattleEnemyActorModel(new("fourth")), counter.Source);
            Assert.Equal((ushort)0, snapshot.Combatants.Single(actor => actor.Id == "fourth").NativeParticipant!.ReturnDamage);
        }
        Assert.Equal(enemyInit ? 0u : 1u, snapshot.Combatants.Single(actor => actor.Id == "fourth").NativeParticipant!.Variables[0]);
        BattleSession restored = RestoreHosted(snapshot);
        for (int frame = 0; frame < 80 && (battle.Presentation!.NativeActionPackets.ActionCount != 0 || battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            StepEncounter(battle);
            StepEncounter(restored);
        }
        Assert.Equal((byte)0, battle.Presentation!.NativeActionPackets.ActionCount);
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        Assert.False(battle.Combatants.Single(actor => actor.Id == "fourth").IsBusy);
        Assert.Equal(JsonSerializer.Serialize(battle.CaptureForContinuation()), JsonSerializer.Serialize(restored.CaptureForContinuation()));
        Assert.Equal(enemyInit ? 0u : 1u, battle.CaptureForContinuation().Combatants.Single(actor => actor.Id == "fourth").NativeParticipant!.Variables[0]);
        BattleSnapshot next = battle.CaptureForContinuation();
        next = next with { Definition = next.Definition with { Combatants = next.Definition.Combatants.Select(actor => actor.Id == "fourth" ? actor with { NativeAi = actor.NativeAi! with { Scripts = [[0], [4, 201, 12, 0, 0], [0], [0], actor.NativeAi!.Scripts[4]] } } : actor).ToArray() }, Combatants = next.Combatants.Select(actor => WithGauge(actor, ready: actor.Id == "fourth")).ToArray() };
        battle = RestoreHosted(next);
        for (int frame = 0; frame < 10 && battle.Presentation!.NativeActionPackets.ActionCount == 0; frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal((byte)1, battle.Presentation!.NativeActionPackets.ActionCount);
        Assert.Equal((byte)4, battle.Presentation!.NativeActionPackets.ExportRetained().Headers[0].ReadOriginalByte(0));
        Assert.Equal(enemyInit ? 990 : 980, battle.Combatants.Single(actor => actor.Id == "party").CurrentHp);
    }

    [Fact]
    public void ReflectedSourcePublishesItsFourthActorCounterBehindTheAcceptedReflection()
    {
        BattleSnapshot snapshot = Create(100, fourthCounter: true).CaptureForContinuation();
        BattleNativeAction incoming = snapshot.Definition.NativeActions.Single(action => action.Command == 2) with { AttackType = 2, TargetFlags = 0x14, AttackFlags = 0x10 };
        BattleNativeAction reflected = incoming with { Command = 247, AttackType = 27, Power = 1, Hit = 0, AttackFlags = 0 };
        snapshot = snapshot with { Definition = snapshot.Definition with { NativeActions = [incoming, reflected, snapshot.Definition.NativeActions.Single(action => action.ActionId == 2)], ActionDefinitions = [snapshot.Definition.ActionDefinitions.Single() with { NativeAction = incoming }] } };
        snapshot.Combatants[0] = snapshot.Combatants[0] with { NativeStatus = snapshot.Combatants[0].NativeStatus! with { Battle = 0x80 } };
        byte seed = Enumerable.Range(0, 256).Select(value => (byte)value).First(value =>
        {
            NativeBattleRandomState.Initialize(value).Draw(out byte draw);
            return (draw & 3) + 3 == 4;
        });
        snapshot = snapshot with { Random = NativeBattleRandomState.Initialize(seed) };
        BattleSession battle = RestoreHosted(snapshot);
        battle.QueueAction("party", "party", BattleAbility.Magic, 1);
        for (int frame = 0; frame < 30 && battle.Presentation!.NativeActionPackets.ActionCount < 3; frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal((byte)3, battle.Presentation!.NativeActionPackets.ActionCount);
        Assert.Equal((byte)247, battle.Presentation!.NativeActionPackets.ExportRetained().Headers[1].ReadOriginalByte(1));
        Assert.Equal((byte)4, battle.Presentation!.NativeActionPackets.ExportRetained().Headers[2].ReadOriginalByte(0));
        Assert.Equal(900, battle.Combatants.Single(actor => actor.Id == "fourth").CurrentHp);
        Assert.Equal(990, battle.Combatants.Single(actor => actor.Id == "party").CurrentHp);
        Assert.Equal(1u, battle.CaptureForContinuation().Combatants.Single(actor => actor.Id == "fourth").NativeParticipant!.Variables[0]);
        _ = battle.ForkForContinuation();
    }

    [Fact]
    public void HistoricalCopyCallbacksDoNotReachReplacementWhenOriginalIsRemoved()
    {
        BattleSnapshot snapshot = Create(100, fourthCounter: true).CaptureForContinuation();
        string oldCopy = snapshot.EncounterAllocation!.ActorIds[0];
        snapshot = snapshot with
        {
            Definition = snapshot.Definition with { Combatants = snapshot.Definition.Combatants.Select(actor => actor.Id == "fourth" ? actor with { NativeAi = actor.NativeAi! with { Scripts = [[59, 0, 5, 29, 0, 0], [0], [0], [0], [0]] } } : actor).ToArray() },
            EncounterPolicies = new("fixture-generation", ImmutableDictionary<string, EncounterActionCursor>.Empty),
            Combatants = snapshot.Combatants.Select(actor => WithGauge(actor, ready: false)).ToArray()
        };
        BattleSession battle = RestoreAllocationHost(snapshot);
        BattlePresentationProcess process = battle.Presentation!;
        BattleModelOwner originalOwner = new BattleEnemyActorModel(new("original"));
        NativeBattleGraphicsState graphics = process.Graphics;
        NativeBattleGraphicsModel originalModel = graphics.ActorModels.Get(originalOwner).WriteLinkedModel(null) with
        {
            ModelId4 = 104, Flags0 = 2, Flags2 = 0, Flags8 = 0, ResourceFlags44 = 0x40, Kind5 = 0, SequenceState = new()
        };
        SetNativeGraphics(process, graphics with { ActorModels = graphics.ActorModels.Set(originalOwner, originalModel) });
        QueueExpandedAiCallback(battle, battle.Combatants.Single(actor => actor.Id == "fourth"), 0, null);
        QueueExpandedAiCallback(battle, battle.Combatants.Single(actor => actor.Id == oldCopy), 1, null);
        Assert.Contains(battle.QueuedActions, command => command.ExpandedAiCallback is { Stage: 1 } callback && callback.Actor.ActorId == oldCopy);
        for (int frame = 0; frame < 40; frame++)
        {
            StepEncounter(battle, CompleteHistoricalReplacementLoad);
        }
        BattleSnapshot completed = battle.CaptureForContinuation();
        NativeBattleEnemyAllocation replacement = completed.NativeAllocations.Single(allocation => allocation.Generation == 3);
        Assert.Null(completed.Combatants.Single(actor => actor.Id == oldCopy).NativeParticipant!.OriginalSlot);
        Assert.DoesNotContain(new BattleEnemyActorModel(new(oldCopy)), process.Graphics.ActorModels.Owners);
        Assert.Equal(0, completed.Combatants.Single(actor => actor.Id == replacement.Id).NativeParticipant!.TurnCount);
        Assert.True(battle.Combatants.Single(actor => actor.Id == replacement.Id).IsActive);
        Assert.True(battle.Combatants.Single(actor => actor.Id == "fourth").IsAlive);
        Assert.False(battle.Combatants.Single(actor => actor.Id == "original").IsActive);
        Assert.True(battle.EncounterPolicies!.CleanedUp);
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        Assert.DoesNotContain(battle.QueuedActions, command => command.ActorId == oldCopy);
        _ = RestoreHosted(completed);
    }

    private static BattleCombatantSnapshot WithGauge(BattleCombatantSnapshot actor, bool ready)
    {
        return actor with { Atb = ready ? BattleSession.AtbMaximum : 0, NativeAtb = actor.NativeAtb! with { Current = ready ? actor.NativeAtb.Maximum : 0 } };
    }

    private static bool HasRetiringCopies(BattleSession battle)
    {
        return battle.HasPendingEncounterRetirements || battle.EncounterAllocation!.ActorIds.Any(id => battle.Combatants.Single(actor => actor.Id == id).IsActive);
    }

    private static void StepEncounter(BattleSession battle, Action<BattleSession>? completeLoad = null)
    {
        BattlePresentationProcess process = battle.Presentation!;
        NativeBattleGraphicsState graphics = process.Graphics;
        NativeBattleModelLifecycleServices services = CaptureAllocationFrame(battle);
        foreach (BattleModelOwner owner in graphics.ActorModels.Owners)
        {
            NativeBattleGraphicsModel model = graphics.ActorModels.Get(owner);
            if (model.Kind5 != 5)
            {
                continue;
            }
            NativeBattleGraphicsRemoval removal = NativeBattleGraphicsModels.AdvanceRemoval(model, false, false, 0, new(0, 0, 1, 0));
            graphics = graphics with { ActorModels = graphics.ActorModels.Set(owner, removal.Model) };
            if (removal.ReleaseParticipant)
            {
                services.Emit(new NativeBattleModelParticipantReleased(owner, services.Facts[owner].ActorId));
            }
        }
        SetNativeGraphics(process, graphics);
        ApplyExpandedHostedFrameReceipts(battle, services, null);
        if (process.HasActiveAction)
        {
            StepHosted(battle);
            return;
        }

        if (battle.Mode != BattleAtbMode.TurnBased)
        {
            battle.AdvanceExpandedUiAtbService(process.Graphics.UiServices!);
        }
        DispatchTurnBasedFrameCore(battle);
        if (ReadInvocation(process) is { } invocation)
        {
            SetNativeGraphics(process, BeginNativeActionGraphics(process, process.Graphics, invocation.Header));
            return;
        }
        if (process.Graphics.Descriptors.Queue.IsEmpty && process.Graphics.NativeOutcome is null)
        {
            return;
        }
        if (process.Graphics.Descriptors.Queue is [var first, ..] && process.Graphics.Descriptors.Packets[first].Command == 102)
        {
            if (completeLoad is null)
            {
                CompletePreparedModelLoad(battle);
            }
            else
            {
                completeLoad(battle);
            }
            return;
        }
        services = CaptureAllocationFrame(battle);
        HostedFrameServices(process) = services;
        try
        {
            if (process.Graphics.NativeOutcome is not null)
            {
                AdvanceTerminalScriptTasks(process);
            }
            SetNativeGraphics(process, AdvanceNativeDescriptors(process, process.Graphics));
            if (process.Graphics.NativeOutcome is not null)
            {
                SetNativeGraphics(process, AdvanceNativeAuxiliary(process, process.Graphics));
                AdvanceNativeOutcomeCountdown47CCB0(process);
                ObserveHostedTerminalDrain(process, services);
            }
        }
        finally
        {
            HostedFrameServices(process) = null;
        }
        ApplyExpandedHostedFrameReceipts(battle, services, null);
    }

    private static void CompleteHistoricalReplacementLoad(BattleSession battle)
    {
        BattlePresentationProcess process = battle.Presentation!;
        NativeBattleGraphicsState graphics = process.Graphics;
        NativeBattleDescriptorState descriptors = graphics.Descriptors;
        int loadSlot = descriptors.Queue[0];
        NativeBattleDescriptorPacket load = descriptors.Packets[loadSlot];
        var plan = Assert.IsType<NativeBattleDescriptorModelSubject.PlannedLoad>(load.ModelSubject);
        Assert.True(TryRebindHostedAllocationModel(process, graphics, plan, loadSlot, out graphics));
        ObserveHostedControlPacketRemoved(process, loadSlot, load);
        descriptors = graphics.Descriptors.RemoveFirst();

        int statisticsSlot = descriptors.Queue[0];
        NativeBattleDescriptorPacket statistics = descriptors.Packets[statisticsSlot];
        Assert.Equal((ushort)113, statistics.Command);
        Assert.Equal(0x48AD10u, statistics.Argument);
        NativeBattleModelLifecycleServices services = CaptureAllocationFrame(battle);
        HostedFrameServices(process) = services;
        try
        {
            graphics = ReachHostedNativeAllocationStatistics(process, graphics with { Descriptors = descriptors.RemoveFirst() });
            ObserveHostedControlPacketRemoved(process, statisticsSlot, statistics);
        }
        finally
        {
            HostedFrameServices(process) = null;
        }
        SetNativeGraphics(process, graphics);
        ApplyExpandedHostedFrameReceipts(battle, services, null);

        // Supply only the completed file load. The native pump still owns activation, the allocation gate, and the callback.
        graphics = process.Graphics;
        descriptors = graphics.Descriptors;
        int completionSlot = descriptors.Queue[^1];
        NativeBattleDescriptorPacket completion = descriptors.Packets[completionSlot];
        Assert.Equal((ushort)103, completion.Command);
        Assert.Equal(plan.Owner, Assert.IsType<NativeBattleDescriptorModelSubject.PlannedLoad>(completion.ModelSubject).Owner);
        NativeBattleGraphicsModel model = graphics.ActorModels.Get(plan.Owner) with
        {
            ModelId4 = plan.Binding.ModelId, Flags0 = 7, Flags2 = 0, Flags8 = 0, ResourceFlags44 = 0x40, Kind5 = 0, EffectCounter97 = 2,
            Sequence = 1, SequenceState = new() { Default2 = 1 }
        };
        for (int index = 1; index < descriptors.Queue.Length; index++)
        {
            descriptors = descriptors.Rotate();
        }
        Assert.Equal(completionSlot, descriptors.Queue[0]);
        ObserveHostedControlPacketRemoved(process, completionSlot, completion);
        SetNativeGraphics(process, graphics with { ActorModels = graphics.ActorModels.Set(plan.Owner, model), Descriptors = descriptors.RemoveFirst() });
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern bool TryRebindHostedAllocationModel(BattlePresentationProcess process, NativeBattleGraphicsState graphics, NativeBattleDescriptorModelSubject.PlannedLoad plan, int descriptorSlot, out NativeBattleGraphicsState rebound);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState ReachHostedNativeAllocationStatistics(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ObserveHostedControlPacketRemoved(BattlePresentationProcess process, int slot, NativeBattleDescriptorPacket packet);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "encounterPolicies")]
    private static extern ref BattleEncounterPolicyState? EncounterPolicies(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void CleanupEncounterPoliciesAtTerminal(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void QueueExpandedAiCallback(BattleSession battle, BattleCombatant actor, int stage, NativeBattlePendingReaction? reaction);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ApplyExpandedHostedFrameReceipts(BattleSession battle, NativeBattleModelLifecycleServices services, long? actionToken);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void DispatchTurnBasedFrameCore(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState AdvanceNativeDescriptors(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState BeginNativeActionGraphics(BattlePresentationProcess process, NativeBattleGraphicsState graphics, BattleActionHeaderReference reference);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void AdvanceTerminalScriptTasks(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState AdvanceNativeAuxiliary(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void AdvanceNativeOutcomeCountdown47CCB0(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ObserveHostedTerminalDrain(BattlePresentationProcess process, NativeBattleModelLifecycleServices services);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedPresentationInvocation")]
    private static extern ref BattlePresentationProcess.HostedPresentationInvocation? ReadInvocation(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedFrameServices")]
    private static extern ref NativeBattleModelLifecycleServices? HostedFrameServices(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_NativeGraphics")]
    private static extern void SetNativeGraphics(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_NativeMusicProcess")]
    private static extern void SetSessionMusic(BattleSession battle, NativeBattleMusicProcessState music);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_NativeMusicProcess")]
    private static extern void SetPresentationMusic(BattlePresentationProcess process, NativeBattleMusicProcessState music);

    private static NativeBattleContactPacket[] Hit(BattleSession battle)
    {
        battle.QueueAction("party", "original", BattleAbility.Magic, 1);
        for (int frame = 0; frame < 8 && battle.Presentation!.NativeActionPackets.ActionCount == 0; frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal((byte)1, battle.Presentation!.NativeActionPackets.ActionCount);
        return battle.Presentation!.NativeActionPackets.ReadHeaderContacts(new BattleActionHeaderReference(0)).ToArray();
    }

    private static BattleSession Create(int damage, bool allTargets = false, int maximumHp = 1000, bool drain = false, bool fourthCounter = false)
    {
        byte power = checked((byte)((damage + 99) / 100));
        byte hit = checked((byte)(power * 100 - damage));
        byte targetFlags = allTargets ? (byte)0x40 : (byte)0x50;
        BattleNativeAction action = new(8, 1, 3, 1)
        {
            MagicId = 0, AttackType = drain ? (byte)1 : (byte)27, Power = drain ? (byte)20 : power, HitCount = 1, TargetFlags = targetFlags, AttackFlags = 0, DamagePresentation = 0, Element = 0, ElementPercent = 0, StatusAttack = drain ? (byte)200 : (byte)0, Statuses0 = 0, Statuses1 = drain ? 0x8000u : 0u, Hit = drain ? (byte)255 : hit, Critical = 0, PowerModifier = 0, LevelModifier = 0, RawRecord = new byte[20].ToImmutableArray(), SupplementalRecord = []
        };
        BattleNativeAction spell = action with { Command = 2, KernelSection = 1, MagicId = 1, Name = "Fixture damage", RawRecord = new byte[60].ToImmutableArray() };
        NativeBattleEnemyLevel level = new(maximumHp, 20, 5, 20, 5, 10, Enumerable.Repeat(800, 8).ToArray(), [], [], 0);
        NativeBattleEnemyTemplate template = new(1, Enumerable.Repeat(level, 101).ToArray()) { NativeStatusAllocation = new(0, 0, Enumerable.Repeat((byte)100, 40).ToImmutableArray()), NativeCombatantFlags = 0x31 };
        NativeBattleAiDefinition ai = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(8, 0, 1), 48).ToArray(), 0, []);
        BattleNativeAction counter = action with { ActionId = 2, Power = 1, Hit = 90, TargetFlags = 0x50 };
        NativeBattleAiDefinition counterAi = new([[0], [0], [0], [0], [18, 220, 1, 9, 18, 4, 201, 12, 0, 0]], Enumerable.Repeat(new NativeBattleAiAbility(8, 7, 2), 48).ToArray(), 0, []);
        EncounterCompiledDefinition mod = new("fixture.encounter", "Classic", "fixture-generation", "original", 11,
            ImmutableDictionary<string, EncounterCompiledPolicy>.Empty, ImmutableDictionary<string, string>.Empty, ImmutableDictionary<string, EncounterCompiledTemplate>.Empty, ImmutableDictionary<string, ImmutableArray<string>>.Empty, ImmutableDictionary<string, EncounterCompiledPresentation>.Empty,
            ImmutableDictionary<string, EncounterCompiledDamageRoute>.Empty.Add("share", new("share", "original", ["support", "assault"])), ImmutableDictionary<string, EncounterCompiledEventGate>.Empty, ImmutableDictionary<string, EncounterCompiledPlacement>.Empty, ImmutableDictionary<string, double>.Empty);
        BattleDefinition definition = new()
        {
            EncounterMod = mod,
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeActions = fourthCounter ? [spell, action, counter] : [spell, action],
            ActionDefinitions = [new(BattleAbility.Magic, 1, spell.Name, BattleActionEffect.Native, spell.Power, false) { NativeAction = spell }],
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, MaximumHp = 1000, CurrentHp = drain ? 500 : 1000, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Attack, BattleAbility.Magic], NativeMagicInventory = BattleCombatant.ExpandMagicStocks([new BattleStock(1, 10)]), GuardianForceCompatibility = Enumerable.Repeat((ushort)3100, 16).ToArray() },
                new() { Id = "original", Name = "Original", ModelId = 88, SceneSlot = 0, MaximumHp = maximumHp, CurrentHp = maximumHp, Speed = 10, Level = 1, NativeAi = ai, NativeTemplate = template },
                .. (fourthCounter ? new BattleCombatantDefinition[] { new() { Id = "fourth", Name = "Fourth", SceneSlot = 1, MaximumHp = 1000, CurrentHp = 1000, NativeAi = counterAi, NativeCombatantFlags = 0x11 } } : [])
            ]
        };
        BattleSession battle = CreateAllocationHost(definition);
        battle.BeginEncounterAllocation("fixture.summon", "original", "support", "assault");
        CompletePreparedModelLoad(battle);
        CompletePreparedModelLoad(battle);
        battle.BeginEncounterAllocationArrival();
        battle.CompleteEncounterAllocationArrival();
        for (int frame = 0; frame < 8 && battle.QueuedActions.Count != 0; frame++)
        {
            StepHosted(battle);
        }
        Assert.Empty(battle.QueuedActions);
        return battle;
    }
}
