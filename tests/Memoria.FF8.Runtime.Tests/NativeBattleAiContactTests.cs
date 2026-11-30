using System.Collections.Immutable;
using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleAiContactTests
{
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
