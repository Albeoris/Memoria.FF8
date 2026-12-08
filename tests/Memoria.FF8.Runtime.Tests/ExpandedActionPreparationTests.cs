using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class ExpandedActionPreparationTests
{
    private const int Card = (29 << 16) | 10;
    private const int MiniMog = (38 << 16) | 255;
    private const byte CardReward = 4;
    private static readonly MethodInfo AdvanceExpandedAction = typeof(BattleSession).GetMethod("AdvanceExpandedAction", BindingFlags.Instance | BindingFlags.NonPublic)!;

    [Fact]
    public void InstalledActionContractComparesReloadedBytesAndExactPresentationFields()
    {
        BattleNativeAction installed = Create().ReadDefinition().NativeActions.Single(action => action.Command == 2) with
        {
            SupplementalRecord = [6, 9],
            PresentationInvocation = new(2, 1, 4)
        };
        BattleNativeAction restored = JsonSerializer.Deserialize<BattleNativeAction>(JsonSerializer.Serialize(installed))!;

        Assert.False(installed.RawRecord == restored.RawRecord);
        Assert.False(installed.SupplementalRecord == restored.SupplementalRecord);
        Assert.True(installed.MatchesInstalledContract(restored));
        Assert.False(installed.MatchesInstalledContract(restored with { RawRecord = restored.RawRecord.SetItem(0, 1) }));
        Assert.False(installed.MatchesInstalledContract(restored with { SupplementalRecord = restored.SupplementalRecord.SetItem(1, 10) }));
        Assert.False(installed.MatchesInstalledContract(restored with { PresentationInvocation = new(2, 1, 5) }));
        Assert.False(installed.MatchesInstalledContract(restored with { Formula = new(BattleActionDamageFormula.Magic, BattleActionStatusOperation.Remove) }));
        Assert.False(installed.MatchesInstalledContract(restored with { SupplementalRecord = default }));
    }

    [Fact]
    public void ImmediateActionSeedRestoresPrivateCopiesAndPreservesInternalAliases()
    {
        uint[] variables = [17, 0, 0, 0, 0, 0, 0, 0];
        BattleSnapshot live = Create().Capture() with { NativeAiVariables = variables, PersistentAiVariables = variables };
        BattleSnapshot seed = NativeBattleStorageSnapshots.CaptureImmediateActionSeed(live with { Definition = null! });
        Assert.Same(variables, seed.NativeAiVariables);

        BattleSnapshot candidate = NativeBattleStorageSnapshots.Restore(seed);
        BattleSnapshot preflight = NativeBattleStorageSnapshots.Restore(seed);
        Assert.Same(candidate.NativeAiVariables, candidate.PersistentAiVariables);
        Assert.Same(preflight.NativeAiVariables, preflight.PersistentAiVariables);
        candidate.NativeAiVariables![0] = 19;
        candidate.MagicVitals!.Records[1].Junction.MagicJunctions[0] ^= 1;
        preflight.NativeAiVariables![1] = 23;

        Assert.Equal(17u, live.NativeAiVariables![0]);
        Assert.Equal(17u, preflight.NativeAiVariables[0]);
        Assert.Equal(0u, candidate.NativeAiVariables[1]);
        Assert.Equal(0u, live.NativeAiVariables[1]);
        Assert.Equal(live.MagicVitals!.Records[1].Junction.MagicJunctions[0], preflight.MagicVitals!.Records[1].Junction.MagicJunctions[0]);
        Assert.NotEqual(candidate.MagicVitals.Records[1].Junction.MagicJunctions[0], preflight.MagicVitals.Records[1].Junction.MagicJunctions[0]);
    }

    [Fact]
    public void InstalledActionCatalogPreservesCrisisSelectionAndAmbiguity()
    {
        BattleDefinition definition = Create().ReadDefinition();
        BattleNativeAction fire = definition.NativeActions.Single(action => action.Command == 2);
        BattleNativeAction crisisThree = fire with { ActionId = 267, CrisisLevel = 3 };
        BattleNativeAction crisisFour = crisisThree with { CrisisLevel = 4 };
        BattleNativeAction ambiguous = fire with { CrisisLevel = 3 };
        BattleSession owner = new(definition with { NativeActions = [.. definition.NativeActions, crisisThree, crisisFour, ambiguous] }, BattleAtbMode.TurnBased);
        MethodInfo find = typeof(BattleSession).GetMethod("FindInstalledNativeAction", BindingFlags.Instance | BindingFlags.NonPublic)!;

        Assert.Equal(fire, find.Invoke(owner, [(byte)2, (ushort)1, null]));
        Assert.Equal(crisisFour, find.Invoke(owner, [(byte)2, (ushort)267, (byte)4]));
        TargetInvocationException duplicate = Assert.Throws<TargetInvocationException>(() => find.Invoke(owner, [(byte)2, (ushort)1, (byte)3]));
        TargetInvocationException missing = Assert.Throws<TargetInvocationException>(() => find.Invoke(owner, [(byte)2, (ushort)267, (byte)1]));
        Assert.IsType<NotSupportedException>(duplicate.InnerException);
        Assert.IsType<NotSupportedException>(missing.InnerException);
    }

    [Theory]
    [InlineData(BattleAbility.Attack, false)]
    [InlineData(BattleAbility.Magic, false)]
    [InlineData(BattleAbility.Draw, false)]
    [InlineData(BattleAbility.Draw, true)]
    public void AttachedOrdinaryAdmissionPreservesCommittedEventsAndActorOwners(BattleAbility ability, bool cast)
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        MethodInfo admit = typeof(BattleSession).GetMethod("PrepareAndPublishExpandedAction", privateInstance)!;
        BattleSession owner = Create(gunblade: ability == BattleAbility.Attack, secondEnemy: true);
        if (ability == BattleAbility.Attack)
        {
            owner.QueueAttack("caster", "enemy");
        }
        else
        {
            owner.QueueAction("caster", "enemy", ability, 1, cast, drawCastTargetId: cast ? "enemy" : null);
        }
        ReachCommit(owner);
        var (roster, aliases) = owner.ReadBattlePresentationPacketBindings();
        byte casterModel = (byte)owner.Combatants[0].ModelId;
        NativeBattleGraphicsDefinition resources = NativeBattleHostedTestFixture.CreateGraphicsDefinition(
            new NativeBattleGraphicsBinding("caster", casterModel, new([0, 0])),
            new NativeBattleGraphicsBinding("enemy", 16, new([0, 0])),
            new NativeBattleGraphicsBinding("other-enemy", 16, new([0, 0])));
        NativeBattleGraphicsState graphics = NativeBattleHostedTestFixture.Graphics(roster, aliases, model =>
            NativeBattleGraphicsModels.ClearUnloadedModel(null, null, null, null, null) with { ModelId4 = model is BattlePartyModelOwner ? casterModel : (byte)16 });
        NativeBattleHostedTestFixture.BindProcess(owner, graphics with { EntryReady = true }, resources);
        BattleEvent[] oldEvents = owner.Events.ToArray();
        Assert.NotEmpty(oldEvents);
        BattleCombatant[] actors = owner.Combatants.ToArray();
        List<BattleEvent> published = [];
        owner.DiagnosticEventPublished += published.Add;

        admit.Invoke(owner, [owner.ActiveAction!]);

        AssertActorIdentity(actors, owner);
        Assert.Equal(BattleActionPhase.Recovery, owner.ActiveAction?.Phase);
        Assert.NotNull(owner.Presentation!.HostedActiveActionToken);
        for (int index = 0; index < oldEvents.Length; index++)
        {
            Assert.Same(oldEvents[index], owner.Events[index]);
        }
        Assert.Equal(owner.Events.Skip(oldEvents.Length), published);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hosted_candidate_retains_successful_draw_context_and_header(bool cast)
    {
        BattleSession candidate = Create();
        candidate.QueueAction("caster", "enemy", BattleAbility.Draw, 1, cast, drawCastTargetId: cast ? "enemy" : null);
        ReachCommit(candidate);
        (BattleActionPresentation command, NativeBattleActionHeaderPreparation header) = StageHostedInvocation(candidate);

        Assert.Equal(cast, command.DrawCast);
        Assert.Equal(cast ? "enemy" : null, command.DrawCastTargetId);
        Assert.False(command.NativeDraw!.Failed);
        Assert.Equal((byte)1, command.NativeDraw.Selection);
        Assert.Equal((byte)6, header.Command);
        Assert.Equal(NativeBattleCommandSequenceFixture.Values[cast ? 9 : 10], header.Sequence);
        Assert.Equal(cast ? (ushort)1 : (ushort)15, header.Effect);
    }

    [Fact]
    public void Hosted_attack_prepares_while_its_own_damage_callback_is_queued()
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        BattleSession battle = Create(gunblade: true);
        battle.QueueAttack("caster", "enemy");
        BattleAttackCommand attack = Assert.Single(battle.QueuedActions);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "caster");
        typeof(BattleSession).GetMethod("QueueExpandedAiCallback", privateInstance)!.Invoke(battle, [caster, 2, null]);
        typeof(BattleSession).GetMethod("DispatchAction", privateInstance)!.Invoke(battle, null);
        Assert.Equal(BattleActionPhase.Windup, battle.ActiveAction?.Phase);
        BattleSnapshot snapshot = battle.Capture();
        BattleExpandedAiCallbackRequest callback = Assert.IsType<BattleExpandedAiCallbackRequest>(Assert.Single(snapshot.QueuedActions).ExpandedAiCallback);

        BattleSession restored = battle.ForkForContinuation();

        Assert.Equal(new BattleExpandedAiCallbackRequest(new BattlePartyActorReference("caster"), 2), callback);
        Assert.True(restored.Combatants.Single(actor => actor.Id == "caster").IsBusy);
        (_, NativeBattleActionHeaderPreparation header) = StageHostedInvocation(restored);
        Assert.Equal((byte)1, header.Command);
        Assert.Equal(callback, Assert.Single(restored.QueuedActions).ExpandedAiCallback);
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(snapshot with { QueuedActions = [.. snapshot.QueuedActions, attack] }));
    }

    [Fact]
    public void Hosted_candidate_preserves_original_attack_and_only_prepares_the_Gunblade_placeholder()
    {
        BattleSession candidate = Create(gunblade: true);
        candidate.SetGunbladeMode(BattleGunbladeMode.Automatic);
        candidate.QueueAttack("caster", "enemy");
        ReachCommit(candidate);
        BattleSnapshot before = candidate.Capture();
        (BattleActionPresentation command, NativeBattleActionHeaderPreparation header) = StageHostedInvocation(candidate);

        Assert.Equal((byte)1, command.NativeQueuedCommand);
        Assert.Equal((byte)1, command.NativeAction!.Command);
        Assert.Equal((byte)1, header.Command);
        Assert.Equal((ushort)0, header.Effect);
        Assert.Equal(NativeBattleCommandSequenceFixture.Values[1], header.Sequence);
        object invocation = ReadHostedInvocation(candidate);
        Assert.True((bool)invocation.GetType().GetProperty("PendingGunblade", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(invocation)!);
        ExpandedBattleContact placeholder = Assert.Single((ImmutableArray<ExpandedBattleContact>)invocation.GetType().GetProperty("Contacts")!.GetValue(invocation)!);
        Assert.Equal((ushort)0, placeholder.Packet.Primary.Amount6);
        Assert.Equal(before.Combatants.Select(actor => actor.CurrentHp), candidate.Capture().Combatants.Select(actor => actor.CurrentHp));
        Assert.Equal(JsonSerializer.Serialize(before.Random), JsonSerializer.Serialize(candidate.Capture().Random));

        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        BattleModelRoster roster = candidate.ReadBattlePresentationRoster();
        object bridge = typeof(BattleSession).GetMethod("PrepareExpandedHostedContactBridge", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [invocation, roster])!;
        typeof(BattleSession).GetMethod("BindExpandedHostedContactTracking", privateInstance)!.Invoke(candidate, [invocation, roster, bridge]);
        SetHostedOperationIndex(candidate, privateInstance, 0);
        typeof(BattleSession).GetField("expandedHostedActionToken", privateInstance)!.SetValue(candidate, 1L);
        NativeBattleModelLifecycleServices services = candidate.CaptureModelLifecycleServices(roster);
        services.EmitContact(placeholder.Packet);
        MethodInfo acknowledger = typeof(BattleSession).GetMethod("ApplyExpandedHostedFrameReceipts", privateInstance)!;
        string staged = Snapshot(candidate);
        for (int repeat = 0; repeat < 2; repeat++)
        {
            TargetInvocationException failure = Assert.Throws<TargetInvocationException>(() => acknowledger.Invoke(candidate, [services, 1L]));
            Assert.Contains("placeholder before recomputation", Assert.IsType<InvalidDataException>(failure.InnerException).Message);
        }
        Assert.Equal(staged, Snapshot(candidate));
        Assert.Same(invocation, ReadHostedInvocation(candidate));
        typeof(BattleSession).GetField("nativeActionScratch", privateInstance)!.SetValue(candidate, candidate.Capture().NativeActionScratch! with { FinisherPendingE03 = null });
        string unknownBefore = Snapshot(candidate);
        BattleModelOwner source = candidate.ReadPresentationModelOwner("caster");
        MethodInfo recompute = typeof(BattleSession).GetMethod("ResolveExpandedGunbladeContact", privateInstance)!;
        TargetInvocationException unknown = Assert.Throws<TargetInvocationException>(() => recompute.Invoke(candidate, [invocation, placeholder, new NativeBattleTriggerReceipt(source, 1, 1, 25, 32)]));
        Assert.Contains("E03", Assert.IsType<NotSupportedException>(unknown.InnerException).Message);
        Assert.Equal(unknownBefore, Snapshot(candidate));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void TargetlessMagicRetainsOnlyDispatchedCasts(int count, bool firstStillValid)
    {
        BattleDefinition definition = Create(secondEnemy: true, groupSpell: count == 1).ReadDefinition();
        BattleSession session = new(definition with { Tuning = definition.Tuning with { PresentTargetlessActionFailure = true } }, BattleAtbMode.TurnBased);
        BattleSnapshot initial = session.Capture();
        session = BattleSession.Restore(initial with { NativeScriptState = initial.NativeScriptState with { DisableAutomaticTargetReplacement = true } });
        session.Combatants[0].NativeStatus1 |= 0x20000;
        session.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: count == 2 ? ["enemy", "other-enemy"] : null);
        ReachCommit(session);
        session.Combatants.Single(actor => actor.Id == "enemy").Untargetable = !firstStillValid;
        session.Combatants.Single(actor => actor.Id == "other-enemy").Untargetable = true;
        BattleSnapshot pending = session.Capture();
        BattleSession restored = BattleSession.Restore(pending);
        foreach (BattleSession candidate in new[] { session, restored })
        {
            var previousActions = candidate.Combatants.Select(actor => actor.LastNativeAction).ToArray();
            var (_, header) = StageHostedInvocation(candidate);
            if (firstStillValid)
            {
                Assert.Equal((byte)2, header.Command);
                Assert.Equal((ushort)1, header.Action);
                Assert.Equal(2, candidate.MagicVitals!.GetMagicCount(1, 1));
            }
            else
            {
                Assert.Equal(((byte)0, (byte)10, (ushort)9, (ushort)0), (header.Command, header.Sequence, header.Action, header.Effect));
                Assert.Null(header.Data);
                Assert.Equal(3, candidate.MagicVitals!.GetMagicCount(1, 1));
                Assert.Equal(JsonSerializer.Serialize(pending.Random), JsonSerializer.Serialize(candidate.Capture().Random));
                Assert.Equal(previousActions, candidate.Combatants.Select(actor => actor.LastNativeAction));
            }
            Assert.Empty(candidate.MagicVitals!.MagicSystem.Reservations);
        }
    }

    [Theory]
    [InlineData(BattleAbility.Draw, 1, 0x47EBD0u, 6)]
    [InlineData(BattleAbility.Magic, 1, 0x47E970u, 1)]
    [InlineData(BattleAbility.NativeCommand, Card, 0x47EC70u, 50)]
    [InlineData(BattleAbility.NativeCommand, MiniMog, 0x47EBD0u, 38)]
    public void Failed_hosted_control_executes_formula_provenance_without_contact_or_stock_debit(BattleAbility ability, int id, uint titleCallback, ushort titleIndex)
    {
        string target = id == MiniMog ? "caster" : "enemy";
        BattleSession candidate = Create(card: id == Card, miniMog: id == MiniMog, failSpecial: id is Card or MiniMog);
        candidate.QueueAction("caster", target, ability, id);
        if (id == MiniMog)
        {
            BattleAttackCommand queued = Assert.Single(candidate.QueuedActions);
            Assert.Null(queued.NativeAction!.TargetFlags);
            Assert.Equal(new BattleTargetSelection.SideGroup(BattleTargetSide.Both), queued.TargetRequest.Selection);
        }
        ReachCommit(candidate);
        BattleCombatant caster = candidate.Combatants[0];
        BattleCombatant recipient = candidate.Combatants.Single(actor => actor.Id == target);
        if (ability is BattleAbility.Draw or BattleAbility.Magic)
        {
            caster.NativeStatus0 |= 0x10;
        }
        var before = candidate.Capture();
        (BattleActionPresentation command, NativeBattleActionHeaderPreparation header) = StageHostedInvocation(candidate);
        Assert.Equal((byte)0, header.Command);
        Assert.Equal((byte)10, header.Sequence);
        Assert.Equal((ushort)9, header.Action);
        Assert.Equal((ushort)0, header.Effect);
        Assert.Equal(titleCallback, header.Data!.ProducerAddress);
        Assert.Equal(titleIndex, header.Data.Argument);
        Assert.Equal(ability, command.Ability);
        Assert.Equal((byte)3, recipient.LastNativeAction!.AttackType);
        Assert.Equal(before.Combatants.Select(actor => actor.CurrentHp), candidate.Capture().Combatants.Select(actor => actor.CurrentHp));
        Assert.Equal(before.MagicVitals!.GetMagicCount(1, 1), candidate.MagicVitals!.GetMagicCount(1, 1));
        Assert.Equal(before.NativeGil, candidate.Capture().NativeGil);
        Assert.Equal(BattleActionPhase.Recovery, candidate.ActiveAction!.Phase);
        Assert.DoesNotContain(candidate.Events, item => item.Kind is "EffectContact" or "ActionComplete");

        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        object invocation = ReadHostedInvocation(candidate);
        Assert.Empty((ImmutableArray<ExpandedBattleContact>)invocation.GetType().GetProperty("Contacts")!.GetValue(invocation)!);
        BattleModelRoster roster = candidate.ReadBattlePresentationRoster();
        object? bridge = typeof(BattleSession).GetMethod("PrepareExpandedHostedContactBridge", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [invocation, roster]);
        Assert.Null(bridge);
        SetHostedOperationIndex(candidate, privateInstance, 0);
        typeof(BattleSession).GetMethod("BindExpandedHostedContactTracking", privateInstance)!.Invoke(candidate, [invocation, roster, bridge]);
        typeof(BattleSession).GetMethod("ValidateExpandedEffectContactCompletion", privateInstance)!.Invoke(candidate, []);
        typeof(BattleSession).GetField("expandedHostedActionToken", privateInstance)!.SetValue(candidate, 1L);
        NativeBattleModelLifecycleServices services = candidate.CaptureModelLifecycleServices(roster);
        services.EmitContact(new(new(candidate.ReadPresentationModelOwner(target), 0, 0, 0, 0, 0, 0), null));
        MethodInfo acknowledge = typeof(BattleSession).GetMethod("ApplyExpandedHostedFrameReceipts", privateInstance)!;
        Assert.Contains("unexpected contact", Assert.IsType<InvalidDataException>(Assert.Throws<TargetInvocationException>(() => acknowledge.Invoke(candidate, [services, 1L])).InnerException).Message);
    }

    [Fact]
    public void A_missing_reservation_still_cancels_silenced_magic_before_hosted_admission()
    {
        BattleSession candidate = Create();
        _ = candidate.PlanStrategicAutoPlayInput(null);
        candidate.QueueAction("caster", "enemy", BattleAbility.Magic, 1);
        ReachCommit(candidate);
        Assert.False(candidate.CanUseStrategicResource("caster", BattleAbility.Magic, 1));
        candidate.Combatants[0].NativeStatus0 |= 0x10;
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        string reservation = Assert.IsType<string>(candidate.ActiveAction!.MagicReservationId);
        typeof(BattleSession).GetMethod("ReleaseMagicReservation", privateInstance)!.Invoke(candidate, [reservation]);
        typeof(BattleSession).GetField("preparingExpandedHostedAction", privateInstance)!.SetValue(candidate, true);
        typeof(BattleSession).GetMethod("CommitExpandedAction", privateInstance)!.Invoke(candidate, [candidate.ActiveAction]);
        Assert.Null(candidate.ActiveAction);
        Assert.Empty(((System.Collections.IEnumerable)ReadHostedOperations(candidate, privateInstance)).Cast<object>());
        Assert.Equal(3, candidate.GetAvailableMagicCasts("caster", 1));
        Assert.True(candidate.CanUseStrategicResource("caster", BattleAbility.Magic, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hosted_graphics_require_no_impact_receipt_and_validate_optional_context_occurrences(bool hasContext)
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        BattleSession owner = Create();
        BattleModelRoster roster = owner.ReadBattlePresentationRoster();
        BattleModelOwner source = owner.ReadPresentationModelOwner("enemy");
        BattleModelOwner target = owner.ReadPresentationModelOwner("caster");
        BattleActionPresentation command = new("enemy", "caster", BattleActionPhase.Recovery, BattleTargetRequest.None, BattleAbility.EnemyAbility, 1)
        {
            NativeGraphic = new(110),
            NativeAiCallbackStage = 2,
            NativeQueuedCommand = 252
        };
        NativeBattleActionHeaderPreparation header = new(source, 252, 0, -1, 1, 110, null);
        NativeBattleContactPacket contact = new(new(target, 0, 0, 1, 0, 0, 0), null);
        ImmutableArray<ExpandedBattleContact> contacts = hasContext ? [new("caster", contact)] : [];
        typeof(BattleSession).GetField("preparingExpandedHostedAction", privateInstance)!.SetValue(owner, true);
        MethodInfo stage = typeof(BattleSession).GetMethod("StageExpandedHostedInvocation", privateInstance)!;
        NativeBattleActionHeaderPreparation wrongHeader = header with { Command = 2 };
        Assert.IsType<InvalidDataException>(Assert.Throws<TargetInvocationException>(() => stage.Invoke(owner, [command, wrongHeader, contacts, null])).InnerException);
        if (!hasContext)
        {
            Assert.IsType<NotSupportedException>(Assert.Throws<TargetInvocationException>(() => stage.Invoke(owner, [command with { NativeGraphic = null }, wrongHeader, contacts, null])).InnerException);
        }
        stage.Invoke(owner, [command, header, contacts, null]);
        object invocation = ReadHostedInvocation(owner);
        object? bridge = typeof(BattleSession).GetMethod("PrepareExpandedHostedContactBridge", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [invocation, roster]);
        typeof(BattleSession).GetMethod("BindExpandedHostedContactTracking", privateInstance)!.Invoke(owner, [invocation, roster, bridge]);
        SetHostedOperationIndex(owner, privateInstance, 0);
        typeof(BattleSession).GetField("expandedHostedActionToken", privateInstance)!.SetValue(owner, 1L);
        MethodInfo validate = typeof(BattleSession).GetMethod("ValidateExpandedEffectContactCompletion", privateInstance)!;
        MethodInfo acknowledge = typeof(BattleSession).GetMethod("ApplyExpandedHostedFrameReceipts", privateInstance)!;
        validate.Invoke(owner, []);

        NativeBattleModelLifecycleServices services = owner.CaptureModelLifecycleServices(roster);
        services.EmitContact(contact);
        Assert.IsType<InvalidDataException>(Assert.Throws<TargetInvocationException>(() => acknowledge.Invoke(owner, [services, 1L])).InnerException);
        if (hasContext)
        {
            services = owner.CaptureModelLifecycleServices(roster);
            services.EmitContact(contact with { Occurrence = new(1) });
            Assert.IsType<NotSupportedException>(Assert.Throws<TargetInvocationException>(() => acknowledge.Invoke(owner, [services, 1L])).InnerException);
            services = owner.CaptureModelLifecycleServices(roster);
            services.EmitContact(contact with { Occurrence = new(0) });
            acknowledge.Invoke(owner, [services, 1L]);
            validate.Invoke(owner, []);
            Assert.IsType<InvalidDataException>(Assert.Throws<TargetInvocationException>(() => acknowledge.Invoke(owner, [services, 1L])).InnerException);
        }
        Assert.DoesNotContain(owner.Events, item => item.Kind is "EffectContact" or "Damage" or "Healing");
    }

    [Fact]
    public void Ordered_hosted_contact_debits_its_own_enemy_draw_once_and_keeps_newer_pending_draw()
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        BattleSession owner = Create();
        BattleCombatant caster = owner.Combatants.Single(actor => actor.Id == "caster");
        caster.NativePresentationStatus = new(caster.NativeStatus0, caster.NativeStatus1);
        BattleModelRoster roster = owner.ReadBattlePresentationRoster();
        BattleModelOwner casterModel = owner.ReadPresentationModelOwner("caster");
        BattleTargetRequest targeting = new(new BattleTargetSelection.Explicit([new BattlePartyActorReference("caster")]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None);
        BattleActionPresentation command = new("enemy", "caster", BattleActionPhase.Recovery, targeting, BattleAbility.Magic, 1);
        NativeBattleContactPacket packet = new(new(casterModel, 0, 0, 0, 0, 0, 0), null);
        BattlePendingEnemyDraw original = new("enemy", 1, 1);
        BattlePendingEnemyDraw newer = new("enemy", 1, 2);
        FieldInfo pending = typeof(BattleSession).GetField("pendingEnemyDraw", privateInstance)!;
        pending.SetValue(owner, original);
        typeof(BattleSession).GetField("preparingExpandedHostedAction", privateInstance)!.SetValue(owner, true);
        object? captured = typeof(BattleSession).GetMethod("TakePendingHostedEnemyDraw", privateInstance)!.Invoke(owner, []);
        Assert.Same(original, captured);
        Assert.Null(pending.GetValue(owner));
        typeof(BattleSession).GetMethod("StageExpandedHostedInvocation", privateInstance)!.Invoke(owner, [command, new NativeBattleActionHeaderPreparation(owner.ReadPresentationModelOwner("enemy"), 2, 5, -1, 1, 1, null), ImmutableArray.Create(new ExpandedBattleContact("caster", packet)), captured]);
        object invocation = Assert.Single(((System.Collections.IEnumerable)ReadHostedOperations(owner, privateInstance)).Cast<object>());
        object bridge = typeof(BattleSession).GetMethod("PrepareExpandedHostedContactBridge", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [invocation, roster])!;
        typeof(BattleSession).GetMethod("BindExpandedHostedContactTracking", privateInstance)!.Invoke(owner, [invocation, roster, bridge]);
        typeof(BattleSession).GetMethod("InitializeExpandedPartyPresentation", privateInstance)!.Invoke(owner, []);
        SetHostedOperationIndex(owner, privateInstance, 0);
        typeof(BattleSession).GetField("expandedHostedActionToken", privateInstance)!.SetValue(owner, 1L);
        pending.SetValue(owner, newer);
        NativeBattleModelLifecycleServices services = owner.CaptureModelLifecycleServices(roster);
        services.EmitContact(packet);
        MethodInfo acknowledger = typeof(BattleSession).GetMethod("ApplyExpandedHostedFrameReceipts", privateInstance)!;
        int before = owner.GetAvailableMagicCasts("caster", 1);

        acknowledger.Invoke(owner, [services, 1L]);

        Assert.Equal(before - 1, owner.GetAvailableMagicCasts("caster", 1));
        Assert.Same(newer, pending.GetValue(owner));
        Assert.Single(owner.Events, item => item.Kind == "EnemyDrawStock");
        Assert.Throws<TargetInvocationException>(() => acknowledger.Invoke(owner, [services, 1L]));
        Assert.Equal(before - 1, owner.GetAvailableMagicCasts("caster", 1));
        Assert.Same(newer, pending.GetValue(owner));
        Assert.Single(owner.Events, item => item.Kind == "EnemyDrawStock");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Gunblade_replacement_binds_the_latest_pending_draw_and_debits_it_only_at_the_primary_contact(bool newerPending, bool aiCallback)
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        BattleSession owner = Create(gunblade: true, enemyWithMagicStock: true);
        Assert.Equal((byte)0, Assert.Single(owner.QueuedActions).ExpandedAiCallback!.Stage);
        DetachedExpandedAiFixture.InterpretLeadingInitializers(owner);
        Assert.Empty(owner.QueuedActions);
        typeof(BattleSession).GetMethod("InitializeExpandedPartyPresentation", privateInstance)!.Invoke(owner, []);
        FieldInfo pending = typeof(BattleSession).GetField("pendingEnemyDraw", privateInstance)!;
        FieldInfo progressField = typeof(BattleSession).GetField("expandedInvocationProgress", privateInstance)!;
        BattlePendingEnemyDraw held = new("enemy", 1, 1);
        BattlePendingEnemyDraw? newer = newerPending ? new("enemy", 1, 2) : null;
        pending.SetValue(owner, held);
        owner.QueueAttack("caster", "enemy");
        ReachCommit(owner);
        (_, NativeBattleActionHeaderPreparation header) = StageHostedInvocation(owner);
        object invocation = ReadHostedInvocation(owner);
        Assert.Same(held, invocation.GetType().GetProperty("EnemyDraw")!.GetValue(invocation));
        Assert.Null(pending.GetValue(owner));
        ExpandedBattleContact placeholder = Assert.Single((ImmutableArray<ExpandedBattleContact>)invocation.GetType().GetProperty("Contacts")!.GetValue(invocation)!);

        BattleModelRoster roster = owner.ReadBattlePresentationRoster();
        object bridge = typeof(BattleSession).GetMethod("PrepareExpandedHostedContactBridge", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [invocation, roster])!;
        typeof(BattleSession).GetMethod("BindExpandedHostedContactTracking", privateInstance)!.Invoke(owner, [invocation, roster, bridge]);
        pending.SetValue(owner, newer);
        var (_, aliases) = owner.ReadBattlePresentationPacketBindings();
        NativeBattleGraphicsState graphics = NativeBattleHostedTestFixture.Graphics(roster, aliases, _ => NativeBattleGraphicsModels.ClearUnloadedModel(null, null, null, null, null) with { ModelId4 = 0 });
        PropertyInfo graphicsProperty = typeof(BattlePresentationProcess).GetProperty(nameof(BattlePresentationProcess.NativeGraphics))!;
        NativeBattleGraphicsRules rules = new(NativeFieldRuntimeProfile.FF8EnExecutableHash, Enumerable.Repeat((sbyte)-1, 16).ToImmutableArray(), Enumerable.Repeat((sbyte)-1, 32).ToImmutableArray());
        NativeBattleGraphicsDefinition resources = new(rules, [new("caster", 0, new([0, 0]))], []);
        BattlePresentationProcess process = NativeBattleHostedTestFixture.SeedProcess(owner, graphics with { EntryReady = true }, resources);
        NativeBattleContactPacket wrongRecipient = placeholder.Packet with { Primary = placeholder.Packet.Primary with { Recipient = header.Source } };
        long token = process.BeginHostedAction(header, [wrongRecipient]);
        NativeBattleTriggerReceipt receipt = new(header.Source, 1, 1, 25, 32);
        graphicsProperty.SetValue(process, process.Graphics with { PendingTrigger = receipt });
        NativeBattleGraphicsState originalGraphics = process.Graphics;
        NativeBattleActionPacketsState rejectedPackets = process.ActionPackets;
        BattleActionHeaderReference admittedHeader = Assert.Single(rejectedPackets.PublishedHeaders()).Reference;
        invocation.GetType().GetProperty("HeaderReference", privateInstance)!.SetValue(invocation, admittedHeader);
        BattlePendingEnemyDraw? ReadBoundDraw()
        {
            object progress = progressField.GetValue(owner)!;
            return (BattlePendingEnemyDraw?)progress.GetType().GetField("EnemyDraw", privateInstance | BindingFlags.Public)!.GetValue(progress);
        }

        SetHostedOperationIndex(owner, privateInstance, 0);
        typeof(BattleSession).GetField("expandedHostedActionToken", privateInstance)!.SetValue(owner, token);
        BattleActionPresentation active = owner.ActiveAction!;
        if (aiCallback)
        {
            BattleExpandedAiCallbackRequest request = new(new BattlePartyActorReference("caster"), 2);
            active = new("caster", "caster", BattleActionPhase.Recovery, BattleTargetRequest.None, BattleAbility.EnemyAbility) { ExpandedAiCallback = request };
            typeof(BattleSession).GetProperty(nameof(BattleSession.ActiveAction))!.SetValue(owner, active);
            Assert.Throws<InvalidDataException>(() => BattleSession.Restore(owner.Capture()));
        }
        Type hostedEventType = typeof(BattleSession).GetNestedType("ExpandedHostedEvent", BindingFlags.NonPublic)!;
        object currentEvent = Activator.CreateInstance(hostedEventType, active, active, aiCallback ? 0x47DDA0u : 0x47DE70u, null, false, header.Source)!;
        FieldInfo hostedEvent = typeof(BattleSession).GetField("expandedHostedEvent", privateInstance)!;
        hostedEvent.SetValue(owner, currentEvent);
        typeof(BattleSession).GetField("expandedPresentationProcess", privateInstance)!.SetValue(owner, process);
        MethodInfo recompute = typeof(BattleSession).GetMethod("DispatchExpandedGunbladeTrigger", privateInstance)!;
        string before = Snapshot(owner);
        Assert.IsType<InvalidDataException>(Assert.Throws<TargetInvocationException>(() => recompute.Invoke(owner, [process, receipt])).InnerException);
        Assert.Equal(before, Snapshot(owner));
        Assert.Same(currentEvent, hostedEvent.GetValue(owner));
        Assert.Same(invocation, ReadHostedInvocation(owner));
        Assert.Same(held, ReadBoundDraw());
        Assert.Same(newer, pending.GetValue(owner));
        Assert.Same(rejectedPackets, process.ActionPackets);
        Assert.Same(originalGraphics, process.Graphics);

        NativeBattleActionPacketsState corrected = NativeBattleActionPacketsState.Create(roster, rejectedPackets.ExportRetained(), aliases);
        (corrected, BattleActionHeaderReference reference) = corrected.Prepare(header);
        (corrected, _) = corrected.AppendContact(placeholder.Packet);
        (corrected, _) = corrected.Publish(1);
        typeof(BattlePresentationProcess).GetField("nativeActionPackets", privateInstance)!.SetValue(process, corrected.WritePlayerRepeatMode(reference, 1));
        BattleCombatant target = Assert.Single(owner.Combatants, actor => actor.Id == "enemy");
        Assert.Equal(5, target.MagicStocks.Single(stock => stock.Id == 1).Count);
        recompute.Invoke(owner, [process, receipt]);
        Assert.Null(process.PendingTrigger);
        Assert.Equal(active, owner.ActiveAction);
        Assert.Same(currentEvent, hostedEvent.GetValue(owner));
        Assert.Null(pending.GetValue(owner));
        Assert.Same(newer ?? held, ReadBoundDraw());
        Assert.Equal(5, target.MagicStocks.Single(stock => stock.Id == 1).Count);

        NativeBattleModelLifecycleServices services = owner.CaptureModelLifecycleServices(roster);
        services.EmitContact(process.ActionPackets.ReadContact(new BattleContactOccurrence(0)));
        MethodInfo acknowledge = typeof(BattleSession).GetMethod("ApplyExpandedHostedFrameReceipts", privateInstance)!;
        acknowledge.Invoke(owner, [services, token]);
        Assert.Null(ReadBoundDraw());
        int expectedQuantity = newerPending ? 2 : 1;
        Assert.Equal(5 - expectedQuantity, target.MagicStocks.Single(stock => stock.Id == 1).Count);
        Assert.Equal(expectedQuantity, Assert.Single(owner.Events, item => item.Kind == "EnemyDrawStock").Amount);
        Assert.Throws<TargetInvocationException>(() => acknowledge.Invoke(owner, [services, token]));
        Assert.Equal(5 - expectedQuantity, target.MagicStocks.Single(stock => stock.Id == 1).Count);
        Assert.Single(owner.Events, item => item.Kind == "EnemyDrawStock");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hosted_card_keeps_the_prepared_result_on_the_invocation_and_restores_its_recovery_mirror(bool failed)
    {
        BattleSession candidate = Create(card: true, failSpecial: failed, secondEnemy: true);
        candidate.QueueAction("caster", "enemy", BattleAbility.NativeCommand, Card);
        ReachCommit(candidate);
        int inventoryBefore = candidate.Capture().NativeCards!.AvailableCount(CardReward);
        (BattleActionPresentation command, NativeBattleActionHeaderPreparation header) = StageHostedInvocation(candidate);

        BattleNativeSpecialContext result = Assert.IsType<BattleNativeSpecialContext>(command.NativeSpecial);
        Assert.Equal(failed, result.Failed);
        Assert.Equal(failed ? 0 : 29, header.Command);
        Assert.Equal(BattleActionPhase.Recovery, candidate.ActiveAction!.Phase);
        Assert.Null(candidate.ActiveAction.NativeSpecial);
        BattleSession restored = BattleSession.Restore(candidate.Capture());
        Assert.Null(restored.ActiveAction!.NativeSpecial);
        Assert.Equal(candidate.Capture().NativeCards!.AvailableCount(CardReward), restored.Capture().NativeCards!.AvailableCount(CardReward));
        if (!failed)
        {
            Assert.Equal(Math.Max(0, inventoryBefore) + 1, restored.Capture().NativeCards!.AvailableCount(CardReward));
        }
    }

    private static (BattleActionPresentation Command, NativeBattleActionHeaderPreparation Header) StageHostedInvocation(BattleSession candidate)
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(BattleSession).GetField("preparingExpandedHostedAction", privateInstance)!.SetValue(candidate, true);
        typeof(BattleSession).GetMethod("CommitExpandedAction", privateInstance)!.Invoke(candidate, [candidate.ActiveAction!]);
        object invocation = ReadHostedInvocation(candidate);
        BattleActionPresentation command = Assert.IsType<BattleActionPresentation>(invocation.GetType().GetProperty("Command")!.GetValue(invocation));
        NativeBattleActionHeaderPreparation header = Assert.IsType<NativeBattleActionHeaderPreparation>(invocation.GetType().GetProperty("Header")!.GetValue(invocation));
        return (command, header);
    }

    private static object ReadHostedInvocation(BattleSession candidate)
    {
        return Assert.Single(((System.Collections.IEnumerable)ReadHostedOperations(candidate, BindingFlags.Instance | BindingFlags.NonPublic)).Cast<object>(), operation => operation.GetType().Name == "ExpandedHostedInvocation");
    }

    private static void AssertActorIdentity(BattleCombatant[] actors, BattleSession live)
    {
        Assert.Equal(actors.Length, live.Combatants.Count);
        for (int index = 0; index < actors.Length; index++)
        {
            Assert.Same(actors[index], live.Combatants[index]);
        }
    }

    private static void ReachCommit(BattleSession battle)
    {
        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchAction");
        Assert.Equal(BattleActionPhase.Windup, battle.ActiveAction?.Phase);
    }

    private static string Snapshot(BattleSession battle) => JsonSerializer.Serialize(battle.Capture());

    private static BattleSession Create(bool card = false, bool miniMog = false, bool potionItem = false, bool gunblade = false, bool failSpecial = false, bool enemyWithMagicStock = false, bool secondEnemy = false, bool groupSpell = false)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Stock(MagicSystemFixture.Create(), 1, 1, 3);
        BattleNativeAction fire = new(2, 1, 1, 1)
        {
            Name = "Fire", MagicId = 1, AttackType = 2, Power = 20, HitCount = 1, TargetFlags = groupSpell ? (byte)0x40 : (byte)0x50, AttackFlags = 1,
            DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0,
            Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[60]], SupplementalRecord = []
        };
        BattleNativeAction potion = fire with { Name = "Potion", Command = 4, KernelSection = 7, MagicId = 50, AttackType = 4, Power = 20, TargetFlags = 0x10, AttackFlags = 2, RawRecord = [.. new byte[24]] };
        BattleNativeAction cardAction = fire with { Name = "Card", Command = 29, ActionId = 10, KernelSection = 10, KernelIndex = 10, MagicId = 1, AttackType = 17, Power = 0, AttackFlags = 3, RawRecord = [1] };
        BattleNativeAction dance = fire with { Name = "MiniMog", Command = 240, ActionId = 6, KernelSection = 9, KernelIndex = 6, MagicId = 96, AttackType = 24, Power = 0, TargetFlags = null, RawRecord = [1] };
        string?[] messages = new string?[119];
        messages[9] = "Converted";
        messages[11] = " 0123456789";
        messages[16] = "card";
        messages[19] = "Drew magic";
        messages[50] = "Card failed";
        messages[53] = "Not enough gil";
        messages[54] = "MiniMog restored GF HP";
        messages[71] = "";
        messages[100] = "Silence";
        NativePocketStationState pocket = new(NativeInputConfiguration.OriginalInitHash, ImmutableArray.Create(new byte[64]).SetItem(0, 0x0D).SetItem(1, 20));
        ImmutableArray<BattleNativeCommandBinding> commands = card ? [new(29, "Card", 0x50, 10)] : miniMog ? [new(38, "MiniMog", 0xA0, 255)] : [];
        BattleCombatantDefinition caster = new() { Id = "caster", Name = "Caster", IsPlayer = true, ModelId = 1, MagicRecordId = 1, MaximumHp = 2000, CurrentHp = 500, Level = 10, Magic = 100, Attack = 40, Speed = 1, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Attack, BattleAbility.Draw, BattleAbility.Item, BattleAbility.Magic, BattleAbility.NativeCommand], NativeCommands = commands, EquipmentIds = miniMog ? [0] : [] };
        if (potionItem)
        {
            caster = WithProjectedItemUser(caster, vitals);
        }
        if (gunblade)
        {
            caster = caster with { ModelId = 0, WeaponId = 0, NativeAttack = fire with { Command = 1, ActionId = 0, AttackType = 1, DamagePresentation = 4 } };
        }
        string[] commandNames = Enumerable.Repeat(string.Empty, 39).ToArray();
        commandNames[6] = "Draw";
        commandNames[9] = "Cast";
        commandNames[38] = "MiniMog";
        BattleCombatantDefinition enemy = new() { Id = "enemy", Name = "Enemy", MaximumHp = 60000, CurrentHp = card ? 1 : 60000, Level = 1, Speed = 1, NativeDrawSlots = [new(1, 0), new(64, 0), new(0, 0), new(0, 0)], NativeSpecial = failSpecial && card ? new(255, 255, [0, 0, 0], 10) : new(CardReward, CardReward, [0, 0, 0], 10) };
        if (enemyWithMagicStock)
        {
            enemy = enemy with
            {
                NativeAi = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []),
                MagicStocks = [new(1, 5)]
            };
        }
        return new(new BattleDefinition
        {
            DrawOncePerSpell = true,
            MagicVitals = vitals,
            NativeKnownMagic = new(NativeInputConfiguration.OriginalInitHash, [0, 0]),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeCommandNames = commandNames,
            NativeCards = NativeCardInventory.CreateNewGame(),
            NativeGil = new(failSpecial && miniMog ? 0u : 10000u, 0),
            NativePocketStation = pocket,
            NativeSavedBattleFlags = 0,
            NativeSavedBattleFlagsKnownMask = 1,
            NativeMessageSpeed = 1,
            NativeGlobalMessages = messages,
            NativeCardNames = Enumerable.Range(0, 110).Select(index => (string?)$"Card {index}").ToArray(),
            GuardianForces = [new(0, 1, 100, miniMog)],
            Items = [new(1, 2)],
            NativeActions = [fire, potion, cardAction, dance],
            ActionDefinitions =
            [
                new(BattleAbility.Magic, 1, "Fire", BattleActionEffect.Native, fire.Power, false) { NativeAction = fire },
                new(BattleAbility.Item, 1, "Potion", BattleActionEffect.Native, potion.Power, true) { NativeAction = potion }
            ],
            Combatants = secondEnemy ? [caster, enemy, enemy with { Id = "other-enemy" }] : [caster, enemy]
        }, BattleAtbMode.TurnBased);
    }

    private static BattleCombatantDefinition WithProjectedItemUser(BattleCombatantDefinition actor, NativeCharacterVitals vitals)
    {
        byte[] character = new byte[36];
        for (int offset = 12; offset < character.Length; offset += 4)
        {
            character[offset + 1] = 1;
            character[offset + 2] = 40;
            character[offset + 3] = 1;
        }
        var spells = Enumerable.Repeat(ImmutableArray.Create(new byte[60]), 57).ToImmutableArray();
        var passives = Enumerable.Repeat(ImmutableArray.Create(new byte[8]), 19).ToImmutableArray();
        BattleNativePlayerStatRules rules = new(1, 10, character.ToImmutableArray(), [.. new byte[12]], spells, passives, [.. new byte[20]], 0, vitals.Definitions) { NativeStatusPassiveFlags = 0 };
        BattleNativeCharacterGrowth growth = new(2000, [.. new byte[6]]);
        IReadOnlyList<NativeMagicStock> stock = vitals.GetMagicInventory(1);
        BattleNativePlayerStatistics projected = rules.Project(stock, growth);
        return actor with
        {
            NativePlayerStatRules = rules,
            NativeGrowth = growth,
            NativeStatusResistances = rules.ProjectStatusResistances(stock).ToArray(),
            MaximumHp = projected.MaximumHp,
            CurrentHp = projected.MaximumHp / 2,
            Attack = projected.Strength,
            Defense = projected.Vitality,
            Magic = projected.Magic,
            Spirit = projected.Spirit,
            Speed = Math.Max(1, projected.Speed),
            Luck = projected.Luck,
            Hit = projected.Hit,
            Evasion = projected.Evasion,
            ElementDefenses = projected.ElementDefenses.ToArray(),
            ElementAttack = projected.ElementAttack,
            ElementAttackPercent = projected.ElementAttackPercent
        };
    }

    private static void SetHostedOperationIndex(BattleSession battle, BindingFlags flags, int index)
    {
        FieldInfo field = typeof(BattleSession).GetField("expandedOperationCursor", flags)!;
        object cursor = field.GetValue(battle)!;
        cursor.GetType().GetProperty("Current")!.SetValue(cursor, index);
        field.SetValue(battle, cursor);
    }

    private static object ReadHostedOperations(BattleSession battle, BindingFlags flags)
    {
        object cursor = typeof(BattleSession).GetField("expandedOperationCursor", flags)!.GetValue(battle)!;
        return cursor.GetType().GetProperty("Operations")!.GetValue(cursor)!;
    }

}
