using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeCondorSimulationTests
{
    internal static void Run()
    {
        byte[] bytes = Data();
        byte[] original = bytes.ToArray();
        Ff7CondorResources resources = Ff7CondorResources.Read(bytes);
        FieldHostRequest request = new(1, 11, 5, 0x1291, new FieldMinigameCommand(new(356, 9, 114, 17, 128), 3));
        Ff7CondorRuntime runtime = new(resources, request, 6, 12345, 7);
        Ff7CondorSnapshot initial = runtime.Capture();
        string initialJson = JsonSerializer.Serialize(initial);
        for (int frame = 0; frame < 126; frame++)
        {
            runtime.Advance(0x40, 0x40);
        }
        Check(runtime.Phase == Ff7CondorPhase.Deployment && runtime.Capture().Tick == 126, "Introduction timing or a prepaid start press skipped the native deployment boundary.");
        Check(Ff7CondorAutoPlay.ChooseInput(runtime) == 0, "Autoplay did not release a held deployment key.");
        runtime.Advance(0x40, 0);
        Check(runtime.Phase == Ff7CondorPhase.Deployment, "Held input was incorrectly converted into a new native press.");
        runtime.Advance(0, 0);
        Check(Ff7CondorAutoPlay.ChooseInput(runtime) == 0x40, "Autoplay did not select the native deployment input after release.");
        runtime.Advance(0x40, 0x40);
        Check(runtime.Phase == Ff7CondorPhase.StartConfirmation && runtime.Frame.MenuSelection == 16, "The native start-menu input did not preserve its default selection.");
        Check(Ff7CondorAutoPlay.ChooseInput(runtime) == 0x1000, "Autoplay did not move to the native confirmation row.");
        Ff7CondorRuntime cancel = new(resources, request, 6, 12345, 7, runtime.Capture());
        cancel.Advance(0x20, 0x20);
        Check(cancel.Phase == Ff7CondorPhase.Deployment, "The default negative answer did not resume deployment.");
        Check(runtime.Phase == Ff7CondorPhase.StartConfirmation, "Checking a cancel branch changed the original native start selection.");
        runtime.Advance(0x1000, 0x1000);
        Check(Ff7CondorAutoPlay.ChooseInput(runtime) == 0x20, "Autoplay did not confirm the native start selection.");
        runtime.Advance(0x20, 0x20);
        Check(runtime.Phase == Ff7CondorPhase.Starting, "The actual select-start-confirm sequence did not enter its native phase.");
        runtime.Advance(0, 0);
        Check(runtime.Phase == Ff7CondorPhase.CombatIntroduction, "The starting callback was collapsed into combat.");
        for (int frame = 0; frame < 173; frame++)
        {
            runtime.Advance(0, 0);
        }
        Check(runtime.Phase == Ff7CondorPhase.Combat, "The native combat introduction lost its separate timing.");
        Ff7CondorSnapshot checkpoint = runtime.Capture();
        Ff7CondorSnapshot cold = JsonSerializer.Deserialize<Ff7CondorSnapshot>(JsonSerializer.Serialize(checkpoint))!;
        Ff7CondorRuntime restored = new(resources, request, 6, 12345, 7, cold);
        for (int frame = 0; frame < 120; frame++)
        {
            runtime.Advance(0, 0);
            restored.Advance(0, 0);
            Check(JsonSerializer.Serialize(runtime.Capture()) == JsonSerializer.Serialize(restored.Capture()), "Cold restoration changed native phase, clocks, funds or RNG advancement.");
        }
        Check(!runtime.Finished && runtime.Frame.Enemies.Count == 0 && runtime.Funds == 12345 && runtime.RandomSeed == 7, "A future native enemy wave fabricated an early spawn, outcome, funds or RNG use.");
        Check(initialJson == JsonSerializer.Serialize(initial) && bytes.SequenceEqual(original), "Simulation mutated a retained snapshot or native resource source.");
        CheckOutcome(resources, request, checkpoint);
        CheckPreviousFrame(resources, request, checkpoint);
        CheckGeometryAndUnit(resources);
        CheckFieldOrders(resources, request, checkpoint);
        Expect<NotSupportedException>(() => new Ff7CondorRuntime(resources, request, 7, 0, 1));
        Expect<NotSupportedException>(() => new Ff7CondorRuntime(resources, request with { Command = new FieldMinigameCommand(new(356, 0, 0, 0, 0), 2) }, 6, 0, 1));
        Expect<InvalidDataException>(() => new Ff7CondorRuntime(resources, request, 6, 0, 1, checkpoint with { Request = request with { Id = 2 } }));
        Expect<InvalidDataException>(() => new Ff7CondorRuntime(resources, request, 6, 0, 1, checkpoint with { Tick = -1 }));
        Expect<InvalidDataException>(() => new Ff7CondorRuntime(resources, request, 6, 0, 1, checkpoint with { Phase = (Ff7CondorPhase)99 }));
        Expect<InvalidDataException>(() => new Ff7CondorRuntime(resources, request, 6, 0, 1, checkpoint with { NextEnemy = 2 }));
        Expect<InvalidDataException>(() => new Ff7CondorRuntime(resources, request, 6, 0, 1, checkpoint with { Phase = Ff7CondorPhase.Overrun }));
        Expect<InvalidDataException>(() => new Ff7CondorRuntime(resources, request, 6, 0, 1, checkpoint with { ClockFrames = 3600 }));
        Console.WriteLine("Condor native input phases, cold state, fixed-point unit timing and delayed outcome acknowledgement remain explicit.");
    }

    private static void CheckFieldOrders(Ff7CondorResources resources, FieldHostRequest request, Ff7CondorSnapshot checkpoint)
    {
        for (int attack = 0; attack < Ff7CondorResources.AttackCount; attack++)
        {
            Ff7CondorRuntime game = new(resources, request, attack, 500, 7, checkpoint with { Attack = attack });
            game.Advance(0x800, 0x800);
            uint beforePause = game.Capture().SpawnClock;
            game.Advance(0x4000, 0x4000);
            Check(game.Frame.Menu == Ff7CondorMenu.Pause && game.Capture().SpawnClock == beforePause, "Panning during pause released the spawn clock.");
            game.Advance(0x800, 0x800);
            game.Advance(2, 2);
            Check(game.Frame.Speed == 3 && game.Frame.Attack == attack && game.Capture().SpawnClock == beforePause + 5, "Combat input paused or skipped the active wave.");
        }
        Ff7CondorRuntime broke = new(resources, request, 6, 399, 7, checkpoint with { Funds = 399 });
        broke.Advance(0, 0);
        Check(broke.Phase == Ff7CondorPhase.Overrun && broke.Frame.Enemies.Count == 0, "The empty garrison did not trigger the shortage outcome below 400 gil.");
        Ff7CondorUnitState old = new(20, 18, 288, 400, 0, 0, 0, 0, 0, 0, 0, 0, 56, 56, -1, 0, 0);
        Ff7CondorRuntime resumed = new(resources, request, 6, 0, 1, checkpoint with { Enemies = [old], NextEnemy = 1 });
        Check(resumed.Frame.Enemies[0].Hp == 230 && resumed.Frame.Enemies[0].WaveIndex == 0, "An old enemy-only snapshot did not recover its unit metadata.");
        Expect<InvalidDataException>(() => new Ff7CondorRuntime(resources, request, 6, 0, 1, checkpoint with { Menu = Ff7CondorMenu.Commands, SelectedSlot = 3 }));
        Expect<InvalidDataException>(() => new Ff7CondorRuntime(resources, request, 6, 0, 1, checkpoint with { Enemies = [old with { Hp = 231, MaxHp = 230 }], NextEnemy = 1 }));
    }

    private static void CheckOutcome(Ff7CondorResources resources, FieldHostRequest request, Ff7CondorSnapshot checkpoint)
    {
        Ff7CondorUnitState actualOverrun = new(20, 18, 304, 416, 0, 0, 0, 0, 0, 0, 0, 0, 56, 56, -1, 1, 0);
        Ff7CondorSnapshot source = checkpoint with { Phase = Ff7CondorPhase.Overrun, Enemies = [actualOverrun], NextEnemy = 1, TextY = -32, OutcomeCounter = 0 };
        Ff7CondorRuntime overrun = new(resources, request, 6, 0, 1, source);
        Check(Ff7CondorAutoPlay.ChooseInput(overrun) == 0, "Autoplay acknowledged a hidden native outcome.");
        overrun.Advance(0x20, 0x20);
        for (int frame = 1; frame < 96; frame++)
        {
            overrun.Advance(0, 0);
        }
        Check(overrun.Phase == Ff7CondorPhase.Overrun && overrun.Frame.CanAcknowledge, "A premature press was retained until the outcome text became acknowledgeable.");
        Check(Ff7CondorAutoPlay.ChooseInput(overrun) == 0x20, "Autoplay missed the native outcome acknowledgement.");
        overrun.Advance(0x20, 0x20);
        Check(overrun.Phase == Ff7CondorPhase.Returning && !overrun.Finished, "Outcome acknowledgement skipped the separate return phase.");
        overrun.Advance(0, 0);
        Check(overrun.Finished, "The completed native return callback did not finish.");
        long tick = overrun.Capture().Tick;
        overrun.Advance(0, 0);
        Check(overrun.Capture().Tick == tick, "A retired module continued native callbacks.");
        Ff7CondorRuntime automatic = new(resources, request, 6, 0, 1, source with { TextY = 64, OutcomeCounter = 599 });
        automatic.Advance(0, 0);
        Check(automatic.Phase == Ff7CondorPhase.Overrun, "The native timeout retired at600 instead of after600.");
        automatic.Advance(0, 0);
        Check(automatic.Phase == Ff7CondorPhase.Returning, "The native601 outcome timeout was not preserved.");
    }

    private static void CheckPreviousFrame(Ff7CondorResources resources, FieldHostRequest request, Ff7CondorSnapshot checkpoint)
    {
        Ff7CondorUnitState unit = new(20, 18, 288, 400, 0, 0, 0, 0, 0, 0, 0, 0, 56, 56, -1, 0, 0);
        Ff7CondorSnapshot restored = checkpoint with { Enemies = [unit], NextEnemy = 1 };
        Ff7CondorRuntime runtime = new(resources, request, 6, 0, 1, restored);
        Ff7CondorFrame previous = runtime.Frame;
        restored.Enemies[0] = unit with { Timer = 100 };
        runtime.Capture().Enemies[0] = unit with { Timer = 200 };
        runtime.Advance(0, 0);
        Check(previous.Enemies.Single().Timer == 56 && runtime.Frame.Enemies.Single().Timer == 54, "Advancing combat or changing an exported snapshot mutated a retained native frame.");
    }

    private static void CheckGeometryAndUnit(Ff7CondorResources resources)
    {
        Check(Ff7CondorGeometry.Integrate(10, 0, -256) == ((short)9, (byte)0), "Negative Q8 integration changed its signed high-byte carry.");
        Check(Ff7CondorGeometry.Integrate(10, 0, -1) == ((short)9, (byte)255), "Fractional negative velocity lost its native carry.");
        Check(Ff7CondorGeometry.Integrate(short.MinValue, 0, -256) == (short.MaxValue, (byte)0), "Native position WORD wrap was replaced with clamping.");
        Check(Ff7CondorGeometry.Normalize(0, 0, -10, 0) == ((short)-256, (short)1), "Native normalization discarded the minimum minor-axis component.");
        var terrain = resources.TerrainCells.Select(cell => Ff7CondorGeometry.ReadCell(cell.Span)).ToArray();
        Ff7CondorUnitState unit = Ff7CondorUnit.Spawn(resources, terrain, new(18, 18, 2, 0, 0, 0), 20, 7);
        Check(unit.Timer == 77 && unit.Interval == 56, "Native slot-dependent initial unit timer changed.");
        Ff7CondorSnapshot source = new(new(1, 11, 5, 0x1291, new FieldMinigameCommand(new(356, 9, 114, 17, 128), 3)), 6, 1000, 7, 0, Ff7CondorPhase.Combat, [unit], 1, 0, 0, 0, 2, 128, 24, 432, 328, 0, 0, 0, 0);
        Ff7CondorRuntime game = new(resources, source.Request, 6, 1000, 7, source);
        game.Advance(0, 0);
        Ff7CondorUnitState next = game.Frame.Enemies.Single();
        Check(next.Timer == 75 && next.X == unit.X && next.Y == unit.Y && unit.Timer == 77, "Native timer decrement moved early or mutated retained unit state.");
        Expect<InvalidDataException>(() => Ff7CondorGeometry.Contains(new byte[1], 0, 0));
    }

    private static byte[] Data()
    {
        byte[] data = new byte[720];
        Write(data, 0, 80);
        Write(data, 4, 32);
        for (int attack = 0; attack < 7; attack++)
        {
            Write(data, 10 + attack * 2, 56);
        }
        Write(data, 32, 34);
        data[34] = 4;
        data[35] = 2;
        data[36] = 0xFF;
        new byte[] { 18, 18, 2, 0, 0xFF, 0xFF, 0, 0, 0xFF }.CopyTo(data, 56);
        data[80 + 18 * 32 + 2] = 230;
        data[80 + 18 * 32 + 6] = 7;
        data[80 + 18 * 32 + 0x0C] = 56;
        return data;
    }

    private static void Write(byte[] bytes, int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), value);

    private static void Expect<T>(Action action) where T : Exception
    {
        bool rejected = false;
        try
        {
            action();
        }
        catch (T)
        {
            rejected = true;
        }
        Check(rejected, "An unsupported native owner or malformed snapshot was admitted.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
