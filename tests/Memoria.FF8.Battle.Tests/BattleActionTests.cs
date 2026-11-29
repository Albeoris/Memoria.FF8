using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

public sealed class BattleActionTests
{
    [Fact]
    public void MagicConsumesOwnedStockAndRestoresAcrossWindup()
    {
        BattleSession session = Create();
        session.QueueAction("party", "enemy", BattleAbility.Magic, 1);
        Assert.Equal(2, session.Combatants[0].MagicStocks.Single(stock => stock.Id == 1).Count);
        session.Tick();
        BattleSession restored = session.ForkForContinuation();
        session = NativeBattleLogicalTestFixture.PrepareAction(session);
        restored = NativeBattleLogicalTestFixture.PrepareAction(restored);
        Assert.Equal(1, session.Combatants[0].MagicStocks.Single(stock => stock.Id == 1).Count);
        Assert.Equal(252, session.Combatants[1].CurrentHp);
        Assert.Equal(JsonSerializer.Serialize(session.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void ItemHealingUsesInstalledPowerTimesFiftyAndCannotOverspend()
    {
        BattleSession session = Create();
        session.QueueAction("party", "party", BattleAbility.Item, 1);
        Assert.Empty(session.Items);
        for (int callback = 0; callback < 25 && session.Combatants[0].IsBusy; callback++)
        {
            session.Tick();
        }
        Assert.False(session.Combatants[0].IsBusy);
        Assert.Equal(250, session.Combatants[0].CurrentHp);
        Assert.Contains(session.Events, entry => entry.Kind == "Healing" && entry.Amount == 200);
        session.Combatants[0].Atb = BattleSession.AtbMaximum;
        Assert.True(session.CanChoosePlayerCommand("party"));
        Assert.Throws<InvalidOperationException>(() => session.QueueAction("party", "party", BattleAbility.Item, 1));
    }

    [Fact]
    public void DrawStockUsesEnemyPairAndPersistsItsRandomStream()
    {
        BattleSession session = Create();
        session.QueueAction("party", "enemy", BattleAbility.Draw, 1);
        session.Tick();
        BattleSession restored = session.ForkForContinuation();
        session = NativeBattleLogicalTestFixture.PrepareAction(session);
        restored = NativeBattleLogicalTestFixture.PrepareAction(restored);
        Assert.InRange(session.Combatants[0].MagicStocks.Single(stock => stock.Id == 1).Count, 3, 11);
        var stock = Assert.Single(NativeBattleLogicalTestFixture.ReadPreparedOperations(session).OfType<BattleSession.ExpandedHostedInvocation>());
        Assert.True(stock.Command.NativeDraw!.Added > 0);
        Assert.Equal("enemy", Assert.Single(stock.Contacts).RecipientId);
        Assert.Equal(JsonSerializer.Serialize(session.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void DrawCastDoesNotConsumeOrStockMagic()
    {
        BattleSession session = Create();
        session.QueueAction("party", "enemy", BattleAbility.Draw, 1, true, drawCastTargetId: "enemy");
        session = Prepare(session);
        Assert.Equal(2, session.Combatants[0].MagicStocks.Single(stock => stock.Id == 1).Count);
        Assert.Equal(105, session.Combatants[1].CurrentHp);
    }

    [Fact]
    public void SummonRequiresJunctionAndHitsAllLivingOpponents()
    {
        BattleSession session = Create();
        Assert.Throws<InvalidOperationException>(() => session.QueueAction("party", "enemy", BattleAbility.GuardianForce, 2));
        session.QueueAction("party", "enemy", BattleAbility.GuardianForce, 1);
        session = Prepare(session);
        var contacts = NativeBattleLogicalTestFixture.ResolveGuardianContacts(session);
        Assert.Equal(new[] { "enemy", "enemy2" }, contacts.Select(contact => contact.RecipientId));
        Assert.All(contacts, contact => Assert.True(contact.Contact.Amount6 > 0));
        Assert.All(session.Combatants.Where(actor => !actor.IsPlayer), actor => Assert.True(actor.CurrentHp < 500));
    }

    [Fact]
    public void UnsupportedActionAndInvalidTargetLeaveAllOwnedStateUnchanged()
    {
        BattleSession session = Create();
        string before = JsonSerializer.Serialize(session.Capture());
        Assert.Throws<NotSupportedException>(() => session.QueueAction("party", "enemy", BattleAbility.Magic, 99));
        Assert.Throws<InvalidOperationException>(() => session.QueueAction("party", "fallen", BattleAbility.Item, 1));
        Assert.Equal(before, JsonSerializer.Serialize(session.Capture()));
    }

    [Fact]
    public void SingleTargetItemRetainsTheSelectedLivingOpponent()
    {
        BattleSession session = Create(potionTargets: 0x50);
        session.QueueAction("party", "enemy", BattleAbility.Item, 1);
        BattleAttackCommand command = Assert.Single(session.QueuedActions);
        Assert.Equal("enemy", command.TargetId);
        Assert.Equal(BattleAbility.Item, command.Ability);
        Assert.Equal(0, session.Combatants[0].Atb);
        Assert.True(session.Combatants[0].IsBusy);
    }

    [Fact]
    public void RevivalAcceptsDefeatedAllyThroughQueueSnapshotAndDispatch()
    {
        BattleSession session = Create();
        session.QueueAction("party", "fallen", BattleAbility.Magic, 24);
        BattleSession restored = session.ForkForContinuation();
        restored = Prepare(restored);
        Assert.Equal(12, restored.Combatants[3].CurrentHp);
        Assert.Contains(restored.Events, entry => entry.Kind == "Healing" && entry.TargetId == "fallen");
    }

    private static BattleSession Create(byte potionTargets = 0x10)
    {
        BattleNativeAction fire = Action(2, 1, 1, 2, 20, 0x50);
        BattleNativeAction life = Action(2, 24, 1, 5, 0, 0x11);
        BattleNativeAction potion = Action(4, 1, 7, 4, 4, potionTargets);
        BattleNativeAction diamondDust = Action(254, 65, 2, 11, 40, 0x48);
        BattleNativeAction hellFire = Action(254, 66, 2, 11, 45, 0x48);
        return BattleTurnClockTestFixture.Create(new BattleDefinition
        {
            Name = "Owned action stocks",
            NativeActions = [fire, life, potion, diamondDust, hellFire],
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values.SetItem(4, 0),
            NativeFieldBattleRules = 0,
            NativeKnownMagic = new(NativeInputConfiguration.OriginalInitHash, [0, 0]),
            NativeBattleUiRandom = new(123),
            GuardianForces = [new(1, 100, 100), new(2, 100, 100)],
            Combatants =
            [
                new() { Id = "party", Name = "Squall", IsPlayer = true, MaximumHp = 500, CurrentHp = 50, InitialAtb = BattleSession.AtbMaximum, Speed = 1, Magic = 30, Level = 10, EquipmentIds = [1], GuardianForceCompatibility = new ushort[16], Abilities = Enum.GetValues<BattleAbility>(), MagicStocks = [new(1, 2), new(24, 1), new(35, 1)] },
                new() { Id = "enemy", Name = "Enemy", MaximumHp = 500, CurrentHp = 500, Speed = 1, Defense = 10, Level = 5, NativeDrawSlots = [new(1, 0), new(0, 0), new(0, 0), new(0, 0)] },
                new() { Id = "enemy2", Name = "Enemy 2", MaximumHp = 500, CurrentHp = 500, Speed = 1, Defense = 10 },
                new() { Id = "fallen", Name = "Ally", IsPlayer = true, MaximumHp = 100, CurrentHp = 0, NativeStatus0 = 1 }
            ],
            Items = [new(1, 1)],
            ActionDefinitions =
            [
                new(BattleAbility.Magic, 1, "Fire", BattleActionEffect.Native, 20, false) { NativeAction = fire },
                new(BattleAbility.Magic, 24, "Life", BattleActionEffect.Native, 0, true) { NativeAction = life },
                new(BattleAbility.Magic, 35, "Haste", BattleActionEffect.Status, 0, true, Statuses: [BattleStatusKind.Haste]),
                new(BattleAbility.Item, 1, "Potion", BattleActionEffect.Native, 4, (potionTargets & 0x40) == 0) { NativeAction = potion },
                new(BattleAbility.GuardianForce, 1, "Diamond Dust", BattleActionEffect.Native, 40, false, true) { NativeAction = diamondDust, NativeGuardianBoostAvailable = false },
                new(BattleAbility.GuardianForce, 2, "Hell Fire", BattleActionEffect.Native, 45, false, true) { NativeAction = hellFire, NativeGuardianBoostAvailable = false }
            ]
        }, BattleAtbMode.TurnBased);
    }

    private static BattleNativeAction Action(byte command, ushort id, int section, byte type, byte power, byte targetFlags)
    {
        int index = section == 2 ? id - 64 : id;
        int length = section == 2 ? 132 : section == 1 ? 60 : 24;
        return new(command, id, section, index)
        {
            MagicId = 0,
            AttackType = type,
            Power = power,
            HitCount = 1,
            TargetFlags = targetFlags,
            AttackFlags = type == 5 ? (byte)2 : (byte)1,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = null,
            Hit = null,
            Critical = null,
            PowerModifier = null,
            LevelModifier = null,
            StatusAttack = 0,
            Statuses0 = 0,
            Statuses1 = 0,
            RawRecord = [.. Enumerable.Repeat((byte)100, length)],
            SupplementalRecord = []
        };
    }

    private static BattleSession Prepare(BattleSession session)
    {
        for (int callback = 0; callback < 25 && session.ActiveAction is null; callback++)
        {
            session.Tick();
        }
        return NativeBattleLogicalTestFixture.PrepareAction(session);
    }
}
