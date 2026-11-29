using System.Collections.Immutable;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleCompelledActionTests
{
    [Fact]
    public void BerserkReadyPlayerAutomaticallyQueuesAttackAgainstAnEnemy()
    {
        BattleSession battle = Create(0x20, 0);

        StepHosted(battle);

        Assert.Equal("party", battle.ActiveAction!.ActorId);
        Assert.Equal(BattleAbility.Attack, battle.ActiveAction.Ability);
        Assert.Equal((byte)1, battle.ActiveAction.NativeQueuedCommand);
        Assert.Equal((ushort)8, ReadOriginalTargetWord(battle, battle.ActiveAction.TargetRequest));
    }

    [Fact]
    public void AngelWingMagicUsesTheOriginalOffensiveSlotsAndDoesNotConsumeStock()
    {
        BattleSession battle = Create(0, 0x2000000);

        StepHosted(battle);

        Assert.Equal((byte)2, battle.ActiveAction!.NativeQueuedCommand);
        Assert.Equal(BattleTargetSide.Enemies, Assert.IsType<BattleTargetSelection.SideGroup>(battle.ActiveAction.TargetRequest.Selection).Side);
        Assert.True(battle.ActiveAction.FreeNativeMagic);
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal("enemy", Assert.Single(battle.Events, item => item.Kind == "EffectContact").TargetId);
        Assert.Equal(3, Assert.Single(battle.Combatants.Single(actor => actor.Id == "party").MagicStocks).Count);
        DetachedExpandedAiFixture.AssertSameContinuation(battle, restored);
    }

    [Fact]
    public void ConfuseScansPhysicalCommandHolesAndPreservesItsPreparedPacketAcrossRestore()
    {
        BattleSession battle = Create(0, 0x4000);

        StepHosted(battle);

        BattleActionPresentation action = battle.ActiveAction!;
        Assert.Equal((byte)1, action.NativeQueuedCommand);
        Assert.Contains(ReadOriginalTargetWord(battle, action.TargetRequest), new ushort[] { 1, 8 });
        Assert.Equal(action, battle.ForkForContinuation().ActiveAction);
    }

    [Fact]
    public void ReplacingAReservedItemRefundsStockThroughTheNativeInventory()
    {
        BattleSession battle = Create(0, 0);
        battle.QueueAction("party", "party", BattleAbility.Item, 1);
        Assert.Empty(battle.Items);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        int party = Array.FindIndex(snapshot.Combatants, actor => actor.Id == "party");
        snapshot.Combatants[party] = snapshot.Combatants[party] with { NativeStatus = snapshot.Combatants[party].NativeStatus! with { Saved = 0x20 } };
        battle = RestoreHosted(snapshot);

        StepHosted(battle);

        Assert.Equal(BattleAbility.Attack, battle.ActiveAction!.Ability);
        Assert.Equal(new NativeItemStock(1, 1), battle.Capture().NativeItemInventory![0]);
        Assert.Equal(new NativeItemStock(0, 0), battle.Capture().NativeItemInventory![5]);
    }

    [Theory]
    [InlineData(0x4000u)]
    [InlineData(0x2000000u)]
    public void SilencedCompelledMagicStillPublishesTheFailedAttemptWithoutSpendingStock(uint compelledStatus)
    {
        BattleSession battle = Create(0x10, compelledStatus, magicOnly: true);

        StepHosted(battle);

        Assert.Equal((byte)2, battle.ActiveAction!.NativeQueuedCommand);
        BattleSession restored = battle.ForkForContinuation();
        AssertSilencedMagicAttempt(battle);
        AssertSilencedMagicAttempt(restored);
        Assert.Equal(3, Assert.Single(battle.Combatants[0].MagicStocks).Count);
        Assert.Equal(500, battle.Combatants[1].CurrentHp);
        DetachedExpandedAiFixture.AssertSameContinuation(battle, restored);
    }

    [Fact]
    public void MagicQueuedBeforeSilenceUsesTheSameFailedInvocationContract()
    {
        BattleSession battle = Create(0, 0, magicOnly: true);
        battle.QueueAction("party", "enemy", BattleAbility.Magic, 2);
        BattleSnapshot queued = battle.CaptureForContinuation();
        queued.Combatants[0] = queued.Combatants[0] with { NativeStatus = queued.Combatants[0].NativeStatus! with { Saved = 0x10 } };
        battle = RestoreHosted(queued);

        AssertSilencedMagicAttempt(battle);
    }

    private static void AssertSilencedMagicAttempt(BattleSession battle)
    {
        for (int frame = 0; frame < 8 && battle.Presentation!.NativeActionPackets.ActiveHeader is null; frame++)
        {
            StepHosted(battle);
        }
        BattleActionHeaderReference header = battle.Presentation!.NativeActionPackets.ActiveHeader!.Value;
        NativeBattleRetainedActionHeaderSlot original = battle.Presentation!.NativeActionPackets.ExportRetained().Headers[header.Ordinal];
        NativeBattleActionDataReference data = Assert.IsType<NativeBattleActionDataReference>(battle.Presentation!.NativeActionPackets.ReadHeader(header).Data);
        Assert.Equal((byte)0, original.ReadOriginalByte(1));
        Assert.Equal((byte)10, original.ReadOriginalByte(2));
        Assert.Equal((byte)9, original.ReadOriginalByte(4));
        Assert.Equal((byte)0, original.ReadOriginalByte(5));
        Assert.Equal((byte)0, original.ReadOriginalByte(6));
        Assert.Equal((byte)0, original.ReadOriginalByte(7));
        Assert.Equal(0x47E970u, data.ProducerAddress);
        Assert.Equal((ushort)2, data.Argument);
        Assert.Equal((byte)0, original.ReadOriginalByte(16));
        Complete(battle);
        BattleEvent message = Assert.Single(battle.Events, item => item.Kind == "NativeText");
        Assert.Equal("Message100", message.Message);
        Assert.Equal(16, message.Amount);
        Assert.Equal(3, Assert.Single(battle.Combatants[0].MagicStocks).Count);
        Assert.Equal(500, battle.Combatants[1].CurrentHp);
        Assert.DoesNotContain(battle.Events, item => item.Kind == "Damage");
    }

    private static void Complete(BattleSession battle)
    {
        for (int frame = 0; frame < 64 && !battle.Events.Any(item => item.Kind == "ActionComplete"); frame++)
        {
            StepHosted(battle);
        }
        Assert.Single(battle.Events, item => item.Kind == "ActionComplete");
    }

    private static ushort ReadOriginalTargetWord(BattleSession battle, BattleTargetRequest request)
    {
        return NativeBattleTargetRequestAdapter.ProjectOriginalWord(request, reference => battle.Combatants.Single(actor => actor.Id == reference.ActorId).Slot)
            ?? throw new InvalidDataException("The original compelled action has no target WORD projection.");
    }

    private static BattleSession Create(ushort saved, uint transient, bool magicOnly = false)
    {
        NativeMagicStock[] magic = Enumerable.Repeat(new NativeMagicStock(0, 0), 32).ToArray();
        magic[5] = new(2, 3);
        NativeItemStock[] items = Enumerable.Repeat(new NativeItemStock(0, 0), 198).ToArray();
        items[5] = new(1, 1);
        BattleNativeAction spell = new(2, 2, 1, 2)
        {
            Name = "Offensive spell",
            MagicId = 2,
            AttackType = 2,
            Power = 32,
            HitCount = 1,
            TargetFlags = 0x40,
            AttackFlags = 1,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = null,
            StatusAttack = 0,
            Statuses0 = 0,
            Statuses1 = 0,
            Hit = null,
            Critical = null,
            PowerModifier = null,
            LevelModifier = null,
            RawRecord = [.. new byte[60]],
            SupplementalRecord = []
        };
        BattleNativeAction attack = spell with { Command = 1, ActionId = 0, KernelSection = 4, Name = "Attack", MagicId = 0, AttackType = 1, TargetFlags = 0x50, AttackFlags = 0, Hit = 255 };
        BattleNativeAction potion = spell with { Command = 4, ActionId = 1, KernelSection = 7, Name = "Potion", MagicId = 1, AttackType = 4, TargetFlags = 0x10, AttackFlags = 2, RawRecord = [.. new byte[24]] };
        return CreateHosted(new BattleDefinition
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            Name = "Compelled action component",
            NativeFieldBattleRules = 0,
            NativeMessageSpeed = 1,
            NativeGlobalMessages = Enumerable.Range(0, 101).Select(index => (string?)$"Message{index}").ToArray(),
            NativeActions = [spell, potion],
            NativeItemInventory = items,
            ActionDefinitions = [new(BattleAbility.Item, 1, "Potion", BattleActionEffect.Native, 20, true) { NativeAction = potion }, new(BattleAbility.Magic, 2, "Offensive spell", BattleActionEffect.Native, 32, false) { NativeAction = spell }],
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, ModelId = 1, MaximumHp = 500, CurrentHp = 500, InitialAtb = BattleSession.AtbMaximum, NativeMagicInventory = magic, NativeAttack = attack, NativeCommandSlots = magicOnly ? ImmutableArray.Create<byte>(2, 2, 2, 2) : ImmutableArray.Create<byte>(1, 0, 0, 0), NativeStatus0 = saved, NativeStatus1 = transient, Abilities = [BattleAbility.Attack, BattleAbility.Item, BattleAbility.Magic] },
                new() { Id = "enemy", Name = "Enemy", ModelId = 2, MaximumHp = 500, CurrentHp = 500 }
            ]
        });
    }
}
