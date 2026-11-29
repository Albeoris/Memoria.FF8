using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class StrategicBattleResourceLimitsTests
{
    [Fact]
    public void DrawCastReservesTheSpellForItsOwnActorButStockDoesNot()
    {
        BattleSession battle = Prepare();
        battle.QueueAction("party-0", "enemy-0", BattleAbility.Draw, 1, drawCast: true, drawCastTargetId: "enemy-0");
        battle.QueueAction("party-1", "enemy-0", BattleAbility.Draw, 1);
        BattleSession continued = BattleSession.Restore(battle.Capture());

        Assert.False(continued.CanUseStrategicResource("party-0", BattleAbility.Magic, 1));
        Assert.True(continued.CanUseStrategicResource("party-1", BattleAbility.Magic, 1));
        Assert.False(continued.CanUseStrategicResource("party-0", BattleAbility.LimitBreak, (16 << 16) | 1));
        Assert.True(continued.CanUseStrategicResource("party-0", BattleAbility.Item, 1));
        Assert.True(continued.CanUseStrategicResource("party-0", BattleAbility.GuardianForce, 1));
    }

    [Theory]
    [InlineData(BattleAbility.Magic, 1)]
    [InlineData(BattleAbility.Item, 1)]
    [InlineData(BattleAbility.GuardianForce, 1)]
    [InlineData(BattleAbility.Item, 101)]
    public void SavedUseAppliesOnlyToTheSameCharacterResourceAndBattle(BattleAbility ability, int action)
    {
        BattleSession battle = Prepare();
        BattleSnapshot snapshot = battle.Capture() with { StrategicActionUses = ImmutableHashSet.Create(new BattleStrategicActionUse("party-0", ability, action)) };
        BattleSession continued = BattleSession.Restore(snapshot).ForkForContinuation();

        Assert.False(continued.CanUseStrategicResource("party-0", ability, action));
        Assert.True(continued.CanUseStrategicResource("party-0", ability, action + 1));
        Assert.True(continued.CanUseStrategicResource("party-1", ability, action));
        Assert.True(Prepare().CanUseStrategicResource("party-0", ability, action));
        if (ability == BattleAbility.Item && action == 101)
        {
            Assert.False(continued.CanUseStrategicResource("party-0", BattleAbility.LimitBreak, 14 << 16));
            Assert.True(continued.CanUseStrategicResource("party-0", BattleAbility.LimitBreak, (14 << 16) | 1));
        }
    }

    [Fact]
    public void ScanUsesTheOtherAvailableCasterAndNeverWaitsForASpentCaster()
    {
        BattleSession battle = Prepare();
        BattleStrategicActionUse first = new("party-0", BattleAbility.Magic, 50);
        BattleStrategicActionUse second = new("party-1", BattleAbility.Magic, 50);
        BattleSnapshot snapshot = battle.Capture();
        BattleSession oneCaster = BattleSession.Restore(snapshot with { StrategicActionUses = ImmutableHashSet.Create(first) });
        Bind(oneCaster);
        BattleInput scan = oneCaster.PlanStrategicAutoPlayInput(null);
        Assert.Equal((BattleInputKind.Action, "party-1", BattleAbility.Magic, 50), (scan.Kind, scan.ActorId, scan.Ability, scan.ActionId));

        BattleSession allSpent = BattleSession.Restore(snapshot with { StrategicActionUses = ImmutableHashSet.Create(first, second, first with { ActionId = 1 }, second with { ActionId = 1 }) });
        Bind(allSpent);
        BattleInput fallback = allSpent.PlanStrategicAutoPlayInput(null);

        Assert.Equal(BattleInputKind.Action, fallback.Kind);
        Assert.Equal(BattleAbility.Attack, fallback.Ability);
        Assert.Equal(1, allSpent.ReadStrategicAutoPlayProgress().UncoveredScanTypes);
        Assert.False(allSpent.Capture().NativeScannedModels!.Contains(16));
    }

    private static BattleSession Prepare()
    {
        BattleNativeAction cast = NativeAction(2, 1, 1, 1, 2, 10, "Fire");
        BattleNativeAction scan = NativeAction(2, 50, 1, 40, 12, 0, "Scan");
        BattleNativeAction attack = NativeAction(1, 0, 5, 0, 0, 20, "Attack");
        BattleDefinition definition = new()
        {
            EncounterId = 142,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeScannedModels = new(NativeInputConfiguration.OriginalInitHash, [0, 0, 0, 0, 0]),
            NativeKnownMagic = new(NativeInputConfiguration.OriginalInitHash, [0, 0]),
            NativeActions = [cast, scan, attack],
            ActionDefinitions =
            [
                new(BattleAbility.Magic, 1, "Fire", BattleActionEffect.Native, 0, false, DrawResist: 0) { NativeAction = cast },
                new(BattleAbility.Magic, 50, "Scan", BattleActionEffect.Scan, 0, false) { NativeAction = scan }
            ],
            Combatants =
            [
                Ally("party-0"), Ally("party-1"),
                new() { Id = "enemy-0", Name = "Monster", ModelId = 16, Level = 7, NativeDrawSlots = [new(1, 0), new(0, 0), new(0, 0), new(0, 0)] }
            ]
        };
        BattleSession battle = new(definition, BattleAtbMode.Normal);
        Bind(battle);
        return battle;

        BattleCombatantDefinition Ally(string id)
        {
            return new()
            {
                Id = id, Name = id, IsPlayer = true, Level = 7, Magic = 12, InitialAtb = BattleSession.AtbMaximum, NativeAttack = attack,
                Abilities = [BattleAbility.Attack, BattleAbility.Magic, BattleAbility.Draw], MagicStocks = [new(1, 100), new(50, 3)]
            };
        }
    }

    private static BattleNativeAction NativeAction(byte command, ushort action, int section, ushort effect, byte type, byte power, string name)
    {
        return new(command, action, section, action)
        {
            Name = name, MagicId = effect, AttackType = type, Power = power, HitCount = 1, TargetFlags = 0x50,
            AttackFlags = 1, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0,
            Statuses1 = 0, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
    }

    private static void Bind(BattleSession battle)
    {
        var (roster, aliases) = battle.ReadBattlePresentationPacketBindings();
        NativeBattleGraphicsState graphics = NativeBattleHostedTestFixture.Graphics(roster, aliases, _ => new(0));
        NativeBattleHostedTestFixture.BindProcess(battle, graphics with { EntryReady = true, UiServices = NativeBattleUiServices.Initialize() });
    }
}
