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
    public void ExtremaAreComputedWithinTheRequestedPhysicalGroup(byte criterion)
    {
        BattleSession battle = Create([38, 1, 200, 0, criterion]);

        Assert.Equal(0, ReadPreviousOriginalTarget(battle));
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

    [Fact]
    public void EmptyRandomFilterFailsAtItsNonterminatingNativeBoundary()
    {
        Assert.Contains("no eligible physical slot", Assert.Throws<NotSupportedException>(() => Create([38, 0, 200, 0, 1])).Message);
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

    private static int ReadPreviousOriginalTarget(BattleSession battle)
    {
        BattlePreviousTarget? previous = battle.Combatants.Single(actor => actor.Id == "enemy").PreviousAiTarget;
        return Assert.IsType<NativeBattleTargetRequestAdapter.OriginalPreviousOperand>(previous).Operand;
    }

    private static BattleSession Create(byte[] select, ushort partyStatus = 0, int partyHp = 100, bool fullRosters = false, string? lastAttacker = null)
    {
        byte[] initial = [.. select, 3, 1, 6, 0];
        NativeBattleAiDefinition ai = new([initial, [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleDefinition definition = CreateDefinition(ai, partyStatus, partyHp);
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
        StepHosted(battle);
        return battle;
    }

    private static BattleDefinition CreateDefinition(NativeBattleAiDefinition ai, ushort partyStatus = 0, int partyHp = 100)
    {
        BattleNativeAction action = new(2, 1, 1, 1)
        {
            MagicId = 1, AttackType = 2, Power = 0, HitCount = 1, TargetFlags = 0, AttackFlags = 1, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        return new()
        {
            Name = "Native target component",
            NativeActions = [action],
            Combatants =
            [
                Party() with { CurrentHp = partyHp, NativeStatus0 = partyStatus },
                .. (partyHp == 0 ? new BattleCombatantDefinition[] { Party() with { Id = "living-party", ModelId = 2 } } : []),
                Enemy(ai)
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
