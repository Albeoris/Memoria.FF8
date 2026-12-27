using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFormationAiPublicationTests
{
    public static void Run()
    {
        NativeEnemyRowAiTests.RunContracts();
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP native formation AI publication: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<short> materia = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        IReadOnlyList<SceneFormation> scenes = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        NativeEnemyRowAiTests.Run(scenes, original.Progress, kernel, materia);
        int[] scripted = [412, 480, 780, 912, 916, 920, 924, 925, 928, 932, 936];
        int[] initialStatuses = [561, 563, 565, 856, 857, 858];
        foreach (int id in initialStatuses.Concat(scripted))
        {
            SceneFormation formation = scenes.Single(scene => scene.FormationId == id);
            Ff7BattleSession Read(Ff7BattleSnapshot? snapshot = null)
            {
                return new(formation, original.Progress, kernel, materia, 1, snapshot: snapshot);
            }

            Ff7BattleSession live = Read();
            Ff7BattleSnapshot initial = live.Capture();
            if (scripted.Contains(id))
            {
                Check(live.Data.FormationScripts?.Any(script => !script.IsEmpty) == true && initial.FormationAiMemory is { Length: Ff7BattleAi.LocalMemorySize } && initial.FormationAiPending == 0, id, "initialize the formation script bank");
            }
            else
            {
                int expected = id switch { 563 => 0x60, 565 => 0x40, _ => 0x30 };
                uint status = id < 856 ? Ff7NativeBattleStatuses.Reflect : Ff7NativeBattleActionResolver.Death;
                int observed = 0;
                foreach (Ff7BattleActorState member in initial.Actors)
                {
                    if (member.Actor.Slot >= 4 && member.Actor.Statuses == status && member.Actor.PreviousStatuses == status)
                    {
                        observed |= 1 << member.Actor.Slot;
                    }
                }
                Check(observed == expected, id, "retain the status baseline after all enemy initialization scripts");
            }
            CheckMembership(initial, id);
            Ff7BattleSession restored = Read(RoundTrip(initial));
            Ff7BattleTurnAdvanceResult turn = live.AdvanceTurn();
            Check(turn.Boundary == Ff7BattleTurnAdvanceBoundary.QueuedExecution && turn == restored.AdvanceTurn(), id, "reach the same native queued turn");
            Check(JsonSerializer.Serialize(live.Capture()) == JsonSerializer.Serialize(restored.Capture()), id, "preserve formation and actor state at the turn boundary");
            if (turn.AdvancedSteps > 0 || initialStatuses.Contains(id))
            {
                restored = Read(RoundTrip(live.Capture()));
                for (int step = 0; step < 4; step++)
                {
                    live.Advance(turnBased: true);
                    restored.Advance(turnBased: true);
                }
                Check(JsonSerializer.Serialize(live.Capture()) == JsonSerializer.Serialize(restored.Capture()), id, "resume through the first native enemy callback");
            }
        }
        Console.WriteLine($"Compared initialization, queued turns and cold continuation for {scripted.Length + initialStatuses.Length} original formations.");

        foreach (SceneFormation formation in scenes.Where(scene => scene.FormationId is >= 404 and <= 410))
        {
            Ff7BattleSession Read(Ff7BattleSnapshot? snapshot = null) => new(formation, original.Progress, kernel, materia, 1, snapshot: snapshot);
            VerifyEnemyTransfer(formation.FormationId, Read);
        }

        SceneFormation opening = scenes.Single(scene => scene.FormationId == 300);
        Ff7BattleSession battle = new(opening, original.Progress, kernel, materia, 2);
        CheckMembership(battle.Capture(), 300);
        VerifyPublication(battle, null);
        VerifyPublication(new(opening, original.Progress, kernel, materia, 2), 2);
    }

    private static void VerifyEnemyTransfer(int id, Func<Ff7BattleSnapshot?, Ff7BattleSession> read)
    {
        Ff7BattleSnapshot initial = read(null).Capture();
        int sourceIndex = Array.FindIndex(initial.Actors, actor => actor.Actor.Slot == 4);
        int destinationIndex = Array.FindIndex(initial.Actors, actor => actor.Actor.Slot == 5);
        Ff7BattleActorState source = initial.Actors[sourceIndex];
        const uint statuses = Ff7NativeBattleStatuses.Reflect | Ff7NativeBattleStatuses.Barrier | Ff7NativeBattleActionResolver.Poison;
        initial.Actors[sourceIndex] = source with
        {
            Actor = source.Actor with { Statuses = statuses, PreviousStatuses = statuses },
            Gauge = 2000,
            Timers = new(241, 0, 3) { Barrier = 42, FixedRemainder = 241, HitPointRemainder = 241 },
            ReflectionCount = 1,
            AttackModifier = 12,
            MagicModifier = -15,
            DefensiveModifier = -18,
            EvasionModifier = 21
        };
        initial.Actors[destinationIndex] = initial.Actors[destinationIndex] with { Gauge = 3000, Timers = new(601, 0, 0) { FixedRemainder = 601, HitPointRemainder = 601 } };
        Ff7BattleSession live = read(initial);
        MethodInfo counter = typeof(Ff7BattleSession).GetMethod("PublishActorCounters", BindingFlags.NonPublic | BindingFlags.Instance)!;
        counter.Invoke(live, [new Ff7BattleQueuedCommand(2, 0, 1, 0, 0x10), live.Actors[sourceIndex].Actor, false, true, false]);
        Ff7BattleSnapshot transferred = live.Capture();
        Ff7BattleActorState successor = transferred.Actors[destinationIndex];
        Check(transferred.Actors[sourceIndex].SuccessorSlot == 5 && successor.Actor.Statuses == statuses && successor.Actor.PreviousStatuses == statuses, id, "publish the original general counter's status transfer");
        Check(successor is { Gauge: 3000, ReflectionCount: 1, Timers: { Remainder: 601, FixedRemainder: 601, HitPointRemainder: 601, Poison: 3, Barrier: 42 } }, id, "copy remaining counters without replacing the recipient's clock phases or turn gauge");
        Check(successor is { AttackModifier: 12, MagicModifier: -15, DefensiveModifier: -18, EvasionModifier: 21 }, id, "transfer the signed battle modifiers");
        Ff7BattleSession restored = read(RoundTrip(transferred));
        Check(live.AdvanceTurn() == restored.AdvanceTurn(), id, "resume the same turn after the successor takes over");
        live.Advance(turnBased: true);
        restored.Advance(turnBased: true);
        Check(JsonSerializer.Serialize(live.Capture()) == JsonSerializer.Serialize(restored.Capture()), id, "retain the successor on the next callback");
        if (id == 404)
        {
            Check((live.Actors.Single(member => member.Actor.Slot == 6).Actor.Conditions & 0x840) == 0x40, id, "keep an uncovered back row behind the scripted front-row successor");
        }
    }

    private static void CheckMembership(Ff7BattleSnapshot state, int id)
    {
        ushort allocated = state.AiMasks!.Value.Allocated;
        ReadOnlySpan<byte> memory = state.AiGlobalMemory;
        Check(BinaryPrimitives.ReadUInt16LittleEndian(memory[0x0A..]) == allocated && BinaryPrimitives.ReadUInt16LittleEndian(memory[0x18..]) == (allocated & 7) && BinaryPrimitives.ReadUInt16LittleEndian(memory[0x1A..]) == (allocated & 0x3F0), id, "publish physical membership before the first turn");
    }

    private static void VerifyPublication(Ff7BattleSession battle, byte? actorCallback)
    {
        const int formation = 300;
        FieldInfo stateField = typeof(Ff7BattleSession).GetField("state", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Ff7BattleActorState[] physicalActors = ((Ff7BattleSnapshot)stateField.GetValue(battle)!).Actors;
        int sourceIndex = Array.FindIndex(physicalActors, actor => actor.Actor.Slot == 0);
        physicalActors[sourceIndex] = physicalActors[sourceIndex] with { Timers = new(241, 0, 0) };
        Ff7BattleAiActor source = physicalActors[sourceIndex].Actor;
        Ff7BattleAiActor target = physicalActors.Single(actor => actor.Actor.Slot == 4).Actor;
        Ff7BattleAiResult result = new([], [new(0, 0x13, 0, 0, 1), new(4, 1, 0, 0, 1)], [target with { Size = 24, Statuses = target.Statuses | 4 }, source with { Size = 12, Statuses = source.Statuses | 8 }])
        {
            SaveBank1Writes = new Dictionary<ushort, byte> { [2] = 37 },
            TransferUpdates = [new(0, 4)]
        };
        MethodInfo publish = typeof(Ff7BattleSession).GetMethod("PublishNativeAiResult", BindingFlags.NonPublic | BindingFlags.Instance)!;
        publish.Invoke(battle, [physicalActors.Select(actor => actor.Actor).ToArray(), result, actorCallback]);
        Ff7BattleSnapshot snapshot = battle.Capture();
        Ff7BattleActorState updatedSource = snapshot.Actors.Single(actor => actor.Actor.Slot == 0);
        Ff7BattleActorState updatedTarget = snapshot.Actors.Single(actor => actor.Actor.Slot == 4);
        Check(battle.ResolveNativeFieldResult(0) == 37 && updatedSource.SuccessorSlot == 4 && updatedSource.StatusProtection == Ff7NativeBattleActionResolver.Death, formation, "apply save writes and native transfers");
        Check(updatedTarget.Timers is { Remainder: 0, Sleep: 100 } && updatedSource.Timers.Poison == 10, formation, "keep the target's clock phase while applying new statuses after transfer");
        Check(snapshot.ActorSizePresentation?.Pending.SequenceEqual([new(0, 12), new(4, 24)]) == true, formation, "publish size changes in physical slot order");
        Check(updatedSource.Defending && snapshot.Queue.Slots.Where(entry => entry is not null).Select(entry => entry!.Command.ActorSlot).SequenceEqual([0, 4]), formation, "enqueue commands and update conditions in result order");
        Check(snapshot.FormationAiPending == (actorCallback is byte callback ? 1 << callback : 0), formation, "schedule a subsequent formation event only for an actor callback");
    }

    private static Ff7BattleSnapshot RoundTrip(Ff7BattleSnapshot snapshot)
    {
        return JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(snapshot))!;
    }

    private static void Check(bool success, int formation, string expectation)
    {
        if (!success)
        {
            throw new InvalidOperationException($"FFVII formation {formation} did not {expectation}.");
        }
    }
}
