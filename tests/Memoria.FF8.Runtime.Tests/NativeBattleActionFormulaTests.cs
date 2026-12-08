using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleActionFormulaTests
{
    [Theory]
    [InlineData(2, 28, 0)]
    [InlineData(8, 380, 48)]
    public void MagicContactUsesShellBeforeRemovingSelectedBuffs(byte command, ushort id, byte power)
    {
        const uint shell = 0x40;
        const uint protect = 0x20;
        const uint unrelated = 0x2;
        BattleNativeAction authored = new(command, id, command == 2 ? 1 : 3, id)
        {
            MagicId = 0, AttackType = 37, Power = power, HitCount = 1, TargetFlags = command == 2 ? (byte)0x54 : null,
            AttackFlags = 0x61, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 254, Statuses0 = 0,
            Statuses1 = shell | protect, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null,
            RawRecord = [.. new byte[command == 2 ? 60 : 20]], SupplementalRecord = []
        };
        Assert.False(NativeBattleExpandedAi.SupportsAction(authored));
        BattleNativeAction dispelling = authored with { Formula = new(BattleActionDamageFormula.Magic, BattleActionStatusOperation.Remove) };
        Assert.True(NativeBattleExpandedAi.SupportsAction(dispelling));
        BattleSession stock = CreateBattle(authored with { AttackType = 2, Statuses1 = 0 });
        BattleSession selected = CreateBattle(dispelling);
        BattleSession restored = selected.ForkForContinuation();
        NativeBattleContactPacket normal = FirstContact(stock);
        NativeBattleContactPacket modified = FirstContact(selected);
        Assert.Equal(modified, FirstContact(restored));
        Assert.Equal(normal.Primary.PresentedAmount, modified.Primary.PresentedAmount);
        Assert.Equal(power > 0, modified.Primary.PresentedAmount > 0);
        Assert.Equal(stock.Combatants[0].CurrentHp, selected.Combatants[0].CurrentHp);
        Assert.Equal(shell | protect | unrelated, stock.Combatants[0].NativeStatus1 & (shell | protect | unrelated));
        Assert.Equal(protect | unrelated, selected.Combatants[0].NativeStatus1 & (shell | protect | unrelated));
        Assert.Equal(stock.Capture().Random!.Indexes.ToArray(), selected.Capture().Random!.Indexes.ToArray());
        StepHosted(selected);
        StepHosted(restored);
        Assert.Equal(JsonSerializer.Serialize(selected.Capture()), JsonSerializer.Serialize(restored.Capture()));

        BattleSession CreateBattle(BattleNativeAction action)
        {
            NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
            abilities[0] = new(command, 1, id);
            BattleSession battle = CreateHosted(new()
            {
                NativeActions = [action],
                Combatants = [
                    new() { Id = "target", Name = "Target", IsPlayer = true, CurrentHp = 10000, MaximumHp = 10000, NativeStatus1 = shell | protect | unrelated },
                    new() { Id = "caster", Name = "Caster", CurrentHp = 1000, MaximumHp = 1000, Magic = 36, InitialAtb = BattleSession.AtbMaximum, NativeCombatantFlags = 0x10,
                        NativeAi = new([[0], [4, 201, 12, 0, 0], [0], [0], [0]], abilities, 0, []) }
                ]
            }, BattleAtbMode.Normal);
            battle.Combatants[0].NativeStatusTimers[6] = 100;
            return battle;
        }
    }

    [Theory]
    [InlineData(10000, 22)]
    [InlineData(9999, 22)]
    [InlineData(9500, 23)]
    [InlineData(5500, 31)]
    [InlineData(1001, 39)]
    [InlineData(1000, 40)]
    [InlineData(1, 40)]
    public void EmptyDispatchCanUseRecipientHealthAtMagicContact(int currentHp, byte expectedPower)
    {
        BattleNativeAction source = new(8, 11, 3, 11)
        {
            MagicId = 0, AttackType = 30, Power = 22, HitCount = 1, TargetFlags = null, AttackFlags = 0x61, DamagePresentation = 0,
            Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null,
            RawRecord = [.. new byte[20]], SupplementalRecord = []
        };
        BattleTargetMissingHpPower curve = new(18, 90);
        Assert.Equal(expectedPower - source.Power, curve.Bonus(currentHp, 10000));
        BattleSession comparison = Create(source with { AttackType = 2, Power = expectedPower });
        BattleSession selected = Create(source with { Formula = new(BattleActionDamageFormula.Magic, BattleActionStatusOperation.Apply) { TargetMissingHpPower = curve } });
        BattleSession restored = selected.ForkForContinuation();
        NativeBattleContactPacket expected = FirstContact(comparison);
        NativeBattleContactPacket actual = FirstContact(selected);
        Assert.True(actual.Primary.PresentedAmount > 0);
        Assert.Equal(expected.Primary.PresentedAmount, actual.Primary.PresentedAmount);
        Assert.Equal(actual, FirstContact(restored));
        Assert.Equal(comparison.Capture().Random!.Indexes.ToArray(), selected.Capture().Random!.Indexes.ToArray());
        Assert.Equal(0, FirstContact(Create(source)).Primary.PresentedAmount);

        BattleSession Create(BattleNativeAction action)
        {
            NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
            abilities[0] = new(8, 1, action.ActionId);
            return CreateHosted(new()
            {
                NativeActions = [action],
                Combatants = [
                    new() { Id = "target", Name = "Target", IsPlayer = true, CurrentHp = currentHp, MaximumHp = 10000, NativeDeathCount = 0 },
                    new() { Id = "caster", Name = "Caster", CurrentHp = 32, MaximumHp = 3000, Magic = 36, InitialAtb = BattleSession.AtbMaximum,
                        NativeCombatantFlags = 0x10, NativeAi = new([[0], [4, 201, 12, 0, 0], [0], [0], [0]], abilities, 0, []) }
                ]
            }, BattleAtbMode.Normal);
        }
    }

    private static NativeBattleContactPacket FirstContact(BattleSession battle)
    {
        for (int callback = 0; callback < 20 && battle.Presentation!.NativeActionPackets.ActionCount == 0; callback++)
        {
            StepHosted(battle);
        }
        return Assert.Single(battle.Presentation!.NativeActionPackets.ReadHeaderContacts(new BattleActionHeaderReference(0)));
    }
}
