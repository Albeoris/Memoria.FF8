using System.Diagnostics;
using System.Runtime.CompilerServices;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleMemoryTests
{
    public static void Run()
    {
        CheckQueueAndMasks();
        CheckIdlePresentation();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed memory checks without FFVII resources.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<SceneFormation> formations = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        ushort[] particleItems = [0x0E, 0x0C, 0x10, 0x3E, 0x27, 0x24, 0x25, 0x23, 0x2B, 0x1D, 0x18, 0x1F];
        Ff7Progress progress = original.Progress with { Party = [0, 1, 2], Inventory = particleItems.Select(id => new Ff7InventorySlot(id, 2)).ToArray() };
        Ff7BattleSession Open(int id, Ff7BattleSnapshot? snapshot = null) => new(formations[id], progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, installation: installation);

        WeakReference[] references = new WeakReference[16];
        int[] scenes = [300, 324, 659, 765];
        for (int index = 0; index < references.Length; index++)
        {
            references[index] = RunEncounter(Open, scenes[index % scenes.Length]);
        }
        WeakReference[] particles = new WeakReference[particleItems.Length];
        for (int index = 0; index < particles.Length; index++)
        {
            particles[index] = RunParticleEffect(Open, particleItems[index]);
        }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Check(!references.Any(reference => reference.IsAlive), "The shared resources retained a finished encounter.");
        Check(!particles.Any(reference => reference.IsAlive), "The shared resources retained a particle packet from a completed action.");
        GC.KeepAlive(animations);
        GC.KeepAlive(original);

        Ff7BattleSession battle = Open(300, Open(300).Capture() with { Intro = null });
        MeasureTicks(battle, 128);
        Ff7BattleSnapshot frozen = battle.Capture();
        Ff7BattleWorldJoint[][] joints = frozen.ActorModels.Select(model => model.Joints!.ToArray()).ToArray();
        (long bytes, double micros) = MeasureTicks(battle, 2048);
        Check(bytes < 8192, $"Idle ticks allocated {bytes} B on average. Check for unconditional inventory, command or model copies.");
        Check(battle.Outcome == Ff7BattleOutcome.Fighting && battle.Tick == frozen.Tick + 2048, "The allocation sample did not keep advancing the encounter.");
        for (int index = 0; index < joints.Length; index++)
        {
            Check(frozen.ActorModels[index].Joints!.SequenceEqual(joints[index]), "Live pose updates mutated a captured skeleton.");
        }
        Console.WriteLine($"Warm logic and presentation, {battle.Actors.Count} actors, {bytes} B and {micros:F2} us per logic tick. All {references.Length} old encounters and {particles.Length} retired particle packets were collected.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunParticleEffect(Func<int, Ff7BattleSnapshot?, Ff7BattleSession> open, ushort item)
    {
        Ff7BattleSnapshot snapshot = open(300, null).Capture();
        snapshot.Actors[0] = snapshot.Actors[0] with { Gauge = ushort.MaxValue, AwaitingTurn = true };
        Ff7BattleSession battle = open(300, snapshot with { Intro = null });
        Ff7BattleCommandOption option = battle.Commands(0).Single(candidate => candidate.Command == Ff7BattleCommand.Item && candidate.Argument == item);
        ushort targets = (ushort)(option.ValidTargets & (option.DefaultsToEnemies ? 0x3F0 : 7));
        if (option.SelectSingle)
        {
            targets = (ushort)(targets & -targets);
        }
        Check(battle.Submit(0, Ff7BattleCommand.Item, item, targets), $"Could not dispatch the particle lifetime check for {item:X2}.");
        WeakReference? packet = null;
        for (int tick = 0; tick < 600; tick++)
        {
            battle.Advance(waitForCommand: true);
            battle.DrainSoundRequests();
            if (packet is null && battle.Action is { PrimaryEffectStarted: true } && battle.PrimaryEffects is { Draws.Count: > 0 } primary)
            {
                packet = new(primary.Draws[0]);
            }
            if (packet is not null && battle.Action is null && battle.PrimaryEffects?.HasCallbacks != true)
            {
                return packet;
            }
        }
        throw new InvalidOperationException($"Item {item:X2} did not emit and retire its particle callbacks.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunEncounter(Func<int, Ff7BattleSnapshot?, Ff7BattleSession> open, int id)
    {
        Ff7BattleSession battle = open(id, null);
        Ff7BattleSnapshot snapshot = battle.Capture();
        snapshot.Actors[0] = snapshot.Actors[0] with { Gauge = ushort.MaxValue, AwaitingTurn = true };
        Ff7BattleSession resumed = open(id, snapshot with { Intro = null });
        Check(resumed.PlayerMenuCommands(0).Count != 0, "The memory check must exercise the live command menu.");
        Check(resumed.Submit(0, Ff7BattleCommand.Defend, 0, 1), "Could not dispatch the memory check turn.");
        MeasureTicks(resumed, 32);
        return new WeakReference(resumed);
    }

    private static (long Bytes, double Micros) MeasureTicks(Ff7BattleSession battle, int ticks)
    {
        long start = Stopwatch.GetTimestamp();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < ticks; index++)
        {
            battle.Advance(waitForCommand: true);
            battle.DrainSoundRequests();
        }
        return ((GC.GetAllocatedBytesForCurrentThread() - bytes) / ticks, Stopwatch.GetElapsedTime(start).TotalMicroseconds / ticks);
    }

    private static void CheckIdlePresentation()
    {
        Ff7BattlePrimaryState previous = new()
        {
            Tick = 15,
            Hitmarks = [new(1, 0)],
            TargetReactions = [new(1, false)],
            SoundIds = [12],
            SoundReleases = [new(12, 0)],
            CameraFocusYDelta = 3,
            ImpactTargets = 2,
            StageRed = 7,
            SearchScopeCounter = 45
        };
        Ff7BattlePrimaryState idle = Ff7BattlePrimaryEffects.Advance(previous);
        Ff7BattleStageFadeState stage = previous.StageFade;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int pass = 0; pass < 4096; pass++)
        {
            Check(ReferenceEquals(stage, idle.ResolveStageFade(stage)), "Unchanged stage fade lost its owner.");
        }
        long stageBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(stageBytes == 0, $"Repeated stage fade reads allocated {stageBytes} bytes.");
        Check(idle.Tick == 16 && idle.StageRed == 7 && idle.SearchScopeCounter == 45 && ReferenceEquals(previous.Slots, idle.Slots), "An idle pass must advance the clock and preserve persistent state without copying the empty callback array.");
        Check(idle.Hitmarks.Count == 0 && idle.TargetReactions.Count == 0 && idle.SoundIds.Count == 0 && idle.SoundReleases.Count == 0 && idle.CameraFocusYDelta == 0 && idle.ImpactTargets == 0, "A finished callback must not repeat visual or audio receipts on the next empty pass.");
    }

    private static void CheckQueueAndMasks()
    {
        Ff7BattleActorState[] members = [new(0, new(0, 0, 8, 0, 0, 100, 100, 1, 1), 0, []), new(1, new(1, 0, 0, 0, 0, 80, 80, 1, 1), 0, []) { RemovedFromParty = true }];
        Ff7BattleCommandQueueState queue = Ff7BattleCommandQueueState.Create();
        Check(Ff7BattleCommandQueue.TakeNext(queue).Entry is null && Ff7BattleAiCallbacks.ProjectActiveMasks(members, 0).Allocated == 1, "The active mask must skip an absent party member.");
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 8192; i++)
        {
            Check(Ff7BattleCommandQueue.TakeNext(queue).Entry is null, "Empty queue changed.");
            Check(Ff7BattleAiCallbacks.ProjectActiveMasks(members, 0).TurnEligible == 1, "Active membership changed.");
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(bytes == 0, $"Repeated empty queue and mask checks allocated {bytes} bytes.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
