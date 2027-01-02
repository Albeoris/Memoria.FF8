using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleAiTargetTests
{
    [Theory]
    [InlineData(200, 8)]
    [InlineData(203, 1)]
    [InlineData(204, 0x8007)]
    [InlineData(205, 0x8078)]
    [InlineData(206, 0x80FF)]
    [InlineData(17, 8)]
    public void NativeTargetSelectorsProjectThePublishedRosterSlots(byte selector, ushort expected)
    {
        BattleSession battle = Create([4, selector], lastAttacker: "party");

        Assert.Equal(expected, ReadPublishedTargetMask(battle.CaptureForContinuation()));
    }

    [Theory]
    [InlineData(228, 0, 1)]
    [InlineData(229, 0, 2)]
    [InlineData(230, 0, 3)]
    [InlineData(231, 0, 4)]
    [InlineData(232, 0, 5)]
    [InlineData(233, 0, 6)]
    [InlineData(234, 1, 2)]
    [InlineData(235, 1, 3)]
    [InlineData(236, 1, 4)]
    [InlineData(237, 1, 5)]
    [InlineData(238, 1, 6)]
    [InlineData(239, 2, 3)]
    [InlineData(240, 2, 4)]
    [InlineData(241, 2, 5)]
    [InlineData(242, 2, 6)]
    [InlineData(243, 3, 4)]
    [InlineData(244, 3, 5)]
    [InlineData(245, 3, 6)]
    [InlineData(246, 4, 5)]
    [InlineData(247, 4, 6)]
    [InlineData(248, 5, 6)]
    public void NativePairSelectorsPublishTheirTwoPhysicalSlots(byte selector, byte first, byte second)
    {
        BattleSession battle = Create([4, selector], fullRosters: true);
        BattleSnapshot snapshot = battle.CaptureForContinuation();

        Assert.Equal((ushort)((1 << first) | (1 << second)), ReadPublishedTargetMask(snapshot));
        AssertPublishedRecipients(snapshot, first, second);
    }

    [Fact]
    public void SelectorsAdjacentToPairRangeKeepTheirLocalAndModelMeanings()
    {
        BattleSession local = Create([14, 227, 6, 4, 227], fullRosters: true);
        BattleSession model = Create([4, 249], enemyModel: 233);

        Assert.Equal((ushort)0x40, ReadPublishedTargetMask(local.CaptureForContinuation()));
        Assert.Equal((ushort)0x08, ReadPublishedTargetMask(model.CaptureForContinuation()));
    }

    [Theory]
    [InlineData(229, 0x05, 0)]
    [InlineData(239, 0x0C, 3)]
    public void NativePairSelectorsRetainTheirAuthoredMaskWhenOneSlotIsEmpty(byte selector, ushort mask, byte survivor)
    {
        BattleSession battle = Create([4, selector]);
        BattleSnapshot snapshot = battle.CaptureForContinuation();

        Assert.Equal(mask, ReadPublishedTargetMask(snapshot));
        AssertPublishedRecipients(snapshot, survivor);
    }

    [Fact]
    public void NativePairReplacementSkipsTheVacantHalfOfTheShiftedMask()
    {
        BattleSession battle = Create([4, 234]);
        BattleSnapshot checkpoint = battle.CaptureForContinuation();
        BattleSnapshot restored = RestoreHosted(checkpoint).CaptureForContinuation();

        Assert.Equal(1, ReadPreviousOriginalTarget(battle));
        Assert.Equal((ushort)0x06, ReadPublishedTargetMask(checkpoint));
        AssertPublishedRecipients(checkpoint, 0);
        Assert.Equal((ushort)0x06, ReadPublishedTargetMask(restored));
        AssertPublishedRecipients(restored, 0);
    }

    [Fact]
    public void NativePairReplacementSkipsABitShiftedBeyondThePhysicalBank()
    {
        BattleSession battle = Create([4, 245], fullRosters: true, configure: session =>
        {
            session.Combatants.Single(actor => actor.Id == "enemy").Untargetable = true;
            session.Combatants.Single(actor => actor.Id == "enemy-4").Untargetable = true;
        });
        BattleSnapshot snapshot = battle.CaptureForContinuation();

        Assert.Equal((ushort)0x48, ReadPublishedTargetMask(snapshot));
        Assert.Equal(0x90, NativeBattleTargetRequestAdapter.ResolveObservedOriginalWord(0x48, 0x37, disableAutomaticReplacement: false));
        AssertPublishedRecipients(snapshot, 4);
    }

    [Fact]
    public void ExhaustedNativePairWithoutOccupantsCompletesWithoutContacts()
    {
        BattleSession battle = Create([4, 234], configure: session => session.Combatants.Single(actor => actor.Id == "party").Untargetable = true);
        BattleSnapshot snapshot = battle.CaptureForContinuation();

        Assert.Equal(1, ReadPreviousOriginalTarget(battle));
        Assert.Null(snapshot.ActiveAction);
        Assert.Equal(0, snapshot.ReadFixturePresentation().NativeActionPackets!.ActionCount);
        Assert.Empty(snapshot.QueuedActions);
        Assert.Single(battle.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == "enemy");
        Assert.DoesNotContain(battle.Events, entry => entry.Kind == "EffectContact");
    }

    [Fact]
    public void NativePairReplacementKeepsTheOccupiedOtherSideInTheShiftedMask()
    {
        BattleSession battle = Create([4, 229], fullRosters: true, configure: session =>
        {
            session.Combatants.Single(actor => actor.Id == "party").Untargetable = true;
            session.Combatants.Single(actor => actor.Id == "party-3").Untargetable = true;
        });
        BattleSnapshot snapshot = battle.CaptureForContinuation();

        Assert.Equal((ushort)0x05, ReadPublishedTargetMask(snapshot));
        AssertPublishedRecipients(snapshot, 1, 3);
    }

    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(true, false, true, false, true)]
    public void NativePairSelectorsUseTheNormalTargetEligibility(bool active, bool dead, bool hidden, bool untargetable, bool selected)
    {
        BattleSession battle = Create([4, 229], fullRosters: true, configure: session =>
        {
            BattleCombatant actor = session.Combatants.Single(actor => actor.Id == "party-3");
            actor.IsActive = active;
            if (dead)
            {
                actor.CurrentHp = 0;
                actor.NativeStatus0 |= 1;
            }
            actor.Hidden = hidden;
            actor.Untargetable = untargetable;
        });
        BattleSnapshot snapshot = battle.CaptureForContinuation();

        Assert.Equal((ushort)0x05, ReadPublishedTargetMask(snapshot));
        AssertPublishedRecipients(snapshot, selected ? [0, 2] : [0]);
    }

    [Fact]
    public void NativePairTargetsKeepBothRecipientsOnEachHitAndAcrossRestore()
    {
        BattleSession battle = Create([4, 238], fullRosters: true, hitCount: 2);
        BattleSnapshot checkpoint = battle.CaptureForContinuation();
        BattleSession restored = RestoreHosted(checkpoint);
        BattleSnapshot restoredCheckpoint = restored.CaptureForContinuation();

        Assert.Equal((ushort)0x42, ReadPublishedTargetMask(checkpoint));
        Assert.Equal((ushort)0x42, ReadPublishedTargetMask(restoredCheckpoint));
        AssertPublishedRecipients(checkpoint, 1, 6, 1, 6);
        AssertPublishedRecipients(restoredCheckpoint, 1, 6, 1, 6);

        StepHosted(battle);
        StepHosted(restored);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void RandomAllyGroupSelectorSamplesTheOriginalPartySlots()
    {
        BattleSession battle = Create([4, 208]);
        BattleSnapshot snapshot = battle.CaptureForContinuation();

        BattleTargetSelection.RandomOnSide selection = Assert.IsType<BattleTargetSelection.RandomOnSide>(ReadPublishedInvocation(snapshot).Command.TargetRequest.Selection);
        Assert.Equal(BattleSide.Allies, selection.Side);
        Assert.True(selection.SamplesOriginalSlots);
        NativeBattleActionPacketsState packets = snapshot.ReadFixturePresentation().NativeActionPackets!;
        NativeBattleContactPacket contact = Assert.Single(packets.ReadHeaderContacts(packets.ActiveHeader!.Value));
        Assert.Equal(packets.ModelAliases.DecodeLiteral(0), contact.Primary.Recipient);
    }

    [Theory]
    [InlineData(209)]
    [InlineData(99)]
    public void EmptyNativeTargetSelectorsCompleteWithoutPublishingAnAttack(byte selector)
    {
        BattleSession battle = Create([15, 96, 7, 4, selector]);
        BattleSnapshot snapshot = battle.CaptureForContinuation();

        Assert.Equal(7u, snapshot.NativeAiVariables![0]);
        Assert.Null(snapshot.ActiveAction);
        Assert.Empty(snapshot.LogicalContinuation!.Operations.Operations.OfType<BattleSession.ExpandedHostedInvocation>());
        Assert.Equal(0, snapshot.ReadFixturePresentation().NativeActionPackets!.ActionCount);
        Assert.Empty(snapshot.QueuedActions);
        Assert.Single(battle.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == "enemy");
        Assert.DoesNotContain(battle.Events, entry => entry.Kind == "EffectContact");
    }

    [Fact]
    public void DeadStatusFilterCanSelectAnAllocatedDeadPartyMember()
    {
        BattleSession battle = Create([38, 1, 200, 0, 0], partyStatus: 1, partyHp: 0);

        Assert.Equal(0, ReadPreviousOriginalTarget(battle));
    }

    [Fact]
    public void InvertedDeadStatusFilterRetainsAllocatedLivingPartyMembers()
    {
        BattleSession battle = Create([38, 1, 200, 3, 0], partyStatus: 1, partyHp: 0);

        Assert.Equal(1, ReadPreviousOriginalTarget(battle));
    }

    [Theory]
    [InlineData(203)]
    [InlineData(205)]
    [InlineData(221)]
    [InlineData(229)]
    [InlineData(236)]
    public void ExtremaAreComputedWithinTheRequestedPhysicalGroup(byte criterion)
    {
        BattleSession battle = Create([38, 1, 200, 0, criterion]);

        Assert.Equal(0, ReadPreviousOriginalTarget(battle));
    }

    [Fact]
    public void FilterGroupInPairSelectorRangeStillMatchesTheNativeModel()
    {
        BattleSession battle = Create([38, 1, 229, 3, 0], enemyModel: 213);

        Assert.Equal(3, ReadPreviousOriginalTarget(battle));
        AssertPublishedRecipients(battle.CaptureForContinuation(), 3);
    }

    [Theory]
    [InlineData(203, 15)]
    [InlineData(204, 3)]
    public void HpExtremaUseOriginalSignedComparisonsAfterRawDwordHpArithmetic(byte criterion, int previousTarget)
    {
        //Native60 adds signed WORD-501 to the enemy HP DWORD500, preserving raw KO clear.
        BattleSession battle = Create([60, 11, 254, 38, 1, 201, 0, criterion]);

        Assert.Equal(-1, battle.Combatants.Single(actor => actor.Id == "enemy").CurrentHp);
        Assert.Equal(previousTarget, ReadPreviousOriginalTarget(battle));
    }

    [Fact]
    public void RandomEnemyTargetUsesOriginalRejectionDrawsAndSurvivesSnapshot()
    {
        BattleSession battle = Create([4, 202]);
        NativeBattleRandomState expected = NativeBattleRandomState.Initialize(0);
        byte value;
        do
        {
            expected = expected.Draw(out value);
        }
        while ((value & 3) != 0);
        //The same admitted callback then evaluates its zero-power spell's48FE20 damage formula.
        expected = expected.Draw(out _);

        BattleSnapshot snapshot = battle.CaptureForContinuation();
        Assert.Equal((ushort)8, ReadPublishedTargetMask(snapshot));
        Assert.Equal(expected.Indexes.ToArray(), snapshot.Random!.Indexes.ToArray());
        Assert.Equal(expected.Lane, snapshot.Random.Lane);
        BattleSnapshot restored = RestoreHosted(snapshot).CaptureForContinuation();
        Assert.Equal((ushort)8, ReadPublishedTargetMask(restored));
        Assert.Equal(expected.Indexes.ToArray(), restored.Random!.Indexes.ToArray());
        Assert.Equal(expected.Lane, restored.Random.Lane);
    }

    [Theory]
    [InlineData(200, 0, 1, 0)]
    [InlineData(201, 0, 30, 3)]
    [InlineData(9, 0, 16, 0)]
    [InlineData(21, 0, 46, 3)]
    [InlineData(200, 3, 1, 0)]
    [Trait("Category", "GameplayRegression")]
    public void EmptySingleStatusFilterPicksALivingActorOnTheRequestedSide(byte group, byte comparison, byte criterion, byte expected)
    {
        BattleSession battle = Create([38, 0, group, comparison, criterion], partyStatus: comparison == 3 ? (ushort)2 : (ushort)0);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        AssertPublishedRecipients(snapshot, expected);
        BattleSession restored = RestoreHosted(snapshot);
        AssertPublishedRecipients(restored.CaptureForContinuation(), expected);
        StepHosted(battle);
        StepHosted(restored);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void EmptyStatusFilterPrefersMatchingModelAndNeverDrawsKnockedOutActors()
    {
        BattleSession sameModel = Create([38, 0, 2, 0, 1], fullRosters: true);
        AssertPublishedRecipients(sameModel.CaptureForContinuation(), 1);
        BattleSession missingModel = Create([38, 0, 0, 0, 1], partyStatus: 1, partyHp: 0);
        AssertPublishedRecipients(missingModel.CaptureForContinuation(), 1);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void EmptyStatusFilterUsesOneDrawOverTheCompactLivingRosterInSlotOrder()
    {
        BattleSession battle = Create([38, 0, 200, 0, 30], fullRosters: true);
        NativeBattleRandomState expected = NativeBattleRandomState.Initialize(0).Draw(out byte roll);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        AssertPublishedRecipients(snapshot, (byte)(roll % 3));
        expected = expected.Draw(out _);
        Assert.Equal(expected.Indexes.ToArray(), snapshot.Random!.Indexes.ToArray());
        Assert.Equal(expected.Lane, snapshot.Random.Lane);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void EmptySingleStatusFilterDoesNotTargetTheOtherSideWhenItsRosterIsAbsent()
    {
        BattleSession battle = Create([38, 0, 200, 0, 1], configure: session => session.Combatants.Single(actor => actor.IsPlayer).IsActive = false);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        Assert.Empty(snapshot.LogicalContinuation!.Operations.Operations.OfType<BattleSession.ExpandedHostedInvocation>());
        Assert.Equal(0, snapshot.ReadFixturePresentation().NativeActionPackets!.ActionCount);
        Assert.Equal(NativeBattleRandomState.Initialize(0).Indexes.ToArray(), snapshot.Random!.Indexes.ToArray());
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void EmptyNonStatusFilterKeepsItsOriginalFailureBoundary()
    {
        Assert.Contains("no eligible physical slot", Assert.Throws<NotSupportedException>(() => Create([38, 0, 200, 3, 203])).Message);
    }

    [Fact]
    public void BerserkEnemyUsesLevelBandAbilityZeroInsteadOfExecutingItsTurnProgram()
    {
        NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
        abilities[0] = new(2, 6, 1);
        abilities[16] = new(2, 7, 1);
        abilities[32] = new(2, 8, 1);
        NativeBattleAiDefinition ai = new([[0], [255], [0], [0], [0]], abilities, 1, []);
        BattleSession battle = CreateHosted(CreateDefinition(ai) with
        {
            Combatants = [Party(), Enemy(ai) with { InitialAtb = BattleSession.AtbMaximum, NativeCombatantFlags = 0x10, NativeStatus0 = 0x20 }]
        }, BattleAtbMode.Normal);
        for (int frame = 0; frame < 8 && battle.Presentation!.NativeActionPackets.ActionCount == 0; frame++)
        {
            StepHosted(battle);
        }

        BattleSnapshot snapshot = battle.CaptureForContinuation();
        Assert.Equal(new BattleExpandedAiCallbackRequest(new BattleEnemyActorReference("enemy"), 1), snapshot.ActiveAction?.ExpandedAiCallback);
        BattleSession.ExpandedHostedInvocation invocation = ReadPublishedInvocation(snapshot);
        Assert.Equal("enemy", invocation.Command.ActorId);
        Assert.Equal((ushort)1, ReadPublishedTargetMask(snapshot));
        Assert.Equal((byte)7, invocation.Header.Sequence);
    }

    [Fact]
    public void DirectAiTargetKeepsTheFourthEnemySlotAndContactAcrossPrivateRestore()
    {
        BattleSession battle = Create([43, 6], fullRosters: true);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        BattleCombatant[] actors = battle.Combatants.ToArray();
        Assert.Equal(new[] { 0, 3, 1, 4, 2, 5, 6 }, actors.Select(actor => actor.RequireNativeActorIndex()));
        Assert.Equal(BattleRosterSlot.Ally(2), actors[4].Slot);
        Assert.Equal(BattleRosterSlot.Enemy(3), actors[6].Slot);
        Assert.Equal((ushort)0x40, ReadPublishedTargetMask(snapshot));
        NativeBattleActionPacketsState packets = snapshot.ReadFixturePresentation().NativeActionPackets!;
        BattleActionHeaderReference header = Assert.IsType<BattleActionHeaderReference>(packets.ActiveHeader);
        NativeBattleContactPacket contact = Assert.Single(packets.ReadHeaderContacts(header));
        Assert.Equal(packets.ModelAliases.DecodeLiteral(6), contact.Primary.Recipient);

        BattleSession restored = RestoreHosted(snapshot);
        Assert.Equal(actors.Select(actor => actor.Slot), restored.Combatants.Select(actor => actor.Slot));
        Assert.Equal((ushort)0x40, ReadPublishedTargetMask(restored.CaptureForContinuation()));
        Assert.Equal(contact.Primary.Recipient, Assert.Single(restored.Presentation!.NativeActionPackets.ReadHeaderContacts(header)).Primary.Recipient);
        StepHosted(battle);
        StepHosted(restored);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void ExtraRosterSlotsCannotAliasOriginalActors()
    {
        Assert.Null(NativeBattleSlots.TryEncode(BattleRosterSlot.Ally(3)));
        Assert.Null(NativeBattleSlots.TryEncode(BattleRosterSlot.Enemy(4)));
        BattleTargetRequest request = new(new BattleTargetSelection.Explicit([new BattlePartyActorReference("extra")]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None);
        Assert.Null(NativeBattleTargetRequestAdapter.ProjectOriginalWord(request, _ => BattleRosterSlot.Ally(3)));
        Assert.Equal(BattleRosterSlot.Enemy(0), NativeBattleSlots.Decode(3));
    }

    private static ushort ReadPublishedTargetMask(BattleSnapshot snapshot)
    {
        BattleTargetRequest request = ReadPublishedInvocation(snapshot).Command.TargetRequest;
        return NativeBattleTargetRequestAdapter.ProjectOriginalWord(request, reference =>
        {
            int? original = snapshot.Combatants.Single(actor => actor.Id == reference.ActorId).NativeParticipant?.OriginalSlot?.Offset;
            return original is >= 0 and <= 6 ? NativeBattleSlots.Decode(original.Value) : null;
        }) ?? throw new InvalidDataException("The original AI command has no raw WORD projection.");
    }

    private static BattleSession.ExpandedHostedInvocation ReadPublishedInvocation(BattleSnapshot snapshot)
    {
        Assert.Equal(1, snapshot.ReadFixturePresentation().NativeActionPackets!.ActionCount);
        return Assert.Single(snapshot.LogicalContinuation!.Operations.Operations.OfType<BattleSession.ExpandedHostedInvocation>());
    }

    private static void AssertPublishedRecipients(BattleSnapshot snapshot, params byte[] slots)
    {
        NativeBattleActionPacketsState packets = snapshot.ReadFixturePresentation().NativeActionPackets!;
        BattleActionHeaderReference header = Assert.IsType<BattleActionHeaderReference>(packets.ActiveHeader);
        Assert.Equal(slots.Select(slot => packets.ModelAliases.DecodeLiteral(slot)), packets.ReadHeaderContacts(header).Select(contact => contact.Primary.Recipient));
    }

    private static int ReadPreviousOriginalTarget(BattleSession battle)
    {
        BattlePreviousTarget? previous = battle.Combatants.Single(actor => actor.Id == "enemy").PreviousAiTarget;
        return Assert.IsType<NativeBattleTargetRequestAdapter.OriginalPreviousOperand>(previous).Operand;
    }

    private static BattleSession Create(byte[] select, ushort partyStatus = 0, int partyHp = 100, bool fullRosters = false, string? lastAttacker = null, int enemyModel = 1, byte hitCount = 1, Action<BattleSession>? configure = null)
    {
        byte[] initial = [.. select, 3, 1, 6, 0];
        NativeBattleAiDefinition ai = new([initial, [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleDefinition definition = CreateDefinition(ai, partyStatus, partyHp, enemyModel, hitCount);
        if (fullRosters)
        {
            BattleCombatantDefinition ally = definition.Combatants[0];
            BattleCombatantDefinition enemy = definition.Combatants[1];
            definition = definition with
            {
                Combatants =
                [
                    ally,
                    enemy,
                    ally with { Id = "party-2", ModelId = 2 },
                    enemy with { Id = "enemy-2", NativeAi = null },
                    ally with { Id = "party-3", ModelId = 3 },
                    enemy with { Id = "enemy-3", NativeAi = null },
                    enemy with { Id = "enemy-4", NativeAi = null }
                ]
            };
        }
        BattleSession battle = CreateHosted(definition, BattleAtbMode.Normal);
        battle.Combatants.Single(actor => actor.Id == "enemy").LastAttackerId = lastAttacker;
        configure?.Invoke(battle);
        StepHosted(battle);
        return battle;
    }

    private static BattleDefinition CreateDefinition(NativeBattleAiDefinition ai, ushort partyStatus = 0, int partyHp = 100, int enemyModel = 1, byte hitCount = 1)
    {
        BattleNativeAction action = new(2, 1, 1, 1)
        {
            MagicId = 1, AttackType = 2, Power = 0, HitCount = hitCount, TargetFlags = 0, AttackFlags = 1, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        return new()
        {
            Name = "Native target component",
            NativeActions = [action],
            Combatants =
            [
                Party() with { CurrentHp = partyHp, NativeStatus0 = partyStatus },
                .. (partyHp == 0 ? new BattleCombatantDefinition[] { Party() with { Id = "living-party", ModelId = 2 } } : []),
                Enemy(ai) with { ModelId = enemyModel }
            ]
        };
    }

    private static BattleCombatantDefinition Party()
    {
        return new() { Id = "party", Name = "Party", IsPlayer = true, ModelId = 0, MaximumHp = 100, CurrentHp = 100, Attack = 5 };
    }

    private static BattleCombatantDefinition Enemy(NativeBattleAiDefinition ai)
    {
        return new() { Id = "enemy", Name = "Enemy", ModelId = 1, MaximumHp = 500, CurrentHp = 500, Attack = 200, NativeAi = ai, ElementDefenses = [900, 800, 800, 800, 800, 800, 800, 800] };
    }
}
