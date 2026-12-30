using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class RewardSuppressionTests
{
    public static void Run()
    {
        CheckInstantRewardPolicy();
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed reward suppression: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        CheckInstantVictory(installation, initial.Capture());
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(formation => formation.FormationId == 292);
        Ff7Progress progress = initial.Progress with { Party = [9, 10, 255] };
        Ff7EnemyExtensionDelta[] enemies = formation.Enemies.Where(enemy => enemy.EnemyId >= 0).Select(enemy => enemy.EnemyId).Distinct().Select(id => new Ff7EnemyExtensionDelta { EnemyId = id, Ff8AbilityPoints = 13 }).ToArray();
        Ff7EnemyExtensionCatalog catalog = new([new(1, "guest-ap", enemies)]);
        Ff7BattleSession entering = new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 101, requestFlags: 0xA0, requestMode: 1, enemyExtensions: catalog);
        Ff7InventorySlot[] inventory = Ff7NativeInventory.Normalize([new(0, 1)]);
        Ff7BattleSnapshot finished = entering.Capture() with
        {
            Outcome = Ff7BattleOutcome.Victory,
            TerminalFrames = 45,
            Inventory = inventory,
            Economy = Ff7BattleEconomy.Create(Ff7NativeBattleInventory.Create(inventory, kernel)),
            Actors = entering.Actors.Select(actor => actor.Actor.Slot >= 4
                ? actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = actor.Actor.Statuses | Ff7NativeBattleActionResolver.Death } }
                : actor with { Actor = actor.Actor with { HitPoints = actor.Actor.HitPoints - 5, MagicPoints = (ushort)(actor.Actor.MagicPoints - 1) } }).ToArray()
        };
        Ff7BattleSession battle = new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 101, snapshot: finished);
        string before = JsonSerializer.Serialize(battle.Capture());
        Ff7Progress published = battle.PublishVitals(progress);
        Ff7VictoryProjection result = battle.ProjectVictory(progress, 12);
        Ff7VictoryProjection repeated = battle.ProjectVictory(result.Progress, 12);
        Check(result.Reward is { Gil: 0, Experience: 0, AbilityPoints: 0, Ff8AbilityPoints: 0, Items.Length: 0 }, "Native request80 must suppress every enemy reward accumulator.");
        Check(result.Characters.Count == 0 && result.Materia.Count == 0 && result.Items.Count == 0, "A suppressed result must not execute growth or AP projection.");
        Check(JsonSerializer.Serialize(published) == JsonSerializer.Serialize(result.Progress with { CompletedBattles = published.CompletedBattles }), "Reward suppression changed battle vitals, consumed inventory, progress or RNG.");
        Check(result.Progress.Inventory.SequenceEqual(finished.Inventory) && result.Progress.Characters.Single(character => character.Id == 6).HitPoints == finished.Actors.Single(actor => actor.Identity == 9).Actor.HitPoints, "A suppressed result must still publish consumed inventory and native battle vitals.");
        Check(result.Progress.CompletedBattles.Length == progress.CompletedBattles.Length + 1 && JsonSerializer.Serialize(result.Progress) == JsonSerializer.Serialize(repeated.Progress), "A suppressed victory must retain exactly one completion receipt.");
        Ff7BattleReward preview = battle.PreviewVictory();
        Check(preview is { Gil: 0, Experience: 0, AbilityPoints: 0, Ff8AbilityPoints: 0, Items.Length: 0 } && before == JsonSerializer.Serialize(battle.Capture()), "Suppressed preview must remain empty and preserve live battle state.");
        Ff7BattleSession ordinary = new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 101, snapshot: finished with { RequestFlags = 0x20 });
        Ff7BattleReward ordinaryReward = ordinary.PreviewVictory();
        Check(ordinaryReward.Gil == 1400 && ordinaryReward.Experience == 900 && ordinaryReward.AbilityPoints == 110, "The independent request20 flag must not suppress native enemy rewards.");
        uint expectedAp = 13u * (uint)formation.Enemies.Count(enemy => enemy.EnemyId >= 0);
        Check(ordinaryReward.Ff8AbilityPoints == expectedAp, "The independent request20 flag must allow GF AP for every defeated enemy.");
        Console.WriteLine("Original request80 reward suppression, battle publication, preview and once-only receipt passed.");
    }

    private static void CheckInstantRewardPolicy()
    {
        KernelSection[] kernel = Enumerable.Range(0, 9).Select(index => new KernelSection((ushort)index, ReadOnlyMemory<byte>.Empty)).ToArray();
        kernel[2] = new(2, new byte[3988]);
        SceneEnemyReward enemy = new(1, ReadOnlyMemory<byte>.Empty, 15, 7, 2, [new(5, 63)], ReadOnlyMemory<byte>.Empty);
        SceneFormation formation = new(1, 0, -1, 0, 0, 0, 0, [], [new(1, Vector3.Zero, 0, 0, 0)], [enemy], ReadOnlyMemory<byte>.Empty);
        Ff7Progress progress = new() { InitialKernelData = [1], Characters = [], Party = [255, 255, 255], Inventory = [new(5, 3, 8)], Materia = [], Gil = 50, BattleRng = Ff7BattleRng.BeginBattle(45) };
        Ff7Progress suppressed = Ff7DebugVictory.ApplyRequest(progress, formation, kernel, 1, 1, 0x80);
        Check(suppressed.CompletedBattles.Single().Reward is { Gil: 0, Experience: 0, AbilityPoints: 0, Items.Length: 0 } && suppressed == (progress with { CompletedBattles = suppressed.CompletedBattles }), "A suppressed request must record completion without consuming RNG or applying rewards.");
        Check(ReferenceEquals(suppressed, Ff7DebugVictory.ApplyRequest(suppressed, formation, kernel, 1, 1, 0x80)), "A repeated suppressed request replayed the transaction.");
        Ff7Progress next = Ff7DebugVictory.ApplyRequest(suppressed, formation, kernel, 1, 2, 0x20);
        Check(next.CompletedBattles.Length == 2 && next.Gil == 57 && next.Inventory.Single() == new Ff7InventorySlot(5, 4, 8), "A suppressed request affected rewards for the following ordinary battle.");
    }

    private static void CheckInstantVictory(Ff7Installation installation, Ff7SessionSave initial)
    {
        byte[] variables = initial.Vm.PersistentVariables.ToArray();
        variables[0x109] = 10;
        variables[0x10A] = 9;
        variables[0x10B] = 255;
        Ff7SessionSave flashback = initial with
        {
            Vm = initial.Vm with { PersistentVariables = variables },
            Progress = initial.Progress with { Party = [10, 9, 255], FullCombatEnabled = false }
        };
        const long requestId = 1L << 40;
        foreach (FieldControlKind mode in new[] { FieldControlKind.BattleMode, FieldControlKind.BattleMode2 })
        {
            using Ff7Session session = Ff7Session.Restore(installation, flashback);
            session.Host.Execute(new(requestId - 1, 0, 7, 0, new FieldControlCommand(mode, 0xA0, 1)));
            Ff7Progress before = session.Progress;
            FieldHostRequest request = new(requestId, 0, 7, 0, new FieldBattleCommand(292));
            Check(session.Host.Execute(request).Completed && session.Host.Execute(request).Completed, "An instant victory must complete and acknowledge its field request.");
            Ff7BattleReceipt receipt = session.Progress.CompletedBattles.Single();
            Check(receipt is { RequestId: requestId, Formation: 292, Reward: { Gil: 0, Experience: 0, AbilityPoints: 0, Items.Length: 0 } }, "A suppressed instant victory must record one empty reward.");
            Check(session.Progress == (before with { CompletedBattles = session.Progress.CompletedBattles }), "A suppressed instant victory changed party progression, inventory or RNG.");
        }
        using Ff7Session ordinary = Ff7Session.Restore(installation, initial);
        ordinary.SetFullCombatEnabled(false);
        ordinary.Host.Execute(new(requestId - 1, 0, 7, 0, new FieldControlCommand(FieldControlKind.BattleMode2, 0x20, 1)));
        Check(ordinary.Host.Execute(new(requestId, 0, 7, 0, new FieldBattleCommand(300))).Completed, "An ordinary instant victory did not complete.");
        Check(ordinary.Progress.CompletedBattles.Single().Reward is { Gil: 20, Experience: 32 }, "Request bit 0x20 suppressed ordinary instant victory rewards.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
