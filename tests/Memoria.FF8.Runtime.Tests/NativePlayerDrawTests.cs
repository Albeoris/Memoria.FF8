using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativePlayerDrawTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(12, false)]
    [InlineData(98, false)]
    [InlineData(99, false)]
    [InlineData(100, false)]
    [InlineData(0, true)]
    [InlineData(12, true)]
    [InlineData(98, true)]
    [InlineData(99, true)]
    [InlineData(100, true)]
    public void StockMessageIncludesFinalPoolAndPreservesResourceTextAfterRestore(int initialStock, bool localized)
    {
        BattleSession battle = Create(initialStock, localized);
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        BattleSnapshot prepared = battle.Capture();
        BattleNativeDrawContext draw = prepared.ActiveAction!.NativeDraw!;
        int total = Math.Min(100, initialStock + draw.Quantity);
        Assert.Equal(total - initialStock, draw.Added);
        BattleSession restored = battle.ForkForContinuation();

        Complete(battle);
        Complete(restored);

        string expected = localized ? $"Выкачали {draw.Added} ({total}/100) Fire{(draw.Added == 1 ? "." : "!")}" : $"Caster stocks {draw.Added} ({total}/100) Fire.";
        Assert.Equal(total, Assert.Single(battle.Combatants[0].MagicStocks).Count);
        Assert.Equal(expected, Assert.Single(battle.Events, entry => entry.Kind == "Draw").Message);
        Assert.Equal(expected, Assert.Single(restored.Events, entry => entry.Kind == "Draw").Message);
        if (localized)
        {
            Assert.Equal(expected, Assert.Single(battle.Events, entry => entry.Kind == "NativeText").Message);
            Assert.Equal(expected, Assert.Single(restored.Events, entry => entry.Kind == "NativeText").Message);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Draw_publishes_exactly_one_header_after_reusing_a_multicast_slot(bool cast, bool failed)
    {
        BattleDefinition definition = Create().Capture().Definition;
        BattleActionDefinition spell = definition.ActionDefinitions[0];
        BattleNativeAction native = new(2, 1, 1, 1)
        {
            Name = "Fire",
            MagicId = 2,
            AttackType = 2,
            Power = 20,
            HitCount = 1,
            TargetFlags = 0x50,
            AttackFlags = 1,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = null,
            StatusAttack = 0,
            Hit = null,
            Critical = null,
            PowerModifier = null,
            LevelModifier = null,
            Statuses0 = 0,
            Statuses1 = 0,
            RawRecord = [],
            SupplementalRecord = []
        };
        definition.ActionDefinitions[0] = spell with { NativeAction = native };
        definition.Combatants[3] = definition.Combatants[3] with { NativeDrawSlots = [new(1, failed ? byte.MaxValue : (byte)0), new(0, 0), new(0, 0), new(0, 0)] };
        BattleSession initial = CreateHosted(definition with { NativeActions = [native, .. definition.NativeActions.Skip(1)] });
        BattleSnapshot before = initial.CaptureForContinuation();
        NativeBattleActionPacketsState packets = before.ReadFixturePresentation().NativeActionPackets!;
        (packets, BattleActionHeaderReference retained) = packets.Prepare(new(packets.ModelAliases.DecodeLiteral(0), 2, 11, -1, 1, 2, null));
        (packets, _) = packets.Publish(0);
        packets = packets.WritePlayerRepeatMode(retained, 3).ResetCounts();
        Assert.Equal((byte)2, packets.ExportRetained().Headers[0].ReadOriginalByte(17));
        BattleSession battle = RestoreHosted(before.WithFixturePresentation(facts => facts with { NativeActionPackets = packets }));

        battle.QueueAction("party", "source", BattleAbility.Draw, 1, cast, drawCastTargetId: cast ? "source2" : null);
        StepDraw(battle);

        BattleActionPresentation active = Assert.IsType<BattleActionPresentation>(battle.ActiveAction);
        Assert.Equal(failed, active.NativeDraw!.Failed);
        BattleActionHeaderReference reference = Assert.IsType<BattleActionHeaderReference>(battle.Presentation!.NativeActionPackets.ActiveHeader);
        Assert.Equal(retained, reference);
        packets = battle.Presentation!.NativeActionPackets;
        Assert.Equal(1, packets.ActionCount);
        NativeBattleActionGraphicsState graphics = NativeBattleActionGraphics.Normalize(packets, reference);
        NativeBattleActionHeaderSlot header = packets.ReadHeader(reference);
        Assert.Equal((byte)0, header.ReadRepeatModeMinusOne());
        if (failed)
        {
            Assert.Equal((byte)0, header.Command);
            Assert.Equal((ushort)9, header.Action);
            Assert.Equal((ushort)0, header.Effect);
            Assert.Empty(packets.ReadHeaderContacts(reference));
            Assert.Empty(graphics.TargetActors.Resolve(packets.ModelAliases).Enumerate());
        }
        else
        {
            Assert.Equal((byte)6, header.Command);
            Assert.Equal((ushort)1, header.Action);
            Assert.Equal(cast ? (ushort)2 : (ushort)15, header.Effect);
            BattleModelOwner target = new BattleEnemyActorModel(new(cast ? "source2" : "source"));
            NativeBattleContactHalf contact = Assert.Single(packets.ReadHeaderContacts(reference)).Primary;
            Assert.Equal(target, contact.Recipient);
            Assert.Equal(target, Assert.Single(graphics.TargetActors.Resolve(packets.ModelAliases).Enumerate()));
            if (!cast)
            {
                Assert.Equal((ushort)0, contact.Amount6);
            }
        }

        Assert.Equal(2 + (cast || failed ? 0 : active.NativeDraw.Added), Assert.Single(battle.Combatants[0].MagicStocks).Count);
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        Assert.Single(restored.Events, entry => entry.Kind == "Draw");
        Assert.Single(restored.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == "party");
    }

    [Fact]
    public void StockIsPreparedOnceBeforeWindupAndPreservesPhysicalStockSlots()
    {
        BattleSession battle = Create();
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        Assert.Equal(2, battle.Combatants[0].NativeMagicSlots[7].Count);
        StepDraw(battle);
        BattleSnapshot prepared = battle.Capture();
        BattleNativeDrawContext draw = Assert.IsType<BattleNativeDrawContext>(prepared.ActiveAction!.NativeDraw);
        Assert.InRange(draw.Quantity, (byte)1, (byte)9);
        Assert.Equal(2 + draw.Added, battle.Combatants[0].NativeMagicSlots[7].Count);
        Assert.Equal(0, battle.Combatants[0].NativeMagicSlots[0].SpellId);
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal(2 + draw.Added, battle.Combatants[0].NativeMagicSlots[7].Count);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void DrawCastHealingUsesSeparateAllyAndDoesNotChangeCasterStock()
    {
        BattleSession battle = Create();
        battle.QueueAction("party", "source", BattleAbility.Draw, 2, true, drawCastTargetId: "ally");
        StepDraw(battle);
        BattleSession restored = battle.ForkForContinuation();
        Complete(restored);
        Assert.True(restored.Combatants.Single(actor => actor.Id == "ally").CurrentHp > 10);
        Assert.Equal(500, restored.Combatants.Single(actor => actor.Id == "source").CurrentHp);
        Assert.Equal(2, Assert.Single(restored.Combatants[0].MagicStocks).Count);
    }

    [Fact]
    public void DrawCastCanReviveADifferentAlly()
    {
        BattleSession battle = Create();
        battle.QueueAction("party", "source", BattleAbility.Draw, 3, true, drawCastTargetId: "fallen");
        Complete(battle);
        Assert.Equal(12, battle.Combatants.Single(actor => actor.Id == "fallen").CurrentHp);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void QueuedDrawUsesTheBestLivingDonorWhenTheOriginalDies(bool cast, bool diesDuringWindup)
    {
        BattleDefinition definition = Create().Capture().Definition;
        BattleCombatantDefinition weakSource = definition.Combatants[4] with { NativeDrawSlots = [new(2, 23), new(0, 0), new(0, 0), new(0, 0)] };
        BattleCombatantDefinition bestSource = weakSource with { Id = "source3", NativeDrawSlots = [new(2, 16), new(0, 0), new(0, 0), new(0, 0)] };
        BattleSession battle = CreateHosted(definition with { Combatants = [.. definition.Combatants.Take(4), weakSource, bestSource] });
        BattleSession control = battle.ForkForContinuation();
        string? recipient = cast ? "ally" : null;
        byte[] randomBefore = battle.Capture().Random!.Indexes.ToArray();
        battle.QueueAction("party", "source", BattleAbility.Draw, 2, cast, drawCastTargetId: recipient);
        control.QueueAction("party", "source3", BattleAbility.Draw, 2, cast, drawCastTargetId: recipient);

        foreach (BattleSession session in new[] { battle, control })
        {
            if (diesDuringWindup)
            {
                StepHosted(session);
                Assert.Equal(BattleActionPhase.Windup, session.ActiveAction!.Phase);
                Assert.Null(session.ActiveAction.NativeDraw);
            }
            BattleCombatant source = session.Combatants.Single(actor => actor.Id == "source");
            source.CurrentHp = 0;
            source.NativeStatus0 |= 1;
            Assert.Equal(randomBefore, session.Capture().Random!.Indexes.ToArray());
            Assert.False(session.KnownMagic!.Contains(2));
            Assert.DoesNotContain(session.Combatants[0].MagicStocks, stock => stock.Id == 2);
            Assert.All(session.Combatants.Where(actor => !actor.IsPlayer), actor => Assert.Empty(actor.DrawnMagicIds));
        }

        BattleSession restored = battle.ForkForContinuation();
        foreach (BattleSession session in new[] { battle, control, restored })
        {
            StepDraw(session);
            Assert.True(session.ActiveAction is not null, string.Join(" | ", session.Events.Select(entry => $"{entry.Kind}, {entry.ActorId}, {entry.TargetId}, {entry.Message}")));
            BattleActionPresentation active = Assert.IsType<BattleActionPresentation>(session.ActiveAction);
            Assert.Equal("source3", active.TargetId);
            Assert.Equal(recipient, active.DrawCastTargetId);
            BattleNativeDrawContext draw = Assert.IsType<BattleNativeDrawContext>(active.NativeDraw);
            Assert.False(draw.Failed);
            NativeBattleActionPacketsState packets = session.Presentation!.NativeActionPackets;
            BattleActionHeaderReference header = Assert.IsType<BattleActionHeaderReference>(packets.ActiveHeader);
            BattleModelOwner target = cast ? new BattlePartyActorModel(new("ally")) : new BattleEnemyActorModel(new("source3"));
            Assert.Equal(target, Assert.Single(packets.ReadHeaderContacts(header)).Primary.Recipient);
            Assert.Equal(new byte[] { 2 }, session.Combatants.Single(actor => actor.Id == "source3").DrawnMagicIds);
            Assert.All(session.Combatants.Where(actor => actor.Id is "source" or "source2"), actor => Assert.Empty(actor.DrawnMagicIds));
            Assert.Equal(cast ? 0 : draw.Quantity, session.Combatants[0].MagicStocks.FirstOrDefault(stock => stock.Id == 2)?.Count ?? 0);
            Assert.True(session.KnownMagic!.Contains(2));
            Complete(session);
            Assert.Equal("source3", Assert.Single(session.Events, entry => entry.Kind == "Draw").TargetId);
            Assert.Equal(cast, session.Combatants[1].CurrentHp > 10);
            Assert.Equal(500, session.Combatants.Single(actor => actor.Id == "source3").CurrentHp);
        }
        Assert.Equal(control.Capture().Random!.Indexes.ToArray(), battle.Capture().Random!.Indexes.ToArray());
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void QueuedDrawKeepsTheTargetlessFallbackWhenNoLivingDonorHasTheSpell(bool cast, bool diesDuringWindup)
    {
        BattleSession battle = Create();
        battle.QueueAction("party", "source", BattleAbility.Draw, 2, cast, drawCastTargetId: cast ? "ally" : null);
        if (diesDuringWindup)
        {
            StepHosted(battle);
            Assert.Equal(BattleActionPhase.Windup, battle.ActiveAction!.Phase);
        }
        BattleCombatant source = battle.Combatants.Single(actor => actor.Id == "source");
        source.CurrentHp = 0;
        source.NativeStatus0 |= 1;
        byte[] randomBefore = battle.Capture().Random!.Indexes.ToArray();

        StepDraw(battle);

        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        Assert.False(battle.Combatants[0].IsBusy);
        Assert.DoesNotContain(battle.Events, entry => entry.Kind == "Draw");
        Assert.Equal(randomBefore, battle.Capture().Random!.Indexes.ToArray());
        Assert.False(battle.KnownMagic!.Contains(2));
        Assert.DoesNotContain(battle.Combatants[0].MagicStocks, stock => stock.Id == 2);
        Assert.Equal(10, battle.Combatants[1].CurrentHp);
    }

    [Fact]
    public void GuardianForceDrawPreservesSavedHpAndRefreshesBothSourcesOnAdmission()
    {
        BattleSession battle = Create();
        NativeBattleRandomState random = battle.Capture().Random!;
        battle.QueueAction("party", "source", BattleAbility.Draw, 65);
        Assert.Contains(1, battle.Combatants.Single(actor => actor.Id == "source").DrawGuardianForces);
        Assert.Contains(1, battle.Combatants.Single(actor => actor.Id == "source2").DrawGuardianForces);
        StepDraw(battle);
        Assert.True(Assert.Single(battle.GuardianForces).Acquired);
        Assert.Equal((ushort)1000, Assert.Single(battle.GuardianForces).HitPoints);
        Assert.Empty(battle.Combatants.Single(actor => actor.Id == "source").DrawGuardianForces);
        Assert.Empty(battle.Combatants.Single(actor => actor.Id == "source2").DrawGuardianForces);
        Assert.Equal(random.Indexes.ToArray(), battle.Capture().Random!.Indexes.ToArray());
        BattleSession restored = battle.ForkForContinuation();
        Complete(restored);
        Assert.Empty(restored.Combatants.Single(actor => actor.Id == "source").DrawGuardianForces);
        Assert.Empty(restored.Combatants.Single(actor => actor.Id == "source2").DrawGuardianForces);
        Assert.Equal(new byte[] { 1 }, restored.NativeScriptState.AcquiredGuardianForces);
        Assert.Equal((ushort)1000, Assert.Single(restored.GuardianForces).HitPoints);
        Assert.Equal((byte)6, restored.Capture().Combatants.Single(actor => actor.Id == "source").NativeParticipant!.LastAction!.Command);
        Assert.Equal((byte)65, restored.Capture().Combatants.Single(actor => actor.Id == "source").NativeParticipant!.LastAction!.ActionId);
    }

    [Fact]
    public void DrawCastValidationIsAtomicAndRequiresExplicitRecipient()
    {
        BattleSession battle = Create();
        string before = JsonSerializer.Serialize(battle.Capture());
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction("party", "source", BattleAbility.Draw, 2, true));
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction("party", "source", BattleAbility.Draw, 2, true, drawCastTargetId: "fallen"));
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction("party", "source", BattleAbility.Draw, 65, true, drawCastTargetId: "party"));
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
        battle.QueueAction("party", "source", BattleAbility.Draw, 2, true, drawCastTargetId: "source");
        BattleAttackCommand command = Assert.Single(battle.QueuedActions);
        Assert.Equal("source", command.TargetId);
        Assert.Equal("source", command.DrawCastTargetId);
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal("source", Assert.Single(restored.QueuedActions).DrawCastTargetId);
    }

    [Fact]
    public void RestoreRejectsMissingPhysicalSourceSlotsAndMissingPreparedResult()
    {
        BattleSession battle = Create();
        BattleSnapshot original = battle.Capture();
        BattleCombatantSnapshot[] actors = original.Combatants.ToArray();
        actors[0] = actors[0] with { NativeDrawSlots = null };
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(original with { Combatants = actors }));
        foreach (byte[]? invalid in new byte[]?[] { [0], [64], [65], [1, 1], null })
        {
            actors = original.Combatants.ToArray();
            actors[3] = actors[3] with { DrawnMagicIds = invalid! };
            Assert.Throws<InvalidDataException>(() => BattleSession.Restore(original with { Combatants = actors }));
        }
        battle.QueueAction("party", "source", BattleAbility.Draw, 65);
        StepDraw(battle);
        BattleSnapshot prepared = battle.Capture();
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(prepared with { ActiveAction = prepared.ActiveAction! with { NativeDraw = null } }));
    }

    [Fact]
    public void ImmediateCounterSeesTheGuardianForceSourceAndQueuedCounterObservesItsCompletionRefresh()
    {
        BattleDefinition definition = Create().Capture().Definition;
        BattleCombatantDefinition[] actors = definition.Combatants.ToArray();
        byte[] immediate = [2, 17, 0, 0, 0, 0, 3, 0, 15, 97, 1, 0];
        byte[] pending = [15, 99, 1, 2, 17, 0, 0, 0, 0, 3, 0, 15, 98, 1, 0];
        actors[3] = actors[3] with { NativeCombatantFlags = 0x10, NativeAi = new([[0], [0], pending, [0], immediate], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []) };
        BattleSession battle = CreateHosted(definition with { Combatants = actors });
        battle.QueueAction("party", "source", BattleAbility.Draw, 65);
        Complete(battle);
        for (int callback = 0; callback < 100 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); callback++)
        {
            StepDraw(battle);
        }
        Assert.Equal(1u, battle.Capture().NativeAiVariables![1]);
        //47DE70 queues callback2 through484720, then48B8B0/48C7A0 clears acquired GF entries before that callback executes.
        Assert.Equal(0u, battle.Capture().NativeAiVariables![2]);
        Assert.Equal(1u, battle.Capture().NativeAiVariables![3]);
        Assert.Empty(battle.Combatants[3].DrawGuardianForces);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SuccessfulStockAndCastConsumeTheSameSpellForEveryCaster(bool castFirst)
    {
        BattleSession battle = CreateWithSecondCaster();
        battle.QueueAction("party", "source", BattleAbility.Draw, 2, castFirst, drawCastTargetId: castFirst ? "ally" : null);
        StepDraw(battle);
        BattleCombatant source = battle.Combatants.Single(actor => actor.Id == "source");
        Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
        Assert.Equal(new byte[] { 2 }, source.DrawnMagicIds);
        Assert.DoesNotContain(source.NativeDrawSlots, slot => slot.Id == 2);
        Complete(battle);

        string before = JsonSerializer.Serialize(battle.Capture());
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction("ally", "source", BattleAbility.Draw, 2, !castFirst, drawCastTargetId: castFirst ? null : "party"));
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Fact]
    public void ConsumedSpellLeavesOtherSpellsAndOtherMonstersIndependent()
    {
        BattleSession original = CreateWithSecondCaster();
        BattleDefinition definition = original.Capture().Definition;
        BattleCombatantDefinition[] actors = definition.Combatants.ToArray();
        actors[4] = actors[4] with { NativeDrawSlots = [new(1, 0), new(2, 0), new(0, 0), new(0, 0)] };
        BattleSession battle = CreateHosted(definition with { Combatants = actors });
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        BattleCombatant source = battle.Combatants.Single(actor => actor.Id == "source");
        BattleCombatant other = battle.Combatants.Single(actor => actor.Id == "source2");
        Assert.Contains(source.NativeDrawSlots, slot => slot.Id == 2);
        Assert.Contains(other.NativeDrawSlots, slot => slot.Id == 1);
        Assert.Empty(other.DrawnMagicIds);
        Complete(battle);
        battle.Combatants[0].Atb = BattleSession.AtbMaximum;
        battle.QueueAction("party", "source", BattleAbility.Draw, 2);
        StepDraw(battle);
        Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
        Assert.Equal(new byte[] { 1, 2 }, source.DrawnMagicIds);
        Complete(battle);
        battle.QueueAction("ally", "source2", BattleAbility.Draw, 1);
        StepDraw(battle);
        Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
        Assert.Equal(new byte[] { 1 }, other.DrawnMagicIds);
    }

    [Fact]
    public void SuccessfulDrawConsumesEveryPhysicalEntryForThatSpell()
    {
        BattleSession battle = Create();
        BattleCombatant source = battle.Combatants.Single(actor => actor.Id == "source");
        source.RestoreDrawSlots([new(1, 0), new(1, 9), new(2, 3), new(65, 4)]);
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        Assert.Equal(new byte[] { 1 }, source.DrawnMagicIds);
        Assert.Equal(new byte[] { 0, 0, 2, 65 }, source.NativeDrawSlots.Select(slot => slot.Id));
        Assert.Equal(new byte[] { 0, 9, 3, 4 }, source.NativeDrawSlots.Select(slot => slot.Resistance));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ZeroQuantityLeavesSpellAvailableForAnotherAttempt(bool cast)
    {
        BattleSession battle = CreateWithSecondCaster();
        BattleCombatant source = battle.Combatants.Single(actor => actor.Id == "source");
        source.RestoreDrawSlots([new(2, 255), new(0, 0), new(0, 0), new(0, 0)]);
        battle.QueueAction("party", "source", BattleAbility.Draw, 2, cast, drawCastTargetId: cast ? "ally" : null);
        StepDraw(battle);
        Assert.True(battle.ActiveAction!.NativeDraw!.Failed);
        Assert.Equal(0, battle.ActiveAction.NativeDraw.Quantity);
        Assert.Empty(source.DrawnMagicIds);
        Assert.Equal(2, source.NativeDrawSlots[0].Id);
        battle = battle.ForkForContinuation();
        Complete(battle);
        source = battle.Combatants.Single(actor => actor.Id == "source");
        Assert.Empty(source.DrawnMagicIds);
        Assert.Contains(source.NativeDrawSlots, slot => slot.Id == 2);
        source.RestoreDrawSlots([new(2, 0), new(0, 0), new(0, 0), new(0, 0)]);
        battle.QueueAction("ally", "source", BattleAbility.Draw, 2, cast, drawCastTargetId: cast ? "party" : null);
        StepDraw(battle);
        Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
        Assert.Equal(new byte[] { 2 }, source.DrawnMagicIds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StockWithoutInventoryCapacityLeavesSpellAvailableAfterRestore(bool fullInventory)
    {
        BattleDefinition definition = CreateWithSecondCaster().Capture().Definition;
        BattleCombatantDefinition[] actors = definition.Combatants.ToArray();
        NativeMagicStock[] stocks = fullInventory ? Enumerable.Range(2, 32).Select(id => new NativeMagicStock((byte)id, 1)).ToArray() : Enumerable.Repeat(new NativeMagicStock(0, 0), 32).ToArray();
        if (!fullInventory)
        {
            stocks[7] = new(1, 100);
        }
        actors[0] = actors[0] with { NativeMagicInventory = stocks };
        BattleSession battle = CreateHosted(definition with { Combatants = actors });
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        Assert.True(battle.ActiveAction!.NativeDraw!.Quantity > 0);
        Assert.Equal(0, battle.ActiveAction.NativeDraw.Added);
        Assert.Equal(stocks, battle.Combatants[0].NativeMagicSlots);
        BattleCombatant source = battle.Combatants.Single(actor => actor.Id == "source");
        Assert.Empty(source.DrawnMagicIds);
        Assert.Contains(source.NativeDrawSlots, slot => slot.Id == 1);

        BattleSession restored = battle.ForkForContinuation();
        Complete(restored);
        source = restored.Combatants.Single(actor => actor.Id == "source");
        Assert.Empty(source.DrawnMagicIds);
        Assert.Contains(source.NativeDrawSlots, slot => slot.Id == 1);
        restored.QueueAction("ally", "source", BattleAbility.Draw, 1);
        StepDraw(restored);
        Assert.True(restored.ActiveAction!.NativeDraw!.Added > 0);
        Assert.Equal(new byte[] { 1 }, source.DrawnMagicIds);
        Assert.DoesNotContain(source.NativeDrawSlots, slot => slot.Id == 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QueuedContendersCannotStockOrCastTheSameSpellTwice(bool cast)
    {
        BattleSession battle = CreateWithSecondCaster();
        battle.QueueAction("party", "source", BattleAbility.Draw, 2, cast, drawCastTargetId: cast ? "ally" : null);
        battle.QueueAction("ally", "source", BattleAbility.Draw, 2, cast, drawCastTargetId: cast ? "party" : null);
        StepDraw(battle);
        Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
        for (int frame = 0; frame < 60 && battle.ActiveAction?.ActorId != "ally"; frame++)
        {
            StepDraw(battle);
        }
        Assert.Equal("ally", battle.ActiveAction!.ActorId);
        Assert.True(battle.ActiveAction.NativeDraw!.Failed);
        Assert.Equal(0, battle.ActiveAction.NativeDraw.Quantity);
        Complete(battle);
        if (cast)
        {
            Assert.Equal(100, battle.Combatants[0].CurrentHp);
        }
        else
        {
            Assert.DoesNotContain(battle.Combatants[1].MagicStocks, stock => stock.Id == 2);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThreeReadyCastersDrawingLifeFromTwoEnemiesRetainQueuedSelectionAfterDepletion(bool oncePerSpell)
    {
        BattleDefinition definition = CreateWithSecondCaster().Capture().Definition;
        BattleCombatantDefinition[] actors = definition.Combatants.ToArray();
        actors[2] = actors[2] with { CurrentHp = 100, NativeStatus0 = 0, Magic = 100, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Draw] };
        actors[4] = actors[4] with { NativeDrawSlots = [new(3, 0), new(0, 0), new(0, 0), new(0, 0)] };
        BattleSession battle = CreateHosted(definition with { Combatants = actors, DrawOncePerSpell = oncePerSpell });
        battle.QueueAction("party", "source", BattleAbility.Draw, 3);
        battle.QueueAction("ally", "source", BattleAbility.Draw, 3);
        battle.QueueAction("fallen", "source2", BattleAbility.Draw, 3);
        StepDraw(battle);
        Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
        Assert.Equal(!oncePerSpell, battle.Combatants.Single(actor => actor.Id == "source").NativeDrawSlots.Any(slot => slot.Id == 3));
        Assert.Equal(3, battle.QueuedActions.Single(command => command.ActorId == "ally").ActionId);
        BattleSession restored = battle.ForkForContinuation();
        foreach (BattleSession current in new[] { battle, restored })
        {
            Dictionary<string, BattleNativeDrawContext> results = new();
            for (int frame = 0; frame < 120; frame++)
            {
                if (current.ActiveAction is { NativeDraw: { } result } action)
                {
                    results[action.ActorId] = result;
                }
                if (current.ActiveAction is null && current.QueuedActions.Count == 0)
                {
                    break;
                }
                StepDraw(current);
            }
            Assert.Equal(3, results.Count);
            Assert.False(results["party"].Failed);
            Assert.Equal(oncePerSpell, results["ally"].Failed);
            Assert.False(results["fallen"].Failed);
            Assert.Equal(oncePerSpell ? 2 : 3, current.Combatants.Where(actor => actor.IsPlayer).Count(actor => actor.MagicStocks.Any(stock => stock.Id == 3 && stock.Count > 0)));
            Assert.Equal(3, current.Events.Count(entry => entry.Kind == "Draw"));
        }
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawDepletionSurvivesPrivateForkAndNativeTableRefresh(bool active)
    {
        BattleDefinition definition = CreateWithSecondCaster().Capture().Definition;
        BattleCombatantDefinition[] actors = definition.Combatants.ToArray();
        NativeBattleEnemyLevel level = new(500, 10, 10, 10, 10, 1, new int[8], [], [], 0);
        NativeBattleDrawSlot[] table = [new(1, 0), new(2, 0), new(3, 0), new(65, 0)];
        actors[3] = actors[3] with
        {
            NativeTemplate = new(5, Enumerable.Repeat(level, 101).ToArray()) { NativeDrawTables = [table, table, table] },
            NativeAi = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, [])
        };
        BattleSession battle = CreateHosted(definition with { Combatants = actors });
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        if (!active)
        {
            Complete(battle);
        }
        BattleSession restored = battle.ForkForContinuation();
        Complete(restored);
        BattleCombatant source = restored.Combatants.Single(actor => actor.Id == "source");
        Assert.Equal(new byte[] { 1 }, source.DrawnMagicIds);
        Assert.DoesNotContain(source.NativeDrawSlots, slot => slot.Id == 1);
        Assert.Contains(source.NativeDrawSlots, slot => slot.Id == 2);
        string before = JsonSerializer.Serialize(restored.Capture());
        Assert.Throws<InvalidOperationException>(() => restored.QueueAction("ally", "source", BattleAbility.Draw, 1));
        Assert.Equal(before, JsonSerializer.Serialize(restored.Capture()));
        BattleSession freshBattle = CreateHosted(definition with { Combatants = actors });
        Assert.Empty(freshBattle.Combatants.Single(actor => actor.Id == "source").DrawnMagicIds);
        freshBattle.QueueAction("party", "source", BattleAbility.Draw, 1);
    }

    [Fact]
    public void Checkpoint_without_tracked_depletion_preserves_source_slots_without_inferring_prior_draws()
    {
        BattleSession battle = Create();
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        Complete(battle);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        BattleSession restored = RestoreHosted(snapshot with { Combatants = snapshot.Combatants.Select(actor => actor with { DrawnMagicIds = [] }).ToArray() });
        BattleCombatant source = restored.Combatants.Single(actor => actor.Id == "source");
        Assert.Empty(source.DrawnMagicIds);
        Assert.DoesNotContain(source.NativeDrawSlots, slot => slot.Id == 1);
        source.RestoreDrawSlots([new(1, 0), new(2, 0), new(3, 0), new(65, 0)]);
        restored.Combatants[0].Atb = BattleSession.AtbMaximum;
        restored.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(restored);
        Assert.False(restored.ActiveAction!.NativeDraw!.Failed);
        Assert.Equal(new byte[] { 1 }, source.DrawnMagicIds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DefaultRuleAllowsRepeatedDrawByDifferentCastersAfterRestore(bool cast)
    {
        BattleDefinition definition = CreateWithSecondCaster().Capture().Definition with { DrawOncePerSpell = false };
        BattleSession battle = CreateHosted(definition);
        battle.QueueAction("party", "source", BattleAbility.Draw, 2, cast, drawCastTargetId: cast ? "ally" : null);
        battle.QueueAction("ally", "source", BattleAbility.Draw, 2, cast, drawCastTargetId: cast ? "party" : null);
        StepDraw(battle);
        Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
        BattleSession restored = battle.ForkForContinuation();
        Assert.False(restored.Capture().Definition.DrawOncePerSpell);
        bool secondSucceeded = false;
        for (int frame = 0; frame < 80; frame++)
        {
            StepDraw(restored);
            if (restored.ActiveAction is { ActorId: "ally", NativeDraw: { Failed: false } })
            {
                secondSucceeded = true;
                break;
            }
        }
        Assert.True(secondSucceeded);
        BattleCombatant source = restored.Combatants.Single(actor => actor.Id == "source");
        Assert.Empty(source.DrawnMagicIds);
        Assert.Contains(source.NativeDrawSlots, slot => slot.Id == 2);
    }

    [Fact]
    public void OlderBattleWithoutDrawRuleDefaultsToOffAndAllowsRepeatedDraw()
    {
        Assert.False(new BattleDefinition().DrawOncePerSpell);
        BattleSession battle = Create();
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        BattleSession restored = RestoreHosted(snapshot with { Definition = snapshot.Definition with { DrawOncePerSpell = new BattleDefinition().DrawOncePerSpell } });
        Assert.False(restored.Capture().Definition.DrawOncePerSpell);
        restored.QueueAction("party", "source", BattleAbility.Draw, 1);
        Complete(restored);
        Assert.Empty(restored.Combatants.Single(actor => actor.Id == "source").DrawnMagicIds);
        restored.Combatants[0].Atb = BattleSession.AtbMaximum;
        restored.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(restored);
        Assert.False(restored.ActiveAction!.NativeDraw!.Failed);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 100)]
    [InlineData(98, 5)]
    [InlineData(100, 100)]
    public void SuccessfulDrawAddsConfiguredBonusOnceAndClampsStockAfterRestore(int stock, int bonus)
    {
        BattleSession baseline = Create(stock);
        BattleDefinition definition = baseline.Capture().Definition;
        BattleSession battle = CreateHosted(definition with { Tuning = new() { DrawBonus = bonus } });
        baseline.QueueAction("party", "source", BattleAbility.Draw, 1);
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(baseline);
        StepDraw(battle);
        int expected = Math.Min(100, baseline.ActiveAction!.NativeDraw!.Quantity + bonus);
        Assert.Equal(expected, battle.ActiveAction!.NativeDraw!.Quantity);
        Assert.Equal(Math.Min(100 - stock, expected), battle.ActiveAction.NativeDraw.Added);
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal(Math.Min(100, stock + expected), Assert.Single(restored.Combatants[0].MagicStocks).Count);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void MaximumDrawBonusCannotTurnNativeFailureIntoSuccess()
    {
        BattleDefinition definition = Create().Capture().Definition;
        BattleSession battle = CreateHosted(definition with { Tuning = new() { DrawBonus = 100 } });
        battle.Combatants.Single(actor => actor.Id == "source").RestoreDrawSlots([new(1, 255), new(0, 0), new(0, 0), new(0, 0)]);
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        Assert.True(battle.ActiveAction!.NativeDraw!.Failed);
        Assert.Equal(0, battle.ActiveAction.NativeDraw.Quantity);
        Assert.Equal(2, Assert.Single(battle.Combatants[0].MagicStocks).Count);
    }

    [Fact]
    public void AuthoredQuantityUsesSelectedSpellResistanceAndSignedDivision()
    {
        BattleDrawQuantityRule rule = new(2, 5, 100, false, 6, 15);
        Assert.Equal(0, NativeBattleDrawRules.Quantity(3, 70, 0, 100, 0, 0, rule));
        Assert.Equal(5, NativeBattleDrawRules.Quantity(10, 10, 20, 13, 255, 0, rule));
        Assert.Equal(11, NativeBattleDrawRules.Quantity(10, 10, 20, 13, 255, 0, rule, hasAssignedGuardianForce: true));
        Assert.Equal(2, NativeBattleDrawRules.Quantity(10, 10, 20, 13, 0, 0));
        Assert.Equal(0, NativeBattleDrawRules.Quantity(10, 10, 20, 13, 255, 0));
        Assert.Equal(100, NativeBattleDrawRules.Quantity(100, 1, 255, 0, 0, 31, rule));
    }

    [Theory]
    [InlineData(0, 9, 6, 6, 6)]
    [InlineData(7, 9, 0, 6, 4)]
    [InlineData(18, 9, 0, 6, 0)]
    [InlineData(7, 3, 0, 3, 3)]
    public void AuthoredSlotResistanceCanSubtractBeforeScaling(int slotResistance, int maximum, int afterDivision, int ignored, int beforeDivision)
    {
        BattleDrawQuantityRule rule = new(2, 5, maximum, true);
        Assert.Equal(afterDivision, NativeBattleDrawRules.Quantity(10, 10, 20, 13, slotResistance, 36, rule));
        Assert.Equal(ignored, NativeBattleDrawRules.Quantity(10, 10, 20, 13, slotResistance, 36, rule with { SubtractSlotResistance = false }));
        Assert.Equal(beforeDivision, NativeBattleDrawRules.Quantity(10, 10, 20, 13, slotResistance, 36, rule with { SubtractSlotResistanceBeforeDivision = true }));
    }

    [Fact]
    public void NativeDrawUsesSelectedSlotBeforeDivisionAndContinuesWithoutAnotherRoll()
    {
        BattleDefinition definition = Create().Capture().Definition;
        definition.Combatants[3] = definition.Combatants[3] with { NativeDrawSlots = [new(1, 90), new(2, 0), new(3, 0), new(65, 0)] };
        BattleDrawQuantityRule rule = new(1, 5, 9, true) { SubtractSlotResistanceBeforeDivision = true };
        BattleSession original = CreateHosted(definition);
        BattleSession battle = CreateHosted(definition with { DrawPolicy = new(Quantity: rule) });
        Assert.Equal(3, battle.PreviewDrawQuantity(battle.Combatants[0], battle.Combatants[3], 1, 0));
        Assert.Equal(9, battle.PreviewDrawQuantity(battle.Combatants[0], battle.Combatants[3], 2, 0));

        foreach (BattleSession session in new[] { original, battle })
        {
            session.QueueAction("party", "source", BattleAbility.Draw, 1);
            StepDraw(session);
        }
        Assert.True(original.ActiveAction!.NativeDraw!.Failed);
        BattleNativeDrawContext prepared = Assert.IsType<BattleNativeDrawContext>(battle.ActiveAction!.NativeDraw);
        Assert.False(prepared.Failed);
        Assert.InRange(prepared.Quantity, (byte)3, (byte)9);
        Assert.Equal(prepared.Quantity, prepared.Added);
        Assert.Equal(original.Capture().Random!.Indexes.ToArray(), battle.Capture().Random!.Indexes.ToArray());

        BattleSession continued = battle.ForkForContinuation();
        Assert.Equal(rule, continued.Capture().Definition.DrawPolicy!.Quantity);
        Assert.Equal(prepared, continued.ActiveAction!.NativeDraw);
        Complete(battle);
        Complete(continued);
        Assert.Equal(2 + prepared.Added, Assert.Single(continued.Combatants[0].MagicStocks).Count);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(continued.Capture()));
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(98, 2)]
    [InlineData(100, 0)]
    public void PreparedHighQuantityContinuesAfterRollWithoutStockOrRandomReplay(int stock, int added)
    {
        BattleDefinition definition = Create(stock).Capture().Definition;
        definition.Combatants[0] = definition.Combatants[0] with { Magic = 255, Level = 100 };
        definition.Combatants[3] = definition.Combatants[3] with { Level = 1, NativeDrawSlots = [new(1, 255), new(2, 0), new(3, 0), new(65, 0)] };
        BattleSession battle = CreateHosted(definition with { DrawPolicy = new(Quantity: new(2, 5, 100, false)) });
        Assert.Equal(100, battle.PreviewDrawQuantity(battle.Combatants[0], battle.Combatants[3], 1, 0));
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        BattleNativeDrawContext prepared = Assert.IsType<BattleNativeDrawContext>(battle.ActiveAction!.NativeDraw);
        Assert.Equal(100, prepared.Quantity);
        Assert.Equal(added, prepared.Added);
        Assert.False(prepared.Failed);

        BattleSession continued = battle.ForkForContinuation();
        Assert.Equal(prepared, continued.ActiveAction!.NativeDraw);
        Assert.Equal(battle.Capture().Random!.Indexes.ToArray(), continued.Capture().Random!.Indexes.ToArray());
        Complete(battle);
        Complete(continued);
        Assert.Equal(100, continued.Combatants[0].MagicStocks.Single().Count);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(continued.Capture()));
    }

    [Fact]
    public void FixedDrawCastPowerConsumesTheSameContactRandomRoll()
    {
        BattleDrawCastRule rule = new(0, 120, 150);
        Assert.Equal(80, NativeBattleDrawRules.ScaleCast(101, 0, rule));
        Assert.Equal(-80, NativeBattleDrawRules.ScaleCast(-101, 255, rule));

        BattleDefinition definition = Create().Capture().Definition;
        BattleSession original = CreateHosted(definition);
        BattleSession fixedPower = CreateHosted(definition with { DrawPolicy = new(Cast: rule) });
        foreach (BattleSession battle in new[] { original, fixedPower })
        {
            battle.QueueAction("party", "source", BattleAbility.Draw, 1, true, drawCastTargetId: "source2");
            StepDraw(battle);
            Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
            Assert.Equal(2, battle.Combatants[0].MagicStocks.Single().Count);
        }
        Assert.Equal(original.Capture().Random!.Indexes.ToArray(), fixedPower.Capture().Random!.Indexes.ToArray());
        BattleSession restored = fixedPower.ForkForContinuation();
        Complete(fixedPower);
        Complete(restored);
        Assert.Equal(JsonSerializer.Serialize(fixedPower.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(true, 1, "source2")]
    [InlineData(true, 2, "ally")]
    [InlineData(false, 1, null)]
    public void FixedScaleCanOmitOnlyTheDrawCastRoll(bool cast, int selection, string? target)
    {
        BattleDrawCastRule rule = new(0, 138, 150) { ConsumeRandom = false };
        Assert.Equal(92, NativeBattleDrawRules.ScaleCast(101, 0, rule));
        Assert.Equal(-92, NativeBattleDrawRules.ScaleCast(-101, 255, rule));

        BattleDefinition definition = Create().Capture().Definition;
        BattleSession consuming = CreateHosted(definition with { DrawPolicy = new(Cast: rule with { ConsumeRandom = true }) });
        BattleSession fixedScale = CreateHosted(definition with { DrawPolicy = new(Cast: rule) });
        foreach (BattleSession battle in new[] { consuming, fixedScale })
        {
            battle.QueueAction("party", "source", BattleAbility.Draw, selection, cast, drawCastTargetId: target);
            StepDraw(battle);
            Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
        }
        BattleSession restored = fixedScale.ForkForContinuation();
        Complete(consuming);
        Complete(fixedScale);
        Complete(restored);
        Assert.Equal(consuming.Combatants.Select(actor => actor.CurrentHp), fixedScale.Combatants.Select(actor => actor.CurrentHp));
        NativeBattleRandomState expected = fixedScale.Capture().Random!;
        if (cast)
        {
            expected = expected.Draw(out _);
        }
        Assert.Equal(expected.Indexes.ToArray(), consuming.Capture().Random!.Indexes.ToArray());
        Assert.Equal(JsonSerializer.Serialize(fixedScale.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void AZeroGainStockTeachesTheBestiaryNothing()
    {
        // Fire is already at 100, so the Stock succeeds but adds nothing.
        BattleDefinition definition = CreateWithSecondCaster().Capture().Definition;
        BattleCombatantDefinition[] actors = definition.Combatants.ToArray();
        NativeMagicStock[] stocks = Enumerable.Repeat(new NativeMagicStock(0, 0), 32).ToArray();
        stocks[7] = new(1, 100);
        actors[0] = actors[0] with { NativeMagicInventory = stocks };
        BattleSession battle = CreateHosted(definition with { Combatants = actors });
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
        Assert.Equal(0, battle.ActiveAction.NativeDraw.Added);
        Complete(battle);

        Assert.Null(Assert.Single(battle.Events, entry => entry.Kind == "Draw").DrawnMagicId);
        Assert.Empty(battle.ObserveBestiary().Draws);
    }

    [Fact]
    public void ASuccessfulCastTeachesTheBestiaryItsSpell()
    {
        BattleSession battle = CreateWithSecondCaster();
        battle.QueueAction("party", "source", BattleAbility.Draw, 2, true, drawCastTargetId: "ally");
        StepDraw(battle);
        Assert.False(battle.ActiveAction!.NativeDraw!.Failed);
        Complete(battle);

        Assert.Equal(2, Assert.Single(battle.Events, entry => entry.Kind == "Draw").DrawnMagicId);
        Assert.Equal(2, Assert.Single(battle.ObserveBestiary().Draws).MagicId);
    }

    [Fact]
    public void AStockThatGainsMagicTeachesTheBestiaryItsSpell()
    {
        BattleSession battle = CreateWithSecondCaster();
        battle.QueueAction("party", "source", BattleAbility.Draw, 2);
        StepDraw(battle);
        Assert.True(battle.ActiveAction!.NativeDraw!.Added > 0);
        Complete(battle);

        Assert.Equal(2, Assert.Single(battle.ObserveBestiary().Draws).MagicId);
    }

    private static BattleSession CreateWithSecondCaster()
    {
        BattleDefinition definition = Create().Capture().Definition;
        BattleCombatantDefinition[] actors = definition.Combatants.ToArray();
        actors[1] = actors[1] with { Magic = 100, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Draw] };
        return CreateHosted(definition with { Combatants = actors });
    }

    internal static BattleSession Create(int initialStock = 2, bool localized = false)
    {
        NativeMagicStock[] stocks = Enumerable.Repeat(new NativeMagicStock(0, 0), 32).ToArray();
        stocks[7] = initialStock == 0 ? new(0, 0) : new(1, checked((byte)initialStock));
        string?[] messages = new string?[120];
        messages[8] = "!";
        messages[9] = "Выкачали";
        messages[11] = " 0123456789";
        messages[118] = ".";
        BattleNativeAction fire = Spell(1, "Fire", 2, 20, 0x50);
        BattleNativeAction cure = Spell(2, "Cure", 3, 20, 0x14);
        BattleNativeAction life = Spell(3, "Life", 5, 0, 0x11);
        return CreateHosted(new BattleDefinition
        {
            Name = "Native player Draw",
            DrawOncePerSpell = true,
            NativeMessageSpeed = localized ? (byte)0 : null,
            NativeGlobalMessages = localized ? messages : [],
            Combatants =
            [
                new() { Id = "party", Name = "Caster", IsPlayer = true, MaximumHp = 500, CurrentHp = 100, Magic = 100, Speed = 1, Level = 10, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Draw], NativeMagicInventory = stocks },
                new() { Id = "ally", Name = "Ally", IsPlayer = true, MaximumHp = 500, CurrentHp = 10, Speed = 1 },
                new() { Id = "fallen", Name = "Fallen", IsPlayer = true, MaximumHp = 100, CurrentHp = 0, NativeStatus0 = 1, Speed = 1 },
                new() { Id = "source", Name = "Source", MaximumHp = 500, CurrentHp = 500, Level = 5, Speed = 1, NativeDrawSlots = [new(1, 0), new(2, 0), new(3, 0), new(65, 0)] },
                new() { Id = "source2", Name = "Source2", MaximumHp = 500, CurrentHp = 500, Speed = 1, DrawGuardianForces = [1] }
            ],
            GuardianForces = [new(1, 1000, 100, false)],
            NativeActions = [fire, cure, life],
            ActionDefinitions =
            [
                new(BattleAbility.Magic, 1, "Fire", BattleActionEffect.Native, 20, false) { NativeAction = fire },
                new(BattleAbility.Magic, 2, "Cure", BattleActionEffect.Native, 20, true) { NativeAction = cure },
                new(BattleAbility.Magic, 3, "Life", BattleActionEffect.Native, 0, true) { NativeAction = life }
            ]
        });
    }

    private static BattleNativeAction Spell(ushort id, string name, byte type, byte power, byte flags)
    {
        return new(2, id, 1, id)
        {
            Name = name, MagicId = 2, AttackType = type, Power = power, HitCount = 1, TargetFlags = flags, AttackFlags = 1,
            DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0,
            Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[60]], SupplementalRecord = []
        };
    }

    private static void Complete(BattleSession battle)
    {
        for (int frame = 0; frame < 25; frame++)
        {
            StepDraw(battle);
        }
    }
}
