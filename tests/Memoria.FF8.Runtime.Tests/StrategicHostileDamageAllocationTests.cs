using System.Reflection;

namespace Memoria.FF8.Runtime.Tests;

public sealed class StrategicHostileDamageAllocationTests(ITestOutputHelper output)
{
    [Fact]
    public void LatestReceiptTracksAppendOrderExactIdentitiesAndCurrentEnemySelection()
    {
        BattleSession battle = Create();
        List<BattleEvent> history = History(battle);
        history.Clear();
        BattleCombatant ally = battle.Combatants.Single(actor => actor.Id == "ally");
        BattleCombatant[] enemies = battle.Combatants.Where(actor => !actor.IsPlayer).ToArray();
        Func<BattleCombatant, BattleCombatant[], BattleEvent?> find = Selector(battle);
        Assert.Null(find(ally, enemies));
        BattleEvent first = new(100, "Damage", "enemy-0", "ally", 7, "first") { ProtectMitigatesDamage = true };
        history.Add(first);
        Assert.Same(first, find(ally, enemies));
        BattleEvent[] irrelevant =
        [
            new(101, "Heal", "enemy-0", "ally", 500, "wrong kind"),
            new(102, "damage", "enemy-0", "ally", 500, "case differs"),
            new(103, "Damage", "enemy-0", "ally", 0, "zero"),
            new(104, "Damage", "enemy-0", "ally", -50, "negative"),
            new(105, "Damage", "enemy-0", "other", 500, "other ally"),
            new(106, "Damage", "ally", "ally", 500, "friendly"),
            new(107, "Damage", "Enemy-0", "ally", 500, "case differs"),
            new(108, "Damage", null, "ally", 500, "missing actor"),
            new(109, "Damage", "enemy-0", null, 500, "missing target")
        ];
        foreach (BattleEvent entry in irrelevant)
        {
            history.Add(entry);
            Assert.Same(first, find(ally, enemies));
        }
        BattleEvent latest = new(1, "Damage", "enemy-1", "ally", 3, "appended later with earlier frame") { ShellMitigatesDamage = true };
        history.Add(latest);
        Assert.Same(latest, find(ally, enemies));
        Assert.False(latest.ProtectMitigatesDamage);
        Assert.True(latest.ShellMitigatesDamage);
        enemies[1].CurrentHp = 0;
        enemies[1].NativeStatus0 |= 1;
        BattleCombatant[] living = enemies.Where(enemy => enemy.IsAlive).ToArray();
        Assert.Same(first, find(ally, living));
        Assert.Same(latest, find(ally, enemies));
        enemies[1].CurrentHp = 100;
        enemies[1].NativeStatus0 &= 0xFFFE;
        Assert.Same(latest, find(ally, enemies.Where(enemy => enemy.IsAlive).ToArray()));
        Assert.Null(find(ally, []));
        history.Add(new(2, "Damage", "enemy-0", "ally", int.MaxValue, "newest"));
        Assert.Same(history[^1], find(ally, enemies));
        foreach (BattleCombatant target in battle.Combatants.Where(actor => actor.IsPlayer))
        {
            foreach (BattleCombatant[] allowed in new[] { enemies, living, Array.Empty<BattleCombatant>() })
            {
                BattleEvent? expected = history.FindLast(entry => entry.Kind == "Damage" && entry.Amount > 0 && entry.TargetId == target.Id && allowed.Any(enemy => enemy.Id == entry.ActorId));
                Assert.Same(expected, find(target, allowed));
            }
        }
    }

    [Fact]
    public void RepeatedAppendsAndLivenessChangesMatchTheOriginalReceiptSelection()
    {
        BattleSession battle = Create();
        List<BattleEvent> history = History(battle);
        history.Clear();
        Func<BattleCombatant, BattleCombatant[], BattleEvent?> find = Selector(battle);
        BattleCombatant[] enemies = battle.Combatants.Where(actor => !actor.IsPlayer).ToArray();
        BattleCombatant[] targets = battle.Combatants.Where(actor => actor.IsPlayer).ToArray();
        for (int index = 0; index < 256; index++)
        {
            enemies[1].NativeStatus0 = (ushort)(index % 3 == 0 ? 1 : 0);
            enemies[0].IsActive = index % 5 != 0;
            history.Add(new(256 - index, index % 7 == 0 ? "Heal" : "Damage", index % 11 == 0 ? "absent" : enemies[index % 2].Id, targets[index % 2].Id, index % 9 - 2, "receipt")
            {
                ProtectMitigatesDamage = index % 2 == 0,
                ShellMitigatesDamage = index % 3 == 0
            });
            BattleCombatant[] living = enemies.Where(enemy => enemy.IsAlive).ToArray();
            foreach (BattleCombatant target in targets)
            {
                BattleEvent? expected = history.FindLast(entry => entry.Kind == "Damage" && entry.Amount > 0 && entry.TargetId == target.Id && living.Any(enemy => enemy.Id == entry.ActorId));
                Assert.Same(expected, find(target, living));
            }
        }
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(32, false, false)]
    [InlineData(2048, false, false)]
    [InlineData(32, false, true)]
    [InlineData(2048, false, true)]
    [InlineData(0, true, false)]
    [InlineData(32, true, false)]
    [InlineData(2048, true, false)]
    [InlineData(2048, true, true)]
    public void RepeatedHistoryLookupDoesNotAllocatePerVisitedEventOrDecision(int suffix, bool successful, bool damageCandidates)
    {
        BattleSession battle = Create();
        List<BattleEvent> history = History(battle);
        history.Clear();
        BattleCombatant ally = battle.Combatants.Single(actor => actor.Id == "ally");
        BattleCombatant[] enemies = battle.Combatants.Where(actor => !actor.IsPlayer).ToArray();
        BattleEvent expected = new(0, "Damage", "enemy-0", "ally", 7, "candidate");
        if (successful)
        {
            history.Add(expected);
        }
        for (int index = 0; index < suffix; index++)
        {
            history.Add(new(index + 1, damageCandidates ? "Damage" : "Tick", "absent-enemy", "ally", 1, "irrelevant"));
        }
        Func<BattleCombatant, BattleCombatant[], BattleEvent?> find = Selector(battle);
        for (int iteration = 0; iteration < 64; iteration++)
        {
            _ = find(ally, enemies);
        }
        int matches = 0;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int iteration = 0; iteration < 256; iteration++)
        {
            if (ReferenceEquals(expected, find(ally, enemies)))
            {
                matches++;
            }
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        output.WriteLine($"History {suffix} irrelevant suffix, successful {successful}, damage candidates {damageCandidates}: {allocated} bytes/256 lookups; exact receipt matches {matches}.");
        Assert.Equal(successful ? 256 : 0, matches);
        Assert.True(allocated <= 1024, $"History lookup allocated {allocated} bytes.");
    }

