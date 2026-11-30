using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFormationAiPublicationTests
{
    public static void Run()
    {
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
        int[] formations = [412, 480, 780, 912, 916, 920, 924, 925, 928, 932, 936];
        foreach (int id in formations)
        {
            SceneFormation formation = scenes.Single(scene => scene.FormationId == id);
            Ff7BattleSession Read(Ff7BattleSnapshot? snapshot = null)
            {
                return new(formation, original.Progress, kernel, materia, 1, snapshot: snapshot);
            }

            Ff7BattleSession live = Read();
            Ff7BattleSnapshot initial = live.Capture();
            Check(live.Data.FormationScripts?.Any(script => !script.IsEmpty) == true && initial.FormationAiMemory is { Length: Ff7BattleAi.LocalMemorySize } && initial.FormationAiPending == 0, id, "initialize the formation script bank");
            Ff7BattleSession restored = Read(RoundTrip(initial));
            Ff7BattleTurnAdvanceResult turn = live.AdvanceTurn();
            Check(turn.Boundary == Ff7BattleTurnAdvanceBoundary.QueuedExecution && turn == restored.AdvanceTurn(), id, "reach the same native queued turn");
            Check(JsonSerializer.Serialize(live.Capture()) == JsonSerializer.Serialize(restored.Capture()), id, "preserve formation and actor state at the turn boundary");
            if (turn.AdvancedSteps > 0)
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
        Console.WriteLine($"Compared initialization, queued turns and cold continuation for {formations.Length} original scripted formations.");

        SceneFormation opening = scenes.Single(scene => scene.FormationId == 300);
        VerifyPublication(new(opening, original.Progress, kernel, materia, 2), null);
        VerifyPublication(new(opening, original.Progress, kernel, materia, 2), 2);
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
        Check(updatedTarget.Timers is { Remainder: 241, Sleep: 100 } && updatedSource.Timers.Poison == 10, formation, "transfer timers before applying the ordered actor updates");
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
