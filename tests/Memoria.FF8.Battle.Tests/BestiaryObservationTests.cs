using System.Collections.Immutable;
using System.Reflection;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

public sealed class BestiaryObservationTests
{
    [Fact]
    public void FinishedBattleReportsEncountersDefeatsMugsDrawsAndScans()
    {
        BattleSession battle = BattleTurnClockTestFixture.Create(
            Actor("party-0", 0, player: true),
            Actor("bug-a", 28),
            Actor("bug-b", 28),
            Actor("bug-c", 28),
            Actor("runner", 40));
        BattleCombatant bugA = battle.Combatants.Single(actor => actor.Id == "bug-a");
        BattleCombatant runner = battle.Combatants.Single(actor => actor.Id == "runner");

        // bug-a and bug-b are defeated; bug-c and the runner leave without a defeat (for example by fleeing).
        Publish(battle, new(1, "Defeated", "party-0", "bug-a", 0, "bug-a is defeated."));
        Publish(battle, new(2, "Defeated", "bug-b", "bug-b", 0, "bug-b is defeated."));
        Publish(battle, new(3, "Draw", "party-0", "bug-a", 3, "Fire") { DrawnMagicId = 1 });
        Publish(battle, new(4, "Draw", "party-0", "bug-b", 0, "Draw failed."));
        Publish(battle, new(5, "Draw", "bug-c", "party-0", 3, "Enemy draw") { DrawnMagicId = 4 });
        bugA.NativeCombatantFlags |= 0x800;
        SetScanKnowledge(battle, new BattleScanKnowledge()
            .Observe(new(BattleObserverSide.Party, runner.Id, "party-0", 6, Affinities()))
            .Observe(new(BattleObserverSide.Enemy, "party-0", bugA.Id, 7, Affinities())));

        BestiaryBattleObservation observed = battle.ObserveBestiary();

        Assert.Equal([28, 40], observed.Encountered);
        Assert.Equal([28, 28], observed.Defeated);
        Assert.Equal([28], observed.Mugged);
        Assert.Equal([new BestiaryDraw(28, 1)], observed.Draws);
        Assert.Equal([40], observed.Scanned);
    }

    [Fact]
    public void QuietBattleStillReportsTheVisibleEnemies()
    {
        BattleSession battle = BattleTurnClockTestFixture.Create(Actor("party-0", 0, player: true), Actor("bug", 28));
        BestiaryBattleObservation observed = battle.ObserveBestiary();
        Assert.Equal([28], observed.Encountered);
        Assert.Empty(observed.Defeated);
        Assert.Empty(observed.Mugged);
        Assert.Empty(observed.Draws);
        Assert.Empty(observed.Scanned);
    }

    [Fact]
    public void DrawEventCarriesItsMagicThroughSnapshots()
    {
        BattleEvent draw = new(3, "Draw", "party-0", "bug-a", 3, "Fire") { DrawnMagicId = 1 };
        string json = System.Text.Json.JsonSerializer.Serialize(draw);
        Assert.Equal(1, System.Text.Json.JsonSerializer.Deserialize<BattleEvent>(json)!.DrawnMagicId);
        Assert.DoesNotContain("DrawnMagicId", System.Text.Json.JsonSerializer.Serialize(draw with { DrawnMagicId = null }));
    }

    private static BattleCombatantDefinition Actor(string id, int model, bool player = false)
    {
        return new() { Id = id, Name = id, IsPlayer = player, ModelId = model, Speed = 1, MaximumHp = 1000, CurrentHp = 1000, NativeCombatantFlags = player ? 0u : 0x10u };
    }

    private static ImmutableArray<BattleKnownAffinity> Affinities() => [.. Enumerable.Repeat(new BattleKnownAffinity(1m, false), 8)];

    // The tests stand in for the Log and Scan paths, which need a full native battle to run.
    private static void Publish(BattleSession battle, BattleEvent item)
    {
        List<BattleEvent> events = (List<BattleEvent>)typeof(BattleSession).GetField("events", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(battle)!;
        events.Add(item);
    }

    private static void SetScanKnowledge(BattleSession battle, BattleScanKnowledge knowledge)
    {
        typeof(BattleSession).GetField("scanKnowledge", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(battle, knowledge);
    }
}