    [Fact]
    public void LethalPressurePreservesHpAndAttackerBudgetAndDoesNotAllocateForLongMisses()
    {
        BattleSession battle = Create();
        List<BattleEvent> history = History(battle);
        history.Clear();
        BattleCombatant ally = battle.Combatants.Single(actor => actor.Id == "ally");
        BattleCombatant[] enemies = battle.Combatants.Where(actor => !actor.IsPlayer).ToArray();
        Func<BattleCombatant[], bool> pressure = typeof(BattleSession).GetMethod("IsStrategicStockUnderLethalPressure", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Func<BattleCombatant[], bool>>(battle);
        ally.CurrentHp = 10;
        for (int index = 0; index < 2048; index++)
        {
            history.Add(new(index, "Tick", "enemy-0", "ally", 1, "irrelevant"));
        }
        for (int iteration = 0; iteration < 64; iteration++)
        {
            _ = pressure(enemies);
        }
        int positives = 0;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int iteration = 0; iteration < 256; iteration++)
        {
            if (pressure(enemies))
            {
                positives++;
            }
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        output.WriteLine($"Lethal pressure: {allocated} bytes/256 decisions over 2048 irrelevant events; positives {positives}.");
        Assert.Equal(0, positives);
        history.Add(new(2049, "Damage", "enemy-0", "ally", 5, "hostile"));
        Assert.True(pressure(enemies));
        Assert.False(pressure([enemies[0]]));
        Assert.False(pressure([]));
        ally.CurrentHp = 11;
        Assert.False(pressure(enemies));
        ally.CurrentHp = 5;
        Assert.True(pressure([enemies[0]]));
        ally.CurrentHp = ally.MaximumHp;
        Assert.False(pressure(enemies));
        ally.CurrentHp = 0;
        ally.NativeStatus0 |= 1;
        Assert.False(pressure(enemies));
        ally.CurrentHp = 10;
        ally.NativeStatus0 &= 0xFFFE;
        ally.IsActive = false;
        Assert.False(pressure(enemies));
        ally.IsActive = true;
        history.Add(new(2050, "Damage", "enemy-1", "ally", 1, "newest lower amount"));
        Assert.False(pressure(enemies));
        history.Add(new(2051, "Damage", "enemy-1", "other", int.MaxValue, "another ally"));
        battle.Combatants.Single(actor => actor.Id == "other").CurrentHp = 99;
        Assert.True(pressure(enemies));
        Assert.True(allocated <= 1024, $"Lethal-pressure decisions allocated {allocated} bytes.");
    }

    private static Func<BattleCombatant, BattleCombatant[], BattleEvent?> Selector(BattleSession battle)
    {
        return typeof(BattleSession).GetMethod("FindLatestStrategicHostileDamage", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Func<BattleCombatant, BattleCombatant[], BattleEvent?>>(battle);
    }

    private static List<BattleEvent> History(BattleSession battle)
    {
        return (List<BattleEvent>)typeof(BattleSession).GetField("events", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(battle)!;
    }

    private static BattleSession Create()
    {
        return new(new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants =
            [
                new() { Id = "ally", Name = "Ally", IsPlayer = true, MaximumHp = 100, CurrentHp = 100 },
                new() { Id = "other", Name = "Other", IsPlayer = true, MaximumHp = 100, CurrentHp = 100 },
                new() { Id = "enemy-0", Name = "First", MaximumHp = 100, CurrentHp = 100 },
                new() { Id = "enemy-1", Name = "Second", MaximumHp = 100, CurrentHp = 100 }
            ]
        }, BattleAtbMode.Normal);
    }
}
