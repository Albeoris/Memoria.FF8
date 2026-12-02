using System.Collections.Immutable;
using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleAiContactTests
{
    [Theory]
    [InlineData(2, 54, 200, 0x48, 0x23)]
    [InlineData(8, 72, 150, 0, 0x81)]
    public void PureEnemyEjectionUsesSelectedChanceAndPresentsZeroDamage(byte command, ushort id, byte chance, byte flags, byte attackFlags)
    {
        int section = command == 2 ? 1 : 3;
        BattleNativeAction action = new(command, id, section, id)
        {
            Name = "Eject", MagicId = 0, AttackType = 2, Power = 0, HitCount = 1, TargetFlags = flags, AttackFlags = attackFlags, DamagePresentation = 0, Element = 0, ElementPercent = 0,
            StatusAttack = chance, Statuses0 = 0, Statuses1 = 0x10000, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[command == 2 ? 60 : 20]], SupplementalRecord = []
        };
        NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
        abilities[0] = new(command, 11, id);
        NativeBattleAiDefinition ai = new([[0], [4, 201, 12, 0, 0], [0], [0], [0]], abilities, 0, []);
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(ai, [action], 0));
        if (command == 2)
        {
            Assert.True(ExpandedBattleActionRules.SupportsDrawnEnemyMagic(action));
        }
        Assert.False(NativeBattleExpandedAi.SupportsAction(action with { Power = 1 }));

        BattleSession battle = CreateHosted(new()
        {
            NativeActions = [action],
            Combatants = [
                new() { Id = "party", Name = "Party", IsPlayer = true, CurrentHp = 1000, MaximumHp = 1000, NativeDeathCount = 0, NativeStatusResistances = new byte[40] },
                new() { Id = "enemy", Name = "Enemy", InitialAtb = BattleSession.AtbMaximum, CurrentHp = 500, MaximumHp = 500, Magic = 100, NativeCombatantFlags = 0x10, NativeAi = ai }
            ]
        }, BattleAtbMode.Normal);
        BattleSession restored = battle.ForkForContinuation();
        NativeBattleContactPacket contact = ReadPublishedContact(battle);
        Assert.Equal(contact, ReadPublishedContact(restored));
        BattleCombatant recipient = battle.Combatants[0];
        Assert.Equal(0, contact.Primary.PresentedAmount);
        Assert.True(recipient.IsEjected);
        Assert.Equal(0, recipient.CurrentHp);
        DetachedExpandedAiFixture.AssertSameContinuation(battle, restored);
    }

    [Fact]
    public void EnemyFullLifeUsesTheAiSelectedZombieAndDoesNotRetargetAnUnaffectedActor()
    {
        BattleNativeAction action = new(2, 25, 1, 25)
        {
            Name = "Full-Life", MagicId = 0, AttackType = 6, Power = 0, HitCount = 1, TargetFlags = 0x15, AttackFlags = 0xF1, DamagePresentation = 0, Element = 0, ElementPercent = 0,
            StatusAttack = 254, Statuses0 = 1, Statuses1 = 0, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
        abilities[9] = new(2, 11, 25);
        NativeBattleAiDefinition ai = new([[0], [38, 0, 200, 0, 6, 12, 9, 0], [0], [0], [0]], abilities, 0, []);
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(ai, [action], 0));
        BattleSession battle = CreateHosted(new()
        {
            NativeActions = [action],
            NativeFieldBattleRules = 0,
            Combatants = [
                new() { Id = "clean", Name = "Clean", IsPlayer = true, CurrentHp = 1000, MaximumHp = 1000, NativeStatusResistances = new byte[40] },
                new() { Id = "zombie", Name = "Zombie", IsPlayer = true, CurrentHp = 1000, MaximumHp = 1000, NativeStatus0 = 0x40, NativeDeathCount = 0, NativeStatusResistances = new byte[40] },
                new() { Id = "enemy", Name = "Enemy", InitialAtb = BattleSession.AtbMaximum, CurrentHp = 500, MaximumHp = 500, Magic = 100, NativeCombatantFlags = 0x10, NativeAi = ai }
            ]
        }, BattleAtbMode.Normal);
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(ReadPublishedContact(battle), ReadPublishedContact(restored));
        Assert.Equal(0, battle.Combatants.Single(actor => actor.Id == "zombie").CurrentHp);
        Assert.Equal(1000, battle.Combatants.Single(actor => actor.Id == "clean").CurrentHp);
        DetachedExpandedAiFixture.AssertSameContinuation(battle, restored);
    }

    [Theory]
    [InlineData(0, 0x40, 0, 0, 200)]
    [InlineData(0, 0x20, 0, 0, 200)]
    [InlineData(66, 0, 8, 128, 201)]
    [InlineData(68, 0x1000000, 0, 1, 201)]
    public void EnemyItemUsesItsTypedContactAndNativeStatusOwner(byte power, uint battleStatus, ushort savedStatus, byte element, byte selector)
    {
        const ushort itemId = 11;
        NativeBattleAiAbility[] abilities = new NativeBattleAiAbility[48];
        Array.Fill(abilities, new(0, 0, 0));
        abilities[0] = new(4, 1, itemId);
        NativeBattleAiDefinition ai = new([[0], [4, selector, 12, 0, 0], [0], [0], [0]], abilities, 0, []);
        BattleNativeAction item = new(4, itemId, 7, itemId)
        {
            Name = "Fixture item", MagicId = 0, AttackType = 2, Power = power, HitCount = 1, TargetFlags = power == 0 ? (byte)0x04 : (byte)0x54,
            AttackFlags = power == 0 ? (byte)0xA2 : (byte)0xA1, DamagePresentation = 0, Element = element, ElementPercent = null,
            StatusAttack = power == 0 ? (byte)254 : (byte)200, Statuses0 = savedStatus, Statuses1 = battleStatus, Hit = 255,
            Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[24]], SupplementalRecord = []
        };
        Assert.True(NativeBattleExpandedAi.SupportsAction(item));
        Assert.False(NativeBattleExpandedAi.SupportsAction(item with { TargetFlags = 0x05 }));
        Assert.False(NativeBattleExpandedAi.SupportsAction(item with { Statuses1 = 0x10000 }));
        BattleSession battle = CreateHosted(new()
        {
            NativeActions = [item],
            NativeStatusRules = new(0, [.. Enumerable.Repeat((byte)99, 14)]),
            Combatants = [
                new() { Id = "party", Name = "Party", IsPlayer = true, CurrentHp = 10000, MaximumHp = 10000, NativeDeathCount = 0, NativeStatusResistances = new byte[40] },
                new() { Id = "enemy", Name = "Enemy", InitialAtb = BattleSession.AtbMaximum, CurrentHp = 500, MaximumHp = 500, Magic = 36,
                    NativeCombatantFlags = 0x10, NativeAi = ai, NativeStatusResistances = new byte[40] }]
        }, BattleAtbMode.Normal);
        BattleSession restored = battle.ForkForContinuation();
        NativeBattleContactPacket contact = ReadPublishedContact(battle);
        Assert.Equal(contact, ReadPublishedContact(restored));
        BattleCombatant recipient = battle.Combatants[power == 0 ? 1 : 0];
        Assert.Equal(battleStatus, recipient.NativeStatus1 & battleStatus);
        Assert.Equal(savedStatus, recipient.NativeStatus0 & savedStatus);
        if (power == 0)
        {
            Assert.Equal(0, contact.Primary.PresentedAmount);
            Assert.Equal(500, recipient.CurrentHp);
        }
        else
        {
            Assert.True(contact.Primary.PresentedAmount > 0);
            Assert.InRange(recipient.CurrentHp, 1, 9999);
        }
        DetachedExpandedAiFixture.AssertSameContinuation(battle, restored);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 2, 7)]
    public void Self_contact_inherits_callback_bank_and_only_turns_enter_immediate_reaction(int stage, byte lane, uint expectedVariable)
    {
        byte[][] scripts = [[0], [0], [0], [0], [14, 220, 7, 9, 18, 0]];
        scripts[stage] = [4, 200, 7, 1, 6, 0];
        NativeBattleAiDefinition ai = new(scripts, Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleNativeAction native = new(8, 1, 3, 1)
        {
            MagicId = 0, AttackType = 27, Power = 1, HitCount = 1, TargetFlags = 0, AttackFlags = 3, DamagePresentation = 0, Element = 0, ElementPercent = 0,
            StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 0, Critical = 0, PowerModifier = 0, LevelModifier = 0, RawRecord = new byte[20].ToImmutableArray(), SupplementalRecord = []
        };
        BattleSession battle = CreateHosted(new()
        {
            NativeActions = [native],
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true },
                new() { Id = "enemy", Name = "Enemy", InitialAtb = BattleSession.AtbMaximum, MaximumHp = 1000, CurrentHp = 1000, NativeCombatantFlags = 0x10, NativeAi = ai }
            ]
        }, BattleAtbMode.Normal);
        BattleSession restored = battle.ForkForContinuation();
        NativeBattleContactPacket contact = ReadPublishedContact(battle);
        Assert.Equal(contact, ReadPublishedContact(restored));
        BattleSnapshot snapshot = battle.Capture();
        Assert.Equal(lane, snapshot.NativeActionScratch!.EventLane);
        Assert.Equal(expectedVariable, snapshot.Combatants[1].NativeParticipant!.Variables[0]);
        Assert.Equal(stage == 1 ? (byte)18 : (byte)5, contact.Primary.Sequence);
        Assert.Equal(JsonSerializer.Serialize(snapshot), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void CallbackFourOpcodeNineChangesTheActualContactPacketAndRestoresBeforeTheHit()
    {
        NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
        NativeBattleAiDefinition ai = new([[0], [0], [0], [0], [9, 18, 0]], abilities, 0, []);
        BattleNativeAction spell = new(2, 1, 1, 0)
        {
            MagicId = 0, AttackType = 27, Power = 1, HitCount = 1, TargetFlags = 0x50, AttackFlags = 0, DamagePresentation = 0, Element = 0, ElementPercent = 0,
            StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 0, Critical = 0, PowerModifier = 0, LevelModifier = 0, RawRecord = new byte[60].ToImmutableArray(), SupplementalRecord = []
        };
        BattleSession battle = CreateHosted(new()
        {
            NativeActions = [spell],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Hit", BattleActionEffect.Native, 1, false) { NativeAction = spell }],
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Magic], MagicStocks = [new(1, 1)] },
                new() { Id = "enemy", Name = "Enemy", MaximumHp = 1000, CurrentHp = 1000, NativeCombatantFlags = 0x10, NativeAi = ai }
            ]
        });
        BattleSession restored = battle.ForkForContinuation();
        battle.QueueAction("party", "enemy", BattleAbility.Magic, 1);
        restored.QueueAction("party", "enemy", BattleAbility.Magic, 1);
        NativeBattleContactPacket contact = ReadPublishedContact(battle);
        Assert.Equal((byte)18, contact.Primary.Sequence);
        Assert.Equal(contact, ReadPublishedContact(restored));
        Assert.Equal(900, battle.Combatants[1].CurrentHp);

        StepHosted(battle);
        StepHosted(restored);

        Assert.Single(battle.Events, entry => entry.Kind == "NativeDamagePresentation");
        Assert.Equal(900, battle.Combatants[1].CurrentHp);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    private static NativeBattleContactPacket ReadPublishedContact(BattleSession battle)
    {
        for (int frame = 0; frame < 20 && battle.Presentation!.NativeActionPackets.ActionCount == 0; frame++)
        {
            StepHosted(battle);
        }
        NativeBattleActionPacketsState packets = battle.Presentation!.NativeActionPackets;
        Assert.Equal((byte)1, packets.ActionCount);
        return Assert.Single(packets.ReadHeaderContacts(new BattleActionHeaderReference(0)));
    }
}
