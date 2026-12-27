using System.Collections.Immutable;
using Memoria.Battle;
using static Memoria.FF8.Runtime.Tests.DetachedExpandedAiFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class VisitingPartyReplacementTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Reserve_selection_uses_the_visitors_knockout_state(bool residentKnockedOut, bool visitorKnockedOut)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        if (residentKnockedOut)
        {
            vitals.Records[3] = vitals.Records[3] with { HitPoints = new(0, 0), Status = 1 };
        }
        BattleCombatantDefinition reserve = Visitor(3);
        if (visitorKnockedOut)
        {
            reserve = reserve with { CurrentHp = 0, NativeStatus0 = 1 };
        }
        BattleSession battle = new(Definition(vitals, reserve), BattleAtbMode.TurnBased);
        object? row = InvokeBattle(battle, "SelectPartyReplacement", vitals, (byte)0);
        Assert.Equal(visitorKnockedOut ? null : (byte?)3, row);
    }

    [Fact]
    public void Settlement_validates_the_guest_and_leaves_the_residents_knockout_intact()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals.Records[3] = vitals.Records[3] with { HitPoints = new(0, 0), Status = 1 };
        BattleCombatantDefinition visitor = Visitor(3);
        string hash = new('0', 64);
        BattleResult result = new(new("visitor-replacement", 511, hash, SceneKind.Field, 74, 0, hash, null),
            BattleOutcome.Victory, [new(0, 0, 10, 5, 0, 0, []), new(1, 1, 10, 8, 0, 0, []), new(2, 2, 10, 10, 0, 0, []), new(3, 3, 0, 6, 1, 2, []) { MagicPointsAfter = 13 }],
            [], [], [], true, BattleRewardPolicy.DebugNoRewards, [])
        {
            EnemySlotCount = 1,
            PartyOccupancyChanges = [new(BattleRosterSlot.Ally(0), 0, 3, 0)]
        };
        BattleResultOwners owners = Apply(result, visitor);
        Assert.Equal(new byte[] { 3, 1, 2 }, owners.CharacterVitals.CombatParty);
        Assert.Equal(vitals.Records[3].Status, owners.CharacterVitals.Records[3].Status);
        Assert.Equal(vitals.Records[3].HitPoints, owners.CharacterVitals.Records[3].HitPoints);
        Assert.DoesNotContain((byte)3, result.DepartedPartyRows);
        Assert.Throws<InvalidDataException>(() => Apply(result, visitor with { CurrentHp = 0, NativeStatus0 = 1 }));

        BattleResult departed = result with { PartyOccupancyChanges = [.. result.PartyOccupancyChanges, new(BattleRosterSlot.Ally(0), 3, 0, 2)] };
        Assert.Equal((byte)3, Assert.Single(departed.DepartedPartyRows));
        Assert.Equal(vitals.CombatParty, Apply(departed, visitor).CharacterVitals.CombatParty);
        BattleResult reentered = departed with { PartyOccupancyChanges = [.. departed.PartyOccupancyChanges, new(BattleRosterSlot.Ally(1), 1, 3, 0)] };
        Assert.DoesNotContain((byte)3, reentered.DepartedPartyRows);
        Assert.Equal(new byte[] { 0, 3, 2 }, Apply(reentered, visitor).CharacterVitals.CombatParty);
        Assert.Throws<InvalidDataException>(() => Apply(reentered with { PartyOccupancyChanges = reentered.PartyOccupancyChanges.SetItem(1, reentered.PartyOccupancyChanges[1] with { OutgoingStatus = 1 }) }, visitor));

        BattleResultOwners Apply(BattleResult receipt, BattleCombatantDefinition guest)
        {
            return Settle(receipt, vitals, Definition(vitals, guest));
        }
    }

    [Fact]
    public void Weapon_debits_require_an_actual_participant_even_if_the_thrower_later_left_battle()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        BattleCombatantDefinition reserve = Visitor(3) with { Techniques = [Throw()] };
        BattleDefinition battle = Definition(vitals, Visitor(0), reserve);
        BattleResult result = WithWeaponDebit(1);
        Assert.Throws<InvalidDataException>(() => Settle(result, vitals, battle));

        BattleResult replaced = result with
        {
            Party = [.. result.Party, new(3, 3, 10, 6, 0, 2, []) { MagicPointsAfter = 20 }],
            PartyOccupancyChanges = [new(BattleRosterSlot.Ally(0), 0, 3, 2), new(BattleRosterSlot.Ally(0), 3, 0, 2)]
        };
        Assert.Equal(vitals.CombatParty, Settle(replaced, vitals, battle).CharacterVitals.CombatParty);
        Assert.Throws<InvalidDataException>(() => Settle(replaced with { TechniqueDebits = ImmutableDictionary<int, int>.Empty.Add(4, 1) }, vitals, battle));
    }

    [Fact]
    public void Two_visitors_cannot_multiply_the_shared_weapon_stock()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        BattleDefinition battle = Definition(vitals, Visitor(0) with { Techniques = [Throw()] }, Visitor(1) with { Techniques = [Throw()] });
        BattleResult result = WithWeaponDebit(1);
        result.Party[1] = result.Party[1] with { MagicPointsAfter = 20 };
        Assert.Equal(vitals.CombatParty, Settle(result, vitals, battle).CharacterVitals.CombatParty);
        Assert.Throws<InvalidDataException>(() => Settle(result with { TechniqueDebits = result.TechniqueDebits.SetItem(3, 2) }, vitals, battle));
    }

    [Fact]
    public void Weapon_debits_require_declared_positive_quantities()
    {
        Assert.Throws<InvalidDataException>(() => WithWeaponDebit(0).Validate());
        Assert.Throws<InvalidDataException>(() => WithWeaponDebit(-1).Validate());
        Assert.Throws<InvalidDataException>(() => (WithWeaponDebit(1) with { TechniqueDebits = null! }).Validate());
    }

    private static BattleTechnique Throw()
    {
        return new("Weapon", "Throw", new(TargetScope.Single, false, false), _ => 40) { Stock = new(3, 1) };
    }

    private static BattleResult WithWeaponDebit(int count)
    {
        string hash = new('0', 64);
        return new(new("visitor-stock", 511, hash, SceneKind.Field, 74, 0, hash, null),
            BattleOutcome.Victory, [new(0, 0, 10, 6, 0, 2, []) { MagicPointsAfter = 20 }, new(1, 1, 10, 6, 0, 0, []), new(2, 2, 10, 10, 0, 0, [])],
            [], [], [], true, BattleRewardPolicy.DebugNoRewards, [])
        {
            EnemySlotCount = 1,
            TechniqueDebits = ImmutableDictionary<int, int>.Empty.Add(3, count)
        };
    }

    private static BattleResultOwners Settle(BattleResult receipt, NativeCharacterVitals vitals, BattleDefinition definition)
    {
        NativeEconomy economy = new() { Version = 1, Rule = NativeEconomy.InitializationRule, InitOutSha256 = vitals.InitOutSha256, Items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray(), Gil = 0, PastGil = 0, EventBankGil72 = 0, EventBankPastGil76 = 0 };
        return BattleResultProjection.Apply(receipt, vitals, economy, new Dictionary<int, int>(), new Dictionary<int, BattleEnemyRewardDefinition>(), new(vitals.KernelSha256, ImmutableArray.CreateRange(new uint[20])), null, false, admittedBattle: definition);
    }

    [Fact]
    public void Incoming_visitor_does_not_inherit_the_story_rows_vitals_or_loadout()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Stock(MagicSystemFixture.Create(), 3, 1, 25);
        vitals.Records[3] = vitals.Records[3] with { Status = 4, KillCount = 8, GuardianForceCompatibility = new ushort[16] };
        BattleCombatantDefinition source = Visitor(3);
        BattleSession battle = new(Definition(vitals, source), BattleAtbMode.TurnBased);
        BattleCombatant actor = Bind(battle, source, BattleRosterSlot.Ally(3));
        Assert.Equal(source.CurrentHp, actor.CurrentHp);
        Assert.Equal(source.NativeStatus0, actor.NativeStatus0);
        Assert.Equal(source.NativeKillCount, actor.NativeKillCount);
        Assert.Null(actor.GuardianForceCompatibility);
        Assert.All(actor.NativeMagicSlots, stock => Assert.Equal(0, stock.SpellId));
        Assert.Equal(25, battle.MagicVitals!.GetMagicCount(3, 1));
    }

    [Fact]
    public void Ejected_visitor_keeps_their_own_state_through_a_fork_and_reentry()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Stock(MagicSystemFixture.Create(), 0, 1, 25);
        vitals.Records[0] = vitals.Records[0] with { KillCount = 8, GuardianForceCompatibility = new ushort[16] };
        BattleCombatantDefinition source = Visitor(0);
        BattleSession battle = new(Definition(vitals, source), BattleAtbMode.TurnBased);
        var (roster, aliases) = battle.ReadBattlePresentationPacketBindings();
        NativeBattleHostedTestFixture.BindProcess(battle, NativeBattleHostedTestFixture.Graphics(roster, aliases, _ => new(0)) with { UiServices = NativeBattleUiServices.Initialize() });
        InvokeBattle(battle, "InitializeExpandedPartyPresentation");
        BattleCombatant actor = Assert.Single(battle.Combatants, member => member.Id == source.Id);
        actor.CurrentHp = 5;
        actor.NativeStatus0 = 8;
        actor.NativeKillCount = 2;
        actor.SpendTechniquePoints(7);
        actor.RestoreGauge(new(70, true));
        InvokeBattle(battle, "EjectPartyOccupant", actor);
        NativeCharacterVital resident = battle.MagicVitals!.Records[0];
        Assert.Equal(vitals.Records[0].HitPoints, resident.HitPoints);
        Assert.Equal(vitals.Records[0].Status, resident.Status);
        Assert.Equal(vitals.Records[0].KillCount, resident.KillCount);
        Assert.Equal(vitals.Records[0].GuardianForceCompatibility, resident.GuardianForceCompatibility);
        BattleSession fork = BattleSession.Restore(battle.Capture());
        BattleCombatant returned = Bind(fork, source, BattleRosterSlot.Ally(0));
        Assert.Equal(5, returned.CurrentHp);
        Assert.Equal(8, returned.NativeStatus0);
        Assert.Equal(2, returned.NativeKillCount);
        Assert.Equal(13, returned.MagicPoints!.Current);
        Assert.Equal(new CombatGauge(70, true), returned.Gauge);
        Assert.All(returned.NativeMagicSlots, stock => Assert.Equal(0, stock.SpellId));
        Assert.Equal(25, fork.MagicVitals!.GetMagicCount(0, 1));
    }

    private static BattleCombatant Bind(BattleSession battle, BattleCombatantDefinition source, BattleRosterSlot slot)
    {
        BattleCombatant actor = Assert.IsType<BattleCombatant>(InvokeBattle(battle, "AddPartyReplacementActor", source, slot, false));
        InvokeBattle(battle, "InitializePartyReplacementActor", actor, source, battle.MagicVitals!.Records[source.MagicRecordId!.Value]);
        return actor;
    }

    private static BattleDefinition Definition(NativeCharacterVitals vitals, params BattleCombatantDefinition[] visitors)
    {
        ImmutableDictionary<byte, BattleCombatantDefinition> admitted = vitals.CombatParty.ToImmutableDictionary(row => row, Resident).SetItems(visitors.ToDictionary(actor => checked((byte)actor.MagicRecordId!.Value)));
        return new()
        {
            EncounterId = 511,
            MagicVitals = vitals,
            Combatants = [.. vitals.CombatParty.Select(row => admitted[row]), new() { Id = "enemy", Name = "Enemy" }],
            PartyReplacementCandidates = admitted
        };
    }

    private static BattleCombatantDefinition Visitor(byte row)
    {
        return Resident(row) with
        {
            CurrentHp = 6,
            NativeStatus0 = 2,
            MagicPoints = new(20, 20, ImmutableDictionary<int, CombatSpell>.Empty),
            GaugeRules = new(new(90, false), (state, _, _, _, _) => state, (state, _) => state, state => state.Value, state => state)
        };
    }

    private static BattleCombatantDefinition Resident(byte row)
    {
        return new() { Id = $"party-{row}", Name = $"Party {row}", IsPlayer = true, ModelId = row, MagicRecordId = row, CurrentHp = 10, MaximumHp = 10 };
    }
}
