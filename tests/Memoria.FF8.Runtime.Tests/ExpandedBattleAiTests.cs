
using System.Reflection;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class ExpandedBattleAiTests
{
    [Theory]
    [InlineData(4, 6, 201, 2, "ally-3")]
    [InlineData(4, 6, 202, 5, "enemy-5")]
    [InlineData(4, 6, 207, 15, "enemy-5")]
    [InlineData(11, 8, 201, 5, "ally-10")]
    [InlineData(11, 8, 202, 59, "enemy-7")]
    [InlineData(11, 8, 207, 59, "enemy-7")]
    public void RandomSelectorsReachTheLastRosterSlots(int allyCount, int enemyCount, byte selector, byte seed, string target)
    {
        BattleSession battle = Start([4, selector, 7, 1, 6, 0], allyCount, enemyCount, seed);
        Assert.Equal(new[] { target }, ExplicitActors(battle.ActiveAction!.TargetRequest));
    }

    [Fact]
    public void Selector208RetainsTheAllySideForRandomContactsAfterRestore()
    {
        BattleNativeAction native = Physical with { AttackType = 27, Power = 1, Hit = 99, HitCount = 10 };
        BattleSession battle = Start([4, 208, 7, 1, 6, 0], 11, 11, native: native);
        BattleSnapshot before = battle.Capture();
        BattleTargetSelection.RandomOnSide selection = Assert.IsType<BattleTargetSelection.RandomOnSide>(battle.ActiveAction!.TargetRequest.Selection);
        Assert.Equal(BattleSide.Allies, selection.Side);
        string[] targets = battle.Combatants.Where(actor => actor.IsPlayer).Select(actor => actor.Id).ToArray();
        Assert.Equal(11, targets.Length);
        IReadOnlyList<string> contacts = AssertRestoredContactPlan(battle, before);
        Assert.Equal(10, contacts.Count);
        Assert.All(contacts, target => Assert.Contains(target, targets));
        Assert.True(contacts.Distinct().Count() > 1);
    }

    [Theory]
    [InlineData(204, 4, 6)]
    [InlineData(205, 4, 6)]
    [InlineData(206, 4, 6)]
    [InlineData(204, 11, 8)]
    [InlineData(205, 11, 8)]
    [InlineData(206, 11, 8)]
    public void GroupTargetingAndPendingTurnSurviveSnapshot(byte selector, int allyCount, int enemyCount)
    {
        BattleSession battle = Start([4, selector, 7, 1, 6, 0], allyCount, enemyCount);
        BattleSnapshot snapshot = battle.Capture();
        string[] targets = battle.Combatants.Where(actor => selector == 206 || actor.IsPlayer == (selector == 204)).Select(actor => actor.Id).ToArray();
        BattleTargetSelection.SideGroup selection = Assert.IsType<BattleTargetSelection.SideGroup>(battle.ActiveAction!.TargetRequest.Selection);
        Assert.Equal(selector == 204 ? BattleTargetSide.Allies : selector == 205 ? BattleTargetSide.Enemies : BattleTargetSide.Both, selection.Side);
        Assert.Equal(targets, AssertRestoredContactPlan(battle, snapshot));
    }

    [Theory]
    [InlineData(4, 6)]
    [InlineData(11, 8)]
    public void HighestHpAndLivingCountIncludeLastAlly(int allyCount, int enemyCount)
    {
        // Continue only if the expected number of allies is alive. Then choose the highest HP.
        BattleSession battle = Start([2, 6, 200, 0, (byte)allyCount, 0, 9, 0, 38, 0, 200, 0, 203, 7, 1, 6, 0, 0], allyCount, enemyCount);
        Assert.Equal(new[] { $"ally-{allyCount - 1}" }, ExplicitActors(battle.ActiveAction!.TargetRequest));
    }

    [Fact]
    public void ModelSelectorReadsAndTargetsTheEleventhAlly()
    {
        // Subject 0 reads model 10's HP. Opcode 4 targets the same model by identity.
        byte[] turn = [2, 0, 10, 0, 110, 0, 6, 0, 4, 10, 7, 1, 6, 0, 0];
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(Ai(turn), [Physical], 0));
        BattleSession battle = Start(turn, 11, 8);
        Assert.Equal(new[] { "ally-10" }, ExplicitActors(battle.ActiveAction!.TargetRequest));
    }

    [Fact]
    public void DirectOperandsAndAllocationAreRejectedUnlessUnreachableInTheFormation()
    {
        NativeBattleAiDefinition program = Ai([2, 3, 0, 0, 62, 0, 3, 0, 43, 4, 0, 4, 201, 7, 1, 6, 0]);
        Assert.Equal(ExpandedAiAdmission.RequiresOriginalSlots, NativeBattleExpandedAi.Evaluate(program, [Physical], 62));
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(program, [Physical], 62, originalEnemySlots: true));
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(program, [Physical], 344));
        Assert.Equal(ExpandedAiAdmission.RequiresOriginalSlots, NativeBattleExpandedAi.Evaluate(Ai([43, 6, 0]), [Physical], 0));
        Assert.Equal(ExpandedAiAdmission.RequiresOriginalSlots, NativeBattleExpandedAi.Evaluate(Ai([2, 15, 0, 0, 6, 0, 0, 0, 0]), [Physical], 0));
        Assert.Equal(ExpandedAiAdmission.RequiresOriginalSlots, NativeBattleExpandedAi.Evaluate(Ai([31, 0, 0]), [Physical], 236));
        Assert.Equal(ExpandedAiAdmission.RequiresOriginalSlots, NativeBattleExpandedAi.Evaluate(Ai([4, 220, 0]), [Physical], 0));
        Assert.Equal(ExpandedAiAdmission.RequiresOriginalSlots, NativeBattleExpandedAi.Evaluate(Ai([14, 96, 0, 0]), [Physical], 0));
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(Ai([27, 1, 0, 0]), [Physical], 0, originalEnemySlots: true));
        Assert.Equal(ExpandedAiAdmission.RequiresUnsupportedService, NativeBattleExpandedAi.Evaluate(Ai([27, 4, 0, 0]), [Physical], 0, originalEnemySlots: true));
    }

    [Fact]
    public void StaticModelReferencesAreReportedIndependentlyOfExecutionAdmission()
    {
        List<string> references = [];
        byte[] turn = [2, 3, 0, 0, 62, 0, 3, 0, 4, 32, 0, 4, 201, 0];
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(Ai(turn), [Physical], 62, explicitModelReferences: references));
        Assert.Equal("target-model:32", Assert.Single(references));
        references.Clear();
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(Ai(turn), [Physical], 344, explicitModelReferences: references));
        Assert.Empty(references);
    }

    [Fact]
    public void Source_binding_collection_includes_only_effects_reached_by_the_AI()
    {
        NativeBattleAiDefinition program = Ai([4, 201, 12, 1, 0]);
        const ushort reached = 17;
        BattleNativeAction action = Physical with { MagicId = reached };
        BattleNativeAction unused = Physical with { ActionId = 42, MagicId = 18 };
        Assert.Equal(reached, Assert.Single(Collect(program, [action, unused])));
        Assert.Equal(reached, Assert.Single(Collect(program, [action, unused], originalEnemySlots: true)));

        NativeBattleAiDefinition drawn = Ai([42, 0]) with { Abilities = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray() };
        BattleNativeAction spell = action with { Command = 2, ActionId = reached, KernelSection = 1, TargetFlags = 0x48 };
        Assert.Equal(reached, Assert.Single(Collect(drawn, [spell, unused])));
        Assert.Empty(Collect(drawn, [spell with { MagicId = 0 }, unused]));

        NativeBattleAiDefinition direct = Ai([30, (byte)reached, 0]);
        Assert.Equal(reached, Assert.Single(Collect(direct, [Physical, unused])));

        static HashSet<ushort> Collect(NativeBattleAiDefinition program, BattleNativeAction[] actions, bool originalEnemySlots = false)
        {
            HashSet<ushort> effects = [];
            Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(program, actions, 0, originalEnemySlots: originalEnemySlots, reachedEffects: effects));
            return effects;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DirectGraphicsPreservesTheByteOperandAndCommitsOnlyReachedZeroContacts(bool selectsTargets)
    {
        byte[] turn = selectsTargets ? [4, 204, 5, 17, 30, 248, 0] : [5, 17, 30, 248, 0];
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(Ai(turn), [Physical], 0));
        Assert.Equal(ExpandedAiAdmission.RequiresUnsupportedService, NativeBattleExpandedAi.Evaluate(Ai([30]), [Physical], 0));
        BattleSession battle = Start(turn, 11, 8);
        BattleActionPresentation windup = Assert.IsType<BattleActionPresentation>(battle.ActiveAction);
        Assert.Equal((byte)252, windup.NativeQueuedCommand);
        Assert.Equal(1, windup.ActionId);
        Assert.Equal((byte)17, windup.NativeSequence);
        Assert.Equal(new BattleNativeGraphicCommand(248), windup.NativeGraphic);
        Assert.Null(windup.NativeAction);
        if (selectsTargets)
        {
            Assert.Equal(BattleTargetSide.Allies, Assert.IsType<BattleTargetSelection.SideGroup>(windup.TargetRequest.Selection).Side);
        }
        else
        {
            Assert.IsType<BattleTargetSelection.None>(windup.TargetRequest.Selection);
        }
        string[] targets = selectsTargets ? battle.Combatants.Where(actor => actor.IsPlayer).Select(actor => actor.Id).ToArray() : [];
        Assert.Equal(selectsTargets ? 11 : 0, targets.Length);
        BattleSnapshot saved = battle.Capture();
        BattleSession candidate = DetachedExpandedAiFixture.PrepareActiveAction(battle);
        BattleSession restored = DetachedExpandedAiFixture.PrepareActiveAction(DetachedExpandedAiFixture.Restore(saved));
        CompleteGraphicsPacket(candidate);
        CompleteGraphicsPacket(restored);
        Assert.Equal(JsonSerializer.Serialize(candidate.Capture()), JsonSerializer.Serialize(restored.Capture()));

        void CompleteGraphicsPacket(BattleSession owner)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            const long token = 1;
            BattleSession.ExpandedHostedInvocation invocation = DetachedExpandedAiFixture.ReadPreparedInvocation(owner);
            Assert.Equal((byte)252, invocation.Header.Command);
            Assert.Equal((ushort)1, invocation.Header.Action);
            Assert.Equal((ushort)248, invocation.Header.Effect);
            Assert.Equal((byte)17, invocation.Header.Sequence);
            Assert.Equal(BattleSession.ExpandedHostedContactDisposition.ContextOnly, invocation.ContactDisposition);
            Assert.Equal(targets, invocation.Contacts.Select(contact => contact.RecipientId));
            Assert.All(invocation.Contacts, contact => Assert.Equal(0, contact.Packet.Primary.PresentedAmount));

            var (roster, aliases) = owner.ReadBattlePresentationPacketBindings();
            NativeBattleActionPacketsState packets = NativeBattleActionPacketsState.Create(roster, NativeBattleRetainedActionPackets.Fresh(), aliases);
            (packets, BattleActionHeaderReference reference) = packets.Prepare(invocation.Header);
            packets = packets.AppendContacts(invocation.Contacts.Select(contact => contact.Packet));
            (packets, _) = packets.Publish(invocation.Contacts.Length);
            packets = packets.WritePlayerRepeatMode(reference, 1);
            IReadOnlyList<NativeBattleContactPacket> reached = packets.ReadHeaderContacts(reference);
            Assert.Equal(invocation.Contacts.Select(contact => contact.Packet), reached);

            FieldInfo cursorField = typeof(BattleSession).GetField("expandedOperationCursor", fields)!;
            BattleSession.ExpandedOperationCursor cursor = Assert.IsType<BattleSession.ExpandedOperationCursor>(cursorField.GetValue(owner));
            cursorField.SetValue(owner, cursor with { Current = cursor.Operations.IndexOf(invocation) });
            typeof(BattleSession).GetField("expandedHostedActionToken", fields)!.SetValue(owner, token);
            object? bridge = DetachedExpandedAiFixture.InvokeBattle(owner, "PrepareExpandedHostedContactBridge", invocation, roster);
            DetachedExpandedAiFixture.InvokeBattle(owner, "BindExpandedHostedContactTracking", invocation, roster, bridge);
            // Feed the published packet occurrences directly into the logical receipt owner.
            NativeBattleModelLifecycleServices services = owner.CaptureModelLifecycleServices(roster);
            foreach (NativeBattleContactPacket contact in reached)
            {
                services.EmitContact(contact);
            }
            DetachedExpandedAiFixture.InvokeBattle(owner, "ApplyExpandedHostedFrameReceipts", services, token);
            DetachedExpandedAiFixture.InvokeBattle(owner, "ValidateExpandedEffectContactCompletion");
            DetachedExpandedAiFixture.InvokeBattle(owner, "FlushExpandedEnemyReactions");
            Assert.DoesNotContain(owner.Events, entry => entry.Kind == "ActionComplete");
            DetachedExpandedAiFixture.InvokeBattle(owner, "CompleteActionPresentation", owner.ActiveAction, "Expanded action completed.", true);

            BattleEvent[] contacts = owner.Events.Where(entry => entry.Kind == "EffectContact" && entry.ActorId == "enemy-4").ToArray();
            Assert.Equal(targets, contacts.Select(contact => contact.TargetId));
            Assert.All(contacts, contact => Assert.Equal(0, contact.Amount));
            Assert.All(owner.Combatants.Where(actor => actor.IsPlayer), ally =>
            {
                Assert.Equal(ally.MaximumHp, ally.CurrentHp);
                if (selectsTargets)
                {
                    Assert.Equal("enemy-4", ally.LastAttackerId);
                    Assert.Equal((byte)252, ally.LastNativeAction!.Command);
                    Assert.Equal((byte)1, ally.LastNativeAction.ActionId);
                    Assert.Equal((byte)3, ally.LastNativeAction.AttackType);
                }
            });
            Assert.Single(owner.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == "enemy-4");
            Assert.Null(owner.ActiveAction);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EnemyAttackBit80ContactsTheSelectedKnockedOutAlly(bool ejection)
    {
        BattleNativeAction action = Physical with { Power = 0, AttackFlags = 0x83, StatusAttack = ejection ? (byte)255 : (byte)0, Statuses1 = ejection ? 0x10000u : 0u };
        byte[] turn = [4, 3, 7, 1, 6, 0];
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(Ai(turn), [action], 0));
        BattleSession battle = Start(turn, 4, 6, native: action, magicVitals: MagicSystemFixture.Create());
        Assert.Equal("ally-3", battle.ActiveAction!.TargetId);
        BattleCombatant target = Assert.Single(battle.Combatants, actor => actor.Id == "ally-3");
        target.NativeDeathCount = 0;
        target.CurrentHp = 0;
        target.NativeStatus0 |= 1;
        BattleSession candidate = DetachedExpandedAiFixture.PrepareActiveAction(battle);
        BattleSession.ExpandedHostedInvocation invocation = DetachedExpandedAiFixture.ReadPreparedInvocation(candidate);
        ExpandedBattleContact contact = Assert.Single(invocation.Contacts);
        Assert.Equal(target.Id, contact.RecipientId);
        Assert.Equal(ejection, (contact.Packet.Primary.BattleStatuses8 & 0x10000u) != 0);
        var (roster, aliases) = candidate.ReadBattlePresentationPacketBindings();
        NativeBattleGraphicsState graphics = NativeBattleHostedTestFixture.Graphics(roster, aliases, _ => new(0)) with { UiServices = NativeBattleUiServices.Initialize() };
        NativeBattleHostedTestFixture.BindProcess(candidate, graphics);
        DetachedExpandedAiFixture.InvokeBattle(candidate, "InitializeExpandedPartyPresentation");
        DeliverPreparedContact(candidate, target.Id);
        BattleCombatant committed = Assert.Single(candidate.Combatants, actor => actor.Id == target.Id);
        Assert.Equal(!ejection, committed.IsActive);
        if (ejection)
        {
            BattlePartyOccupancyChange change = Assert.Single(candidate.PartyOccupancyChanges);
            Assert.Equal(target.Slot, change.Slot);
            Assert.Equal((byte)3, change.OutgoingRow);
            Assert.Null(committed.Slot);
        }
        else
        {
            Assert.Empty(candidate.PartyOccupancyChanges);
            Assert.Equal(target.Slot, committed.Slot);
        }
        Assert.Single(candidate.Events, entry => entry.Kind == "EffectContact" && entry.ActorId == "enemy-4" && entry.TargetId == target.Id);
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
    }

    [Fact]
    public void EnemyStatisticOpcodeUsesOriginalSignedOperandAfterRestore()
    {
        BattleSession battle = Start([40, 0, 20, 0], 11, 11);
        BattleCombatant enemy = Assert.Single(battle.Combatants, actor => actor.Id == "enemy-4");
        Assert.Equal(216, enemy.Attack);
        BattleSession restored = DetachedExpandedAiFixture.Restore(battle.Capture());
        Assert.Equal(216, Assert.Single(restored.Combatants, actor => actor.Id == "enemy-4").Attack);
    }

    [Fact]
    public void SelfRemovalKeepsTheLogicalRosterPositionAcrossRestore()
    {
        byte[] script = [29, 200, 0];
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(Ai(script), [Physical], 0));
        Assert.Equal(ExpandedAiAdmission.RequiresOriginalSlots, NativeBattleExpandedAi.Evaluate(Ai([29, 0, 0]), [Physical], 0));
        BattleSession battle = Start(script, 11, 11);
        BattleCombatant removed = Assert.Single(battle.Combatants, actor => actor.Id == "enemy-4");
        BattleSession restored = DetachedExpandedAiFixture.Restore(battle.Capture());
        BattleEnemyActorReference self = new(removed.Id);
        BattleRosterSlot? slot = removed.Slot;
        foreach (BattleSession owner in new[] { battle, restored })
        {
            BattleRosterMutation.Operation.Remove pending = Assert.IsType<BattleRosterMutation.Operation.Remove>(Assert.Single(owner.QueuedActions).RosterOperation);
            Assert.Equal(self, pending.Source);
            Assert.Equal(new BattlePreviousTarget.Actor(self), pending.Target);
            BattleSession candidate = Assert.IsType<BattleSession>(DetachedExpandedAiFixture.InvokeBattle(owner, "CreatePreparedHostedActionCandidate", owner.Capture(), null, null));
            Queue<BattleAttackCommand> queue = Assert.IsType<Queue<BattleAttackCommand>>(typeof(BattleSession).GetField("actions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(candidate));
            Assert.Equal(pending, queue.Dequeue().RosterOperation);
            BattleCombatant participant = Assert.Single(candidate.Combatants, actor => actor.Id == removed.Id);
            Assert.True(participant.IsActive);
            DetachedExpandedAiFixture.InvokeBattle(candidate, "StageRosterOperation", participant, pending);
            BattleSession.ExpandedHostedOperation operation = Assert.Single(DetachedExpandedAiFixture.ReadPreparedOperations(candidate));
            BattlePresentationProcess.HostedDispatchControl.Model control = Assert.IsType<BattlePresentationProcess.HostedDispatchControl.Model>(operation.GetType().GetProperty("Control")!.GetValue(operation));
            Assert.Equal((ushort)105, control.Command);
            BattleModelRoster roster = candidate.ReadBattlePresentationRoster();
            Assert.Equal(candidate.ReadPresentationModelOwner(participant.Id), control.Owner);
            NativeBattleModelParticipantReleased receipt = new(control.Owner, participant.Id);
            DetachedExpandedAiFixture.InvokeBattle(candidate, "AcknowledgeExpandedModelRelease", roster, receipt);
            Assert.False(participant.IsActive);
            Assert.Empty(candidate.QueuedActions);
            Assert.True(participant.Untargetable);
            Assert.Empty(candidate.EnemyDefeats);
            BattleSession after = DetachedExpandedAiFixture.Restore(candidate.Capture());
            BattleCombatant restoredActor = Assert.Single(after.Combatants, actor => actor.Id == removed.Id);
            Assert.Equal(slot, restoredActor.Slot);
            Assert.False(restoredActor.IsActive);
            Assert.All(after.Combatants.Where(actor => actor.Id != removed.Id), actor => Assert.True(actor.IsActive));
        }
    }

    [Theory]
    [InlineData(1, 11)]
    [InlineData(2, 22)]
    public void InstalledActionShapeRepeatsTheWholeAllySideInOrder(byte hitCount, int contactCount)
    {
        BattleNativeAction native = Physical with { AttackType = 27, Power = 1, Hit = 99, HitCount = hitCount };
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(Ai([4, 204, 7, 1, 6, 0]), [native], 0));
        BattleSession battle = Start([4, 204, 7, 1, 6, 0], 11, 11, native: native);
        BattleSession candidate = DetachedExpandedAiFixture.PrepareActiveAction(battle);
        string[] contacts = DetachedExpandedAiFixture.ReadPreparedInvocation(candidate).Contacts.Select(contact => contact.RecipientId).ToArray();
        Assert.Equal(contactCount, contacts.Length);
        Assert.Equal(Enumerable.Range(0, hitCount).SelectMany(_ => Enumerable.Range(0, 11).Select(slot => $"ally-{slot}")), contacts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HitCallbackQueuesOneCounterAgainstTheEleventhAllyAndSurvivesRestore(bool retainAttacker)
    {
        BattleCombatantDefinition[] allies = Enumerable.Range(0, 11).Select(i => new BattleCombatantDefinition
        {
            Id = $"ally-{i}", Name = $"Ally {i}", IsPlayer = true, ModelId = i, CurrentHp = 1000, MaximumHp = 1000, Attack = 30, Hit = 255, Speed = 1,
            Abilities = [BattleAbility.Attack], InitialAtb = i == 10 ? BattleSession.AtbMaximum : 0,
            NativeAttack = Physical with { Command = 1, ActionId = 0 }
        }).ToArray();
        byte[] reaction = retainAttacker
            ? [14, 220, 203, 2, 220, 200, 3, 240, 0, 5, 0, 4, 220, 7, 1, 6, 0]
            : [2, 10, 203, 0, 10, 0, 5, 0, 4, 203, 7, 1, 6, 0];
        NativeBattleAiDefinition counter = new([[14, 220, 240, 0], [0], reaction, [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(8, 0, 1), 48).ToArray(), 0, []);
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(counter, [Physical], 0));
        BattleCombatantDefinition[] enemies = Enumerable.Range(0, 11).Select(i => new BattleCombatantDefinition
        {
            Id = $"enemy-{i}", Name = $"Enemy {i}", ModelId = 28, Level = 10, CurrentHp = 1000, MaximumHp = 1000, Speed = 1, Attack = 30,
            NativeAi = i == 10 ? counter : null
        }).ToArray();
        BattleSession battle = new(new() { Combatants = [.. allies, .. enemies], NativeActions = [Physical], NativeCommandSequences = NativeBattleCommandSequenceFixture.Values, NativeSeed = 0 }, BattleAtbMode.Normal);
        DetachedExpandedAiFixture.InterpretLeadingInitializers(battle);
        battle.QueueAttack("ally-10", "enemy-10");
        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchAction");
        battle = DetachedExpandedAiFixture.PrepareActiveAction(battle);
        DetachedExpandedAiFixture.InvokeBattle(battle, "InitializeExpandedPartyPresentation");
        DeliverPreparedContact(battle, "enemy-10");
        Assert.Empty(battle.QueuedActions);
        DetachedExpandedAiFixture.InvokeBattle(battle, "FlushExpandedEnemyReactions");
        BattleExpandedAiCallbackRequest callback = Assert.IsType<BattleExpandedAiCallbackRequest>(Assert.Single(battle.QueuedActions).ExpandedAiCallback);
        Assert.Equal(new BattleEnemyActorReference("enemy-10"), callback.Actor);
        Assert.Equal((byte)2, callback.Stage);
        DetachedExpandedAiFixture.InvokeBattle(battle, "CompleteActionPresentation", battle.ActiveAction, "Expanded action completed.", true);
        BattleSnapshot snapshot = battle.Capture();
        BattleSession restored = DetachedExpandedAiFixture.Restore(snapshot);
        DetachedExpandedAiFixture.InvokeBattle(restored, "InitializeExpandedPartyPresentation");
        BattleSession[] candidates = new[] { battle, restored };
        for (int index = 0; index < candidates.Length; index++)
        {
            BattleSession owner = candidates[index];
            Assert.Null(owner.ActiveAction);
            BattleAttackCommand packet = Assert.Single(owner.QueuedActions);
            BattleCombatant enemy = Assert.Single(owner.Combatants, actor => actor.Id == "enemy-10");
            Assert.Equal(callback, packet.ExpandedAiCallback);
            DetachedExpandedAiFixture.InvokeBattle(owner, "InterpretExpandedAiCallback", packet, callback, enemy);
            BattleAttackCommand queued = Assert.Single(owner.QueuedActions);
            Assert.Equal((byte)2, queued.NativeAiCallbackStage);
            Assert.Equal("ally-10", Assert.Single(ExplicitActors(queued.TargetRequest)));
            DetachedExpandedAiFixture.InvokeBattle(owner, "DispatchAction");
            BattleSession counterCandidate = DetachedExpandedAiFixture.PrepareActiveAction(owner);
            DeliverPreparedContact(counterCandidate, "ally-10");
            DetachedExpandedAiFixture.InvokeBattle(counterCandidate, "FlushExpandedEnemyReactions");
            DetachedExpandedAiFixture.InvokeBattle(counterCandidate, "CompleteActionPresentation", counterCandidate.ActiveAction, "Expanded action completed.", true);
            candidates[index] = counterCandidate;
        }
        NativeBattleParticipantSnapshot saved = Assert.IsType<NativeBattleParticipantSnapshot>(Assert.Single(snapshot.Combatants, actor => actor.Id == "enemy-10").NativeParticipant);
        if (retainAttacker)
        {
            BattleCombatant reopened = Assert.Single(battle.Combatants, actor => actor.Id == "enemy-10");
            Assert.Equal(new NativeBattleAiActorValue("ally-10", null), Assert.Single(reopened.AiActorReferences).Value);
            Assert.Equal(0u, reopened.AiVariables[0]);
        }
        else
        {
            Assert.Null(saved.ActorReferences);
        }
        Assert.Single(candidates[0].Events, entry => entry.Kind == "EffectContact" && entry.ActorId == "enemy-10" && entry.TargetId == "ally-10");
        Assert.Equal(JsonSerializer.Serialize(candidates[0].Capture()), JsonSerializer.Serialize(candidates[1].Capture()));
        Assert.Equal(candidates[0].ReadBattlePresentationRoster().Owners, candidates[1].ReadBattlePresentationRoster().Owners);
    }

    private static BattleSession Start(byte[] turn, int allyCount, int enemyCount, byte seed = 0, BattleNativeAction? native = null, NativeCharacterVitals? magicVitals = null)
    {
        BattleCombatantDefinition[] allies = Enumerable.Range(0, allyCount).Select(i => new BattleCombatantDefinition { Id = $"ally-{i}", Name = $"Ally {i}", IsPlayer = true, ModelId = i, MagicRecordId = magicVitals is null ? null : i, CurrentHp = 100 + i, MaximumHp = 100 + i, Speed = 1 }).ToArray();
        BattleCombatantDefinition[] enemies = Enumerable.Range(0, enemyCount).Select(i => new BattleCombatantDefinition
        {
            Id = $"enemy-{i}", Name = $"Enemy {i}", ModelId = 28, Level = 10, CurrentHp = 100, MaximumHp = 100, Speed = 1, Attack = 30,
            InitialAtb = i == 4 ? BattleSession.AtbMaximum : 0, NativeAi = i == 4 ? Ai(turn) : null,
            ExpandedEnemyBaseStatistics = turn[0] == 40 ? [-20, 0, 0, 0, 1, 0] : null
        }).ToArray();
        BattleSession battle = new(new() { Combatants = [.. allies, .. enemies], NativeActions = [native ?? Physical], MagicVitals = magicVitals, NativeSeed = seed }, BattleAtbMode.Normal);
        DetachedExpandedAiFixture.InterpretLeadingInitializers(battle);
        BattleCombatant callbackOwner = Assert.Single(battle.Combatants, actor => actor.Id == "enemy-4");
        DetachedExpandedAiFixture.InterpretScalarCallback(battle, callbackOwner.Id, 1);
        Assert.Equal(1, callbackOwner.AiTurnCount);
        if (battle.QueuedActions.FirstOrDefault() is { ActorId: "enemy-4", NativeAiCallbackStage: 1 })
        {
            DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchAction");
            Assert.Equal(callbackOwner.Id, battle.ActiveAction?.ActorId);
            Assert.Equal(BattleActionPhase.Windup, battle.ActiveAction?.Phase);
        }
        return battle;
    }

    private static NativeBattleAiDefinition Ai(byte[] turn)
    {
        return new([[0], turn, [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(8, 0, 1), 48).ToArray(), 0, []);
    }

    private static BattleNativeAction Physical => new(8, 1, 3, 0)
    {
        Name = "Physical", MagicId = 0, AttackType = 1, Power = 10, HitCount = 1, TargetFlags = null, AttackFlags = 0, DamagePresentation = 4, Element = 0, ElementPercent = null,
        StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = 0, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[20]], SupplementalRecord = []
    };

    private static IReadOnlyList<string> AssertRestoredContactPlan(BattleSession battle, BattleSnapshot snapshot)
    {
        BattleSession candidate = DetachedExpandedAiFixture.PrepareActiveAction(battle);
        BattleSession restored = DetachedExpandedAiFixture.PrepareActiveAction(DetachedExpandedAiFixture.Restore(snapshot));
        BattleSession.ExpandedHostedInvocation expected = DetachedExpandedAiFixture.ReadPreparedInvocation(candidate);
        BattleSession.ExpandedHostedInvocation actual = DetachedExpandedAiFixture.ReadPreparedInvocation(restored);
        Assert.Equal(expected.Header, actual.Header);
        Assert.Equal(expected.Contacts.ToArray(), actual.Contacts.ToArray());
        DetachedExpandedAiFixture.AssertSameRandom(candidate.Capture().Random, restored.Capture().Random);
        return expected.Contacts.Select(contact => contact.RecipientId).ToArray();
    }

    private static void DeliverPreparedContact(BattleSession candidate, string recipient)
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        const long token = 1;
        BattleSession.ExpandedHostedInvocation invocation = DetachedExpandedAiFixture.ReadPreparedInvocation(candidate);
        ExpandedBattleContact contact = Assert.Single(invocation.Contacts);
        Assert.Equal(recipient, contact.RecipientId);
        FieldInfo cursorField = typeof(BattleSession).GetField("expandedOperationCursor", fields)!;
        BattleSession.ExpandedOperationCursor cursor = Assert.IsType<BattleSession.ExpandedOperationCursor>(cursorField.GetValue(candidate));
        cursorField.SetValue(candidate, cursor with { Current = cursor.Operations.IndexOf(invocation) });
        typeof(BattleSession).GetField("expandedHostedActionToken", fields)!.SetValue(candidate, token);
        BattleModelRoster roster = candidate.ReadBattlePresentationRoster();
        object? bridge = DetachedExpandedAiFixture.InvokeBattle(candidate, "PrepareExpandedHostedContactBridge", invocation, roster);
        DetachedExpandedAiFixture.InvokeBattle(candidate, "BindExpandedHostedContactTracking", invocation, roster, bridge);
        NativeBattleModelLifecycleServices services = candidate.CaptureModelLifecycleServices(roster);
        services.EmitContact(contact.Packet with { Occurrence = new BattleContactOccurrence(0) });
        DetachedExpandedAiFixture.InvokeBattle(candidate, "ApplyExpandedHostedFrameReceipts", services, token);
        DetachedExpandedAiFixture.InvokeBattle(candidate, "ValidateExpandedEffectContactCompletion");
    }
    private static IEnumerable<string> ExplicitActors(BattleTargetRequest request)
    {
        return Assert.IsType<BattleTargetSelection.Explicit>(request.Selection).Actors.Select(actor => actor.ActorId);
    }

}
