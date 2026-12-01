using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class ExpandedCompelledActionsTests
{
    [Theory]
    [InlineData(false, BattleAbility.Magic)]
    [InlineData(true, BattleAbility.Attack)]
    public void ConfusionCommandPolicySkipsAutomaticMagicWithoutSpendingStock(bool excluded, BattleAbility expected)
    {
        NativeBattleRandomState.ForecastPhase(8).Draw(out byte commandRoll);
        ImmutableArray<byte> commands = ImmutableArray.Create<byte>(1, 1, 1, 1).SetItem(commandRoll & 3, 2);
        BattleSession battle = CreateHostedCompelledMagic(0x44, 8, commands, excluded ? [new(NativeStatusId.Confuse, CompelledCommandKind.Magic)] : []);
        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchNativeCompelledActors");
        Assert.Equal(expected, Assert.Single(battle.QueuedActions).Ability);
        Assert.Equal(2, Assert.Single(battle.Combatants[0].MagicStocks).Count);
        if (excluded)
        {
            Assert.Null(Assert.Single(battle.QueuedActions).MagicReservationId);
        }
        BattleSession continuation = battle.ForkForContinuation();
        DetachedExpandedAiFixture.AssertSameContinuation(battle, continuation);
    }

    [Theory]
    [InlineData(0x20, 0, 0, "enemy-0")]
    [InlineData(0x20, 0x4000, 0, "ally-0")]
    [InlineData(0, 0x4000, 2, "ally-6")]
    [InlineData(0, 0x4000, 8, "enemy-6")]
    public void ReadyCompelledActorSelectsTheProvedSideAndRestoresItsAction(ushort savedStatus, uint battleStatus, byte phase, string targetId)
    {
        const string caster = "ally-10";
        BattleNativeAction attack = new(1, 0, 4, 0) { Name = "Attack", MagicId = 0, AttackType = 1, Power = 30, HitCount = 1, TargetFlags = 0x50, AttackFlags = 0, DamagePresentation = 4, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = 0, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = [] };
        BattleCombatantDefinition[] party = Enumerable.Range(0, 11).Select(i => Combatant($"ally-{i}") with
        {
            IsPlayer = true,
            ModelId = i,
            NativeAttack = attack,
            NativeCommandSlots = [1, 1, 1, 1],
            NativeStatus0 = i == 10 ? savedStatus : (ushort)0,
            NativeStatus1 = i == 10 ? battleStatus : 0u,
            InitialAtb = i >= 9 ? BattleSession.AtbMaximum : 0
        }).ToArray();
        BattleCombatantDefinition[] enemies = Enumerable.Range(0, 11).Select(i => Combatant($"enemy-{i}")).ToArray();
        BattleDefinition definition = new()
        {
            Combatants = [.. party, .. enemies],
            InitialRandom = NativeBattleRandomState.ForecastPhase(phase),
            NativeFieldBattleRules = 0,
            NativeCommandSequences = ImmutableArray.CreateRange(new byte[39])
        };
        BattleSession battle = new(definition, BattleAtbMode.TurnBased);
        Assert.Equal("ally-9", Assert.Single(battle.ReadyPlayerCommandOrder).Id);
        Assert.Throws<InvalidOperationException>(() => battle.QueueAttack(caster, "enemy-0"));

        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchNativeCompelledActors");
        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchAction");
        BattleActionPresentation action = Assert.IsType<BattleActionPresentation>(battle.ActiveAction);
        Assert.Equal((caster, targetId), (action.ActorId, action.TargetId));
        Assert.Equal(BattleTargetEligibility.CompelledAction, action.TargetRequest.Eligibility);
        Assert.Null(action.TargetRequest.OriginalProjection);

        BattleSession restored = BattleSession.Restore(battle.Capture());
        BattleSession candidate = DetachedExpandedAiFixture.PrepareActiveAction(battle);
        BattleSession restoredCandidate = DetachedExpandedAiFixture.PrepareActiveAction(restored);
        BattleSession.ExpandedHostedInvocation invocation = DetachedExpandedAiFixture.ReadPreparedInvocation(candidate);
        ExpandedBattleContact contact = Assert.Single(invocation.Contacts);
        Assert.Equal(targetId, contact.RecipientId);
        Assert.True(contact.Contact.PresentedAmount > 0);
        Assert.Equal(contact, Assert.Single(DetachedExpandedAiFixture.ReadPreparedInvocation(restoredCandidate).Contacts));
        Assert.Equal(JsonSerializer.Serialize(candidate.Capture()), JsonSerializer.Serialize(restoredCandidate.Capture()));
    }

    [Theory]
    [InlineData(0x44, 8, "enemy-0", false, "enemy-0", "enemy-1")]
    [InlineData(0x44, 8, "enemy-0", true, "enemy-1")]
    [InlineData(0x44, 2, "caster", false, "caster", "ally")]
    [InlineData(0x60, 8, "caster", false, "caster", "ally", "enemy-0", "enemy-1")]
    [InlineData(0x42, 8, "enemy-0", false)]
    [InlineData(0x52, 8, "enemy-0", false)]
    [InlineData(0x62, 2, "enemy-0", false)]
    [InlineData(0x50, 8, "enemy-0", false, "enemy-0")]
    public void CompelledMagicForksAtQueueAndWindupAndCompletesItsHostedCallback(byte flags, byte phase, string anchor, bool losesAnchor, params string[] contacts)
    {
        BattleSession battle = CreateHostedCompelledMagic(flags, phase);
        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchNativeCompelledActors");
        BattleAttackCommand command = Assert.Single(battle.QueuedActions);
        Assert.Equal(BattleTargetEligibility.CompelledAction, command.TargetRequest.Eligibility);
        Assert.Equal(anchor, command.TargetId);

        NativeBattleRandomState queuedRandom = battle.Capture().Random!;
        Assert.Equal(phase + ((flags & 0x30) == 0x10 ? 4 : 3), queuedRandom.Indexes[queuedRandom.Lane]);
        BattleSession copy = battle.ForkForContinuation();
        DetachedExpandedAiFixture.AssertSameRandom(queuedRandom, copy.Capture().Random);
        Assert.Equal(2, Assert.Single(copy.Combatants[0].MagicStocks).Count);
        NativeBattleLogicalHostFixture.StepHosted(battle);
        NativeBattleLogicalHostFixture.StepHosted(copy);
        Assert.Equal(command.TargetId, battle.ActiveAction!.TargetId);
        Assert.Equal(BattleActionPhase.Windup, battle.ActiveAction.Phase);
        DetachedExpandedAiFixture.AssertSameRandom(queuedRandom, battle.Capture().Random);
        DetachedExpandedAiFixture.AssertSameRandom(queuedRandom, copy.Capture().Random);
        if (losesAnchor)
        {
            // The queue anchor can become unavailable while the side still has a recipient.
            battle.Combatants[2].Untargetable = true;
            copy.Combatants[2].Untargetable = true;
        }

        copy = copy.ForkForContinuation();
        DetachedExpandedAiFixture.AssertSameRandom(battle.Capture().Random, copy.Capture().Random);
        if (command.TargetRequest.Selection is BattleTargetSelection.RandomOnSide)
        {
            battle.Capture().Random!.Draw(out byte roll);
            contacts = [$"enemy-{roll % 2}"];
        }
        NativeBattleLogicalHostFixture.StepHosted(battle);
        NativeBattleLogicalHostFixture.StepHosted(copy);
        Assert.Equal(BattleActionPhase.Recovery, copy.ActiveAction!.Phase);
        copy = copy.ForkForContinuation();
        CompleteHostedCompelledMagic(battle);
        CompleteHostedCompelledMagic(copy);
        DetachedExpandedAiFixture.AssertSameContinuation(battle, copy);
        Assert.Equal(contacts, copy.Events.Where(entry => entry.Kind == "EffectContact").Select(entry => entry.TargetId));
        Assert.Equal(1, Assert.Single(copy.Combatants[0].MagicStocks).Count);
    }

    [Fact]
    public void CompelledGroupRejectsCorruptAnchorsSelectionsAndCommandsOnRestore()
    {
        BattleSession battle = CreateHostedCompelledMagic(0x44, 8);
        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchNativeCompelledActors");
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        BattleAttackCommand command = Assert.Single(snapshot.QueuedActions);
        BattleAttackCommand[] corrupt =
        [
            command with { ActorId = "enemy-0" },
            command with { TargetId = "ally" },
            command with { NativeQueuedCommand = 4 },
            command with { ActionId = 2 },
            command with { TargetRequest = Targets(new BattleTargetSelection.None()) },
            command with { TargetRequest = Targets(new BattleTargetSelection.Explicit([new BattleEnemyActorReference("enemy-0")])) },
            command with { TargetRequest = Targets(new BattleTargetSelection.RandomOnSide(BattleSide.Enemies)) },
            command with { TargetRequest = Targets(new BattleTargetSelection.SideGroup(BattleTargetSide.Both)) },
            command with { TargetRequest = Targets(command.TargetRequest.Selection, allowKo: true) },
            command with { TargetRequest = Targets(command.TargetRequest.Selection, replacement: BattleTargetReplacement.UseCurrentBattlePolicy) },
            command with { TargetRequest = command.TargetRequest with { OriginalProjection = NativeBattleTargetRequestAdapter.Decode(1, BattleTargetEligibility.SavedStatus, BattleTargetReplacement.None, samplesOriginalSlots: false).OriginalProjection } }
        ];

        foreach (BattleAttackCommand invalid in corrupt)
        {
            Assert.Throws<InvalidDataException>(() => BattleSession.Restore(snapshot with { QueuedActions = [invalid] }));
        }

        static BattleTargetRequest Targets(BattleTargetSelection selection, bool allowKo = false, BattleTargetReplacement replacement = BattleTargetReplacement.None)
        {
            return new(selection, BattleTargetEligibility.CompelledAction, allowKo, replacement);
        }
    }

    [Fact]
    public void CompelledGroupRejectsAnInstalledRecordWithReservedTargetFlags()
    {
        BattleSession battle = CreateHostedCompelledMagic(0x44, 8);
        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchNativeCompelledActors");
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        BattleAttackCommand command = Assert.Single(snapshot.QueuedActions);
        BattleNativeAction unsupported = command.NativeAction! with { TargetFlags = 0x74 };
        BattleActionDefinition action = Assert.Single(snapshot.Definition.ActionDefinitions) with { NativeAction = unsupported };
        snapshot = snapshot with
        {
            Definition = snapshot.Definition with { NativeActions = [unsupported], ActionDefinitions = [action] },
            QueuedActions = [command with { NativeAction = unsupported }]
        };

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => BattleSession.Restore(snapshot));
        Assert.Equal("Saved compelled command lacks its player action and target selection.", error.Message);
    }

    private static void CompleteHostedCompelledMagic(BattleSession battle)
    {
        for (int frame = 0; frame < 64 && !battle.Events.Any(entry => entry.Kind == "ActionComplete"); frame++)
        {
            NativeBattleLogicalHostFixture.StepHosted(battle);
        }
        Assert.Single(battle.Events, entry => entry.Kind == "ActionComplete");
    }

    private static BattleSession CreateHostedCompelledMagic(byte flags, byte phase, ImmutableArray<byte> commands = default, ImmutableArray<CompelledCommandExclusion> exclusions = default)
    {
        BattleNativeAction spell = new(2, 1, 1, 1) { Name = "Magic", MagicId = 2, AttackType = 2, Power = 22, HitCount = 1, TargetFlags = flags, AttackFlags = 1, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[60]], SupplementalRecord = [] };
        BattleCombatantDefinition caster = Combatant("caster") with
        {
            IsPlayer = true, ModelId = 1, Magic = 20, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Attack, BattleAbility.Magic],
            NativeStatus1 = 0x4000, NativeCommandSlots = commands.IsDefault ? [2, 2, 2, 2] : commands, NativeMagicInventory = BattleCombatant.ExpandMagicStocks([new BattleStock(1, 2)])
        };
        BattleDefinition definition = new()
        {
            Combatants = [caster, Combatant("ally") with { IsPlayer = true, ModelId = 2 }, Combatant("enemy-0") with { ModelId = 3 }, Combatant("enemy-1") with { ModelId = 4 }],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Magic", BattleActionEffect.Native, 22, false) { NativeAction = spell }],
            NativeActions = [spell],
            CompelledCommandExclusions = exclusions.IsDefault ? [] : exclusions,
            InitialRandom = NativeBattleRandomState.ForecastPhase(phase)
        };
        return NativeBattleLogicalHostFixture.CreateHosted(definition);
    }

    [Fact]
    public void BerserkReplacesAQueuedItemAndRefundsItsReservation()
    {
        BattleNativeAction item = new(4, 1, 5, 1) { Name = "Potion", MagicId = 0, AttackType = 3, Power = 20, HitCount = 1, TargetFlags = 0x10, AttackFlags = 2, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[24]], SupplementalRecord = [] };
        BattleDefinition definition = new()
        {
            Combatants = [Combatant("caster") with { IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Attack, BattleAbility.Item] }, Combatant("enemy")],
            ActionDefinitions = [new(BattleAbility.Item, 1, "Potion", BattleActionEffect.Native, 20, true) { NativeAction = item }],
            NativeActions = [item],
            Items = [new(1, 1)]
        };
        BattleSession battle = new(definition, BattleAtbMode.TurnBased);
        battle.QueueAction("caster", "caster", BattleAbility.Item, 1);
        Assert.Empty(battle.Items);
        BattleSnapshot queued = battle.Capture();
        queued.Combatants[0] = queued.Combatants[0] with { NativeStatus = queued.Combatants[0].NativeStatus! with { Saved = 0x20 } };
        battle = BattleSession.Restore(queued);

        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchAction");

        BattleActionPresentation action = Assert.IsType<BattleActionPresentation>(battle.ActiveAction);
        Assert.Equal((BattleAbility.Attack, "enemy"), (action.Ability, action.TargetId));
        Assert.Equal(new BattleStock(1, 1), Assert.Single(battle.Items));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfuseReplacesAQueuedAttackWithMagicAndSilencePreventsTheDebit(bool silenced)
    {
        BattleNativeAction spell = new(2, 1, 1, 1) { Name = "Fire", MagicId = 2, AttackType = 2, Power = 22, HitCount = 1, TargetFlags = 0x50, AttackFlags = 1, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[60]], SupplementalRecord = [] };
        BattleCombatantDefinition caster = Combatant("caster") with
        {
            IsPlayer = true, ModelId = 1, Magic = 20, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Attack, BattleAbility.Magic],
            NativeCommandSlots = [2, 2, 2, 2], NativeMagicInventory = BattleCombatant.ExpandMagicStocks([new BattleStock(1, 2)])
        };
        BattleDefinition definition = new()
        {
            Combatants = [caster, Combatant("enemy")],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Fire", BattleActionEffect.Native, 22, false) { NativeAction = spell }],
            NativeActions = [spell],
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeCommandSequences = ImmutableArray.CreateRange(new byte[39]),
            NativeGlobalMessages = Enumerable.Range(0, 101).Select(index => $"Message{index}").ToArray(),
            NativeMessageSpeed = 1,
            NativeFieldBattleRules = 0,
            InitialRandom = NativeBattleRandomState.ForecastPhase(8)
        };
        BattleSession battle = new(definition, BattleAtbMode.TurnBased);
        battle.QueueAttack("caster", "enemy");
        BattleSnapshot queued = battle.Capture();
        queued.Combatants[0] = queued.Combatants[0] with { NativeStatus = queued.Combatants[0].NativeStatus! with { Saved = silenced ? (ushort)0x10 : (ushort)0, Battle = 0x4000 } };
        battle = BattleSession.Restore(queued);

        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchAction");
        Assert.Equal(BattleAbility.Magic, battle.ActiveAction!.Ability);
        Assert.Equal("enemy", battle.ActiveAction.TargetId);
        BattleSession candidate = DetachedExpandedAiFixture.PrepareActiveAction(battle);
        var operations = DetachedExpandedAiFixture.ReadPreparedOperations(candidate);
        var messages = operations.Select(operation => operation.GetType().GetProperty("Control")?.GetValue(operation)).OfType<BattlePresentationProcess.HostedDispatchControl.Message>();
        Assert.Equal(silenced, messages.Any(control => control.Event.Message == "Message100"));
        var contacts = operations.OfType<BattleSession.ExpandedHostedInvocation>().SelectMany(invocation => invocation.Contacts);
        if (silenced)
        {
            Assert.Empty(contacts);
        }
        else
        {
            ExpandedBattleContact contact = Assert.Single(contacts);
            Assert.Equal("enemy", contact.RecipientId);
            Assert.True(contact.Contact.PresentedAmount > 0);
        }
        Assert.Equal(silenced ? 2 : 1, Assert.Single(candidate.Combatants[0].MagicStocks).Count);
    }

    [Fact]
    public void FailedConfusePreparationKeepsTheQueuedItemItsStockAndRandomCursor()
    {
        BattleNativeAction item = new(4, 1, 7, 1) { Name = "Potion", MagicId = 0, AttackType = 4, Power = 20, HitCount = 1, TargetFlags = 0x10, AttackFlags = 2, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[24]], SupplementalRecord = [] };
        BattleNativeAction unavailable = item with { Command = 2, KernelSection = 1, AttackType = 14, TargetFlags = 0x50 };
        BattleDefinition definition = new()
        {
            Combatants = [Combatant("caster") with { IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Attack, BattleAbility.Item], NativeCommandSlots = [2, 2, 2, 2], MagicStocks = [new(1, 1)] }, Combatant("enemy")],
            ActionDefinitions = [new(BattleAbility.Item, 1, "Potion", BattleActionEffect.Native, 20, true) { NativeAction = item }],
            NativeActions = [item, unavailable],
            NativeFieldBattleRules = 0,
            Items = [new(1, 1)]
        };
        BattleSession battle = new(definition, BattleAtbMode.TurnBased);
        battle.QueueAction("caster", "caster", BattleAbility.Item, 1);
        BattleSnapshot queued = battle.Capture();
        queued.Combatants[0] = queued.Combatants[0] with { NativeStatus = queued.Combatants[0].NativeStatus! with { Battle = 0x4000 } };
        battle = BattleSession.Restore(queued);

        Assert.Throws<NotSupportedException>(() => DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchAction"));

        Assert.Equal(Assert.Single(queued.QueuedActions), Assert.Single(battle.QueuedActions));
        Assert.Equal(queued.NativeItemInventory, battle.Capture().NativeItemInventory);
        Assert.Equal(JsonSerializer.Serialize(queued.Random), JsonSerializer.Serialize(battle.Capture().Random));
        Assert.Equal(1, Assert.Single(battle.Combatants[0].MagicStocks).Count);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ConfuseCountsOnlyAvailableBattleItemsAcrossTheWholeInventory(bool hasPotion, bool hasSavedOrder)
    {
        byte[] record = new byte[24];
        record[21] = 1;
        BattleNativeAction potion = new(4, 1, 7, 1) { Name = "Potion", MagicId = 0, AttackType = 4, Power = 20, HitCount = 1, TargetFlags = 0x50, AttackFlags = 2, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [.. record], SupplementalRecord = [] };
        BattleNativeAction other = potion with { ActionId = 2, KernelIndex = 2 };
        BattleNativeAction ineligible = potion with { ActionId = 32, KernelIndex = 32, RawRecord = [.. new byte[24]] };
        NativeItemStock[] items = new NativeItemStock[NativeEconomy.ItemSlotCount];
        Array.Fill(items, new NativeItemStock(0, 0));
        items[0] = new(33, 5);
        items[2] = new(2, hasSavedOrder ? (byte)2 : (byte)0);
        items[4] = new(32, 1);
        items[6] = new(255, 1);
        items[^1] = new(1, hasPotion ? (byte)2 : (byte)0);
        BattleDefinition definition = new()
        {
            Combatants = [Combatant("caster") with { IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, NativeStatus1 = 0x4000, NativeCommandSlots = [1, 4, 1, 1] }, Combatant("enemy")],
            NativeActions = [potion, other, ineligible],
            NativeItemInventory = items,
            NativeBattleItemOrder = hasSavedOrder ? [3, 0, 1, 2, .. Enumerable.Range(4, 28).Select(rank => (byte)rank)] : default,
            NativeFieldBattleRules = 0,
            NativeCommandSequences = ImmutableArray.CreateRange(new byte[39]),
            InitialRandom = NativeBattleRandomState.ForecastPhase(8)
        };
        BattleSession battle = new(definition, BattleAtbMode.TurnBased);
        BattleSession restored = BattleSession.Restore(battle.Capture());

        MethodInfo dispatch = typeof(BattleSession).GetMethod("DispatchNativeCompelledActors", BindingFlags.Instance | BindingFlags.NonPublic)!;
        dispatch.Invoke(battle, null);
        dispatch.Invoke(restored, null);

        BattleAttackCommand action = Assert.Single(battle.QueuedActions);
        Assert.Equal(hasPotion ? BattleAbility.Item : BattleAbility.Attack, action.Ability);
        Assert.Equal(hasPotion ? 1 : 0, action.ActionId);
        BattleSnapshot result = battle.Capture();
        Assert.Equal(new NativeItemStock(33, 5), result.NativeItemInventory![0]);
        Assert.Equal(items[2], result.NativeItemInventory[2]);
        Assert.Equal(items[4], result.NativeItemInventory[4]);
        Assert.Equal(items[6], result.NativeItemInventory[6]);
        Assert.Equal(new NativeItemStock(1, hasPotion ? (byte)1 : (byte)0), result.NativeItemInventory[^1]);
        Assert.Equal(JsonSerializer.Serialize(result), JsonSerializer.Serialize(restored.Capture()));
    }

    private static BattleCombatantDefinition Combatant(string id)
    {
        return new() { Id = id, Name = id, CurrentHp = 500, MaximumHp = 500, Speed = 1, Attack = 40, Level = 10, Abilities = [BattleAbility.Attack] };
    }
}
