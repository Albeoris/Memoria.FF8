using System.Text.Json;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static class EventTests
{
    public static void Run(string? gameRoot)
    {
        ValidateProgram();
        TestMapStoreGuard();
        EvaluateOperands();
        AssignToValue();
        Branch();
        RetryAndStop();
        InterruptAndRestore();
        RunSequence();
        WaitForHost();
        TestBattleLists();
        if (gameRoot != null)
        {
            ValidateInstalledPrograms(gameRoot);
        }
    }

    private static void ValidateProgram()
    {
        byte[] source = Build(Script((0, [0x60, 4]), (0, [0x61, 4])));
        EventProgram program = EventProgram.Parse(source);
        ExpectInvalid(() => EventProgram.Parse(source.AsSpan(0, source.Length - 1)));
        source[140] = 0;
        ExpectInvalid(() => EventProgram.Parse(source));
        Probe host = new();
        EventMachine machine = new(program, host, new byte[2048]);
        machine.Tick();
        Require(host.Commands.SequenceEqual([0x60]), "duplicate tags select the first function");

        ExpectInvalid(() => Machine(host, Script((0, [1, 0xFF, 0x7F]))).Tick());
        ExpectInvalid(() => Machine(host, Script((0, [5, 0xD9, 79, 127, 4]))).Tick());
        ExpectInvalid(() => Machine(host, Script((0, [5, 20, 127, 4]))).Tick());
        ExpectInvalid(() => Machine(host, Script((0, [5, 0xD6, 8, 127, 4]))).Tick());
    }

    internal static void TestMapUpdates()
    {
        EventProgram source = EventProgram.Parse(Build(Script((0,
        [
            5, 0xD5, 9, 125, 30, 0, 44, 127,
            5, 0xD5, 8, 0xD5, 9, 44, 127,
            0,
            5, 0xD9, 10, 125, 0, 0, 24, 127,
            2, 1, 0, 0x60, 0x61, 4
        ]))));
        EventProgram bound = source.WithMapUpdate(0, 15, 0x09d5, value => value + 3).WithMapUpdate(0, 23, 0x0ad9, value => value / 2);
        EventMachine machine = new(bound, new Probe(), new byte[2048]);
        machine.Tick();
        Require(machine.MapVariables[9] == 33 && machine.MapVariables[8] == 33, "the preceding store runs before the adjustment and its first consumer");
        machine.MapVariables[10] = 0xfe;
        machine.MapVariables[11] = 0xff;
        Probe host = new();
        EventMachine restored = new(bound, host, new byte[2048]);
        restored.Restore(machine.Capture());
        restored.Tick();
        Require(restored.MapVariables[10] == 0xff && restored.MapVariables[11] == 0xff && host.Commands.SequenceEqual([0x60, 0x61]), "signed words keep both bytes and update before the comparison");
        EventMachine ordinary = new(source, new Probe(), new byte[2048]);
        ordinary.Tick();
        Require(ordinary.MapVariables[8] == 30, "the source program and unrelated scripts remain unchanged");
        ExpectInvalid(() => bound.WithMapUpdate(0, 15, 0x09d5, value => value));
        ExpectInvalid(() => source.WithMapUpdate(0, 15, 0x09d4, value => value));
        ExpectInvalid(() => source.WithMapUpdate(0, 15, 0x07d5, value => value));
        ExpectInvalid(() => source.WithMapUpdate(0, 17, 0x09d5, value => value));
        ExpectInvalid(() => source.WithMapUpdate(0, 23, 0x4fd9, value => value));
    }

    private static void TestMapStoreGuard()
    {
        byte[] source = Build(Script((0,
        [
            5, 0xD5, 12, 125, 9, 0, 44, 127,
            0,
            5, 0xD5, 12, 125, 4, 0, 44, 127,
            2, 1, 0, 0x60, 0x61, 4
        ])));
        EventProgram program = EventProgram.Parse(source);
        const int address = 16;
        EventProgram guarded = program.SuppressMapByteAssignment(0, address, 7);
        Probe ordinary = new();
        EventMachine original = new(program, ordinary, new byte[2048]);
        original.Tick();
        EventSnapshot saved = original.Capture();
        original.Tick();
        Require(original.MapVariables[12] == 4 && ordinary.Commands.SequenceEqual([0x60, 0x61]), "ordinary stores still assign and produce their value");

        Probe host = new();
        EventMachine resumed = new(guarded, host, new byte[2048]);
        resumed.Restore(saved);
        resumed.Tick();
        Require(resumed.MapVariables[12] == 9 && host.Commands.SequenceEqual([0x61]), "the guarded store keeps the earlier value and supplies zero to the following branch");

        ExpectInvalid(() => program.SuppressMapByteAssignment(1, address, 7));
        ExpectInvalid(() => program.SuppressMapByteAssignment(0, address - 1, 7));
        ExpectInvalid(() => program.SuppressMapByteAssignment(0, address + 1, 7));
        ExpectInvalid(() => program.SuppressMapByteAssignment(0, address, 8));
        ExpectInvalid(() => program.SuppressMapByteAssignment(0, int.MaxValue, 7));
        foreach ((int offset, byte value) in new (int, byte)[] { (0, 0xD4), (1, 80), (2, 126), (4, 1), (5, 47), (6, 0) })
        {
            byte[] statement = [5, 0xD5, 0, 125, 8, 0, 44, 127, 4];
            statement[1 + offset] = value;
            EventProgram malformed = EventProgram.Parse(Build(Script((0, statement))));
            ExpectInvalid(() => malformed.SuppressMapByteAssignment(0, 7, 7));
        }
    }

    private static void AssignToValue()
    {
        Probe host = new();
        EventMachine machine = Machine(host, Script((0,
        [
            // The assignment expression produces its right operand. The left
            // operand is the current signal value and has no backing storage.
            5, 0xD5, 1, 122, 8, 125, 9, 0, 44, 44, 127,
            5, 0xD5, 2, 122, 8, 44, 127,
            5, 0xD5, 3, 125, 1, 0, 125, 8, 0, 47, 44, 127,
            4
        ])));
        machine.Tick();
        Require(machine.MapVariables[1] == 9 && machine.MapVariables[2] == 24 && machine.MapVariables[3] == 8, "assignments to computed values preserve the expression result without a store");
    }

    private static void EvaluateOperands()
    {
        Probe host = new();
        EventMachine machine = Machine(host, Script((0,
        [
            // Global byte 300 = 7, map word 5 = -3, private byte 0 = 11.
            5, 0xF4, 44, 1, 125, 7, 0, 44, 127,
            5, 0xD9, 5, 125, 253, 255, 44, 127,
            5, 0xD6, 0, 125, 11, 0, 44, 127,
            // Set map bit 14 without disturbing adjacent bits.
            5, 0xC5, 14, 125, 1, 0, 44, 127,
            // Mix immediate and expression operands. Compound assignment
            // and postfix increment must both preserve their result.
            0x70, 10, 4, 0xF4, 44, 1, 0xD9, 5, 50, 127, 0, 0, 128, 0xD6, 0, 4, 127,
            0x71, 7, 0xD6, 0, 127, 122, 8, 127, 120, 255, 4, 127,
            // Extended opcode with no operands must leave the return intact.
            255, 2, 4
        ])));
        machine.MapVariables[1] = 1;
        machine.Tick();
        Require(host.Values.SequenceEqual([4, 4, -8388608, 11, 12, 24, 104]), "operand widths, masks and expression order");
        Require(machine.Globals[300] == 4 && machine.MapVariables[1] == 65, "variable memory writes");
        Require(host.Commands.SequenceEqual([0x70, 0x71, 0x102]), "extended and operand-free instructions");
    }

    private static void Branch()
    {
        Probe host = new();
        EventMachine machine = Machine(host, Script((0,
        [
            5, 0xD4, 0, 6, 125, 4, 0, 24, 127,
            3, 244, 255,
            5, 0xD4, 0, 125, 3, 0, 32, 127,
            2, 1, 0, 0x60, 0x61, 4
        ])));
        machine.Tick();
        Require(machine.Globals[0] == 4 && host.Commands.SequenceEqual([0x61]), "signed backward branch and conditional skip");

        TestSwitch([11, 2, 254, 255, 9, 0, 11, 0, 13, 0], -1, 0x62);
        TestSwitch([13, 2, 0, 254, 255, 9, 0, 11, 0, 13, 0], -2, 0x61);
        TestSwitch([11, 2, 254, 255, 9, 0, 11, 0, 13, 0], 3, 0x60);
        TestSwitch([6, 2, 8, 0, 1, 0, 10, 0, 5, 0, 12, 0], 5, 0x62);
        TestSwitch([6, 2, 8, 0, 1, 0, 10, 0, 5, 0, 12, 0], 4, 0x60);
    }

    private static void TestSwitch(byte[] instruction, short input, int expected)
    {
        Probe host = new();
        EventMachine machine = Machine(host, Script((0, [5, 125, (byte)input, (byte)(input >> 8), 127, .. instruction, 0x60, 4, 0x61, 4, 0x62, 4])));
        machine.Tick();
        Require(host.Commands.SequenceEqual([expected]), "switch dispatch");
    }

    private static void RetryAndStop()
    {
        Probe host = new();
        byte[] root = Script((0, [9, 1, 7, 0x73, 1, 125, 250, 0, 97, 127, 0x74, 0x60, 4]));
        EventMachine machine = Machine(host, root, Script((0, [0x61, 4])));
        machine.ControlId = 7;
        machine.Tick();
        Require(host.Commands.SequenceEqual([0x73]), "retry yields after reading its operands");
        machine.Tick();
        Require(host.Commands.SequenceEqual([0x73, 0x73, 0x74]) && host.Values.SequenceEqual([7, 7]), "retry re-reads operands and stop halts the tick");
        machine.Tick();
        Require(host.Commands.TakeLast(2).SequenceEqual([0x60, 0x61]), "stop consumed the command without processing other objects");
    }

    private static void InterruptAndRestore()
    {
        byte[] root = Script((0, [9, 1, 5, 4]), (1, [0x14, 0, 4, 5, 3, 0x60, 4]), (2, [0x22, 0, 4, 0x61, 4]));
        byte[] actor = Script((0, [4]), (3, [0x22, 0, 2, 0x62, 4]), (4, [0x63, 4]));
        Probe host = new();
        EventMachine machine = Machine(host, root, actor);
        machine.Tick();
        Require(machine.Find(5) is { Kind: EventObjectKind.Actor, Level: 0 }, "deferred initialization");
        machine.Tick();
        Require(machine.Find(5) is { Level: 7 } && machine.Find(0)?.WaitingFor == null, "synchronous call retries a busy target");
        machine.Tick();
        Require(machine.Find(5) is { WaitFrames: 1, SenderId: 0, Level: 4 } && machine.Find(0)?.WaitingFor == 5, "synchronous wait");
        Require(!machine.Request(5, 4, 4) && !machine.Request(5, 20, 2), "priority and missing function");
        Require(machine.Request(5, 4, 2) && machine.Request(0, 2, 3), "nested requests");

        EventSnapshot snapshot = JsonSerializer.Deserialize<EventSnapshot>(JsonSerializer.Serialize(machine.Capture()))!;
        machine.Globals[99] = 50;
        ExpectInvalid(() => machine.Restore(snapshot with { ProgramHash = "mismatch" }));
        EventObjectSnapshot first = snapshot.Objects[0];
        EventObjectSnapshot invalid = first with { Current = first.Current with { ProgramCounter = 0 } };
        ExpectInvalid(() => machine.Restore(snapshot with { Objects = [invalid] }));
        Require(machine.Globals[99] == 50 && machine.Objects.Count == 2, "rejection leaves the VM intact");

        Probe resumedHost = new();
        EventMachine resumed = Machine(resumedHost, root, actor);
        resumed.Restore(snapshot);
        Require(resumed.Globals[99] == 0 && resumedHost.Created == 0, "restore has no initialization side effects");
        for (int i = 0; i < 6; i++)
        {
            machine.Tick();
            resumed.Tick();
        }

        Require(resumedHost.Commands.SequenceEqual([0x63, 0x62, 0x61, 0x60]) && host.Commands.SequenceEqual(resumedHost.Commands), "return wakes an interrupted caller");
        Require(resumed.Find(0) is { ProgramCounter: -1, WaitingFor: null }, "idle after return");
    }

    private static void RunSequence()
    {
        Probe host = new();
        EventMachine machine = Machine(host, Script((0, [0x43, 0, 1, 0x44, 0x60, 4])), Script((0, [0x72, 0, 255, 0x1C, 0, 255])));
        machine.Tick();
        Require(machine.Objects.Count == 2 && machine.Objects[1].Kind == EventObjectKind.Sequence, "spawn shared script");
        machine.Tick();
        Require(machine.Objects.Count == 1 && host.Values.SequenceEqual([0, 0]) && host.Deleted == 1, "shared script owner and self deletion");
        machine.Tick();
        Require(host.Commands.SequenceEqual([0x72, 0x60]), "shared wait resumes on the following tick");
    }

    private static void WaitForHost()
    {
        Probe host = new();
        EventMachine machine = Machine(host, Script((0, [4]), (1, [0x60, 4]), (3, [0x61, 4])));
        machine.Tick();
        host.WaitingLevel = 7;
        machine.Tick();
        Require(host.Commands.Count == 0 && machine.Request(0, 3, 1), "waiting thread permits an interrupt");
        machine.Tick();
        machine.Tick();
        Require(host.Commands.SequenceEqual([0x61]), "host wait is scoped to the interrupted priority");
        host.WaitingLevel = null;
        machine.Tick();
        Require(host.Commands.SequenceEqual([0x61, 0x60]), "host wait resumes the suspended function");
    }

    private static void TestBattleLists()
    {
        byte[] root = Script((0,
        [
            // Filter a sparse mask by inclusive and strict comparisons on a signed stat.
            5, 0xD4, 0, 121, 3, 41, 36, 125, 10, 0, 30, 44, 127,
            5, 0xD4, 1, 121, 3, 41, 36, 125, 10, 0, 28, 44, 127,
            5, 0xD4, 2, 121, 3, 41, 36, 125, 10, 0, 34, 44, 127,
            5, 0xD4, 3, 121, 3, 41, 36, 76, 44, 127,
            5, 0xD4, 4, 121, 3, 41, 36, 75, 44, 127,
            5, 0xD4, 5, 121, 3, 41, 36, 43, 44, 127,
            5, 0xD4, 6, 121, 3, 41, 47, 125, 1, 0, 85, 44, 127,
            5, 0xD4, 7, 121, 3, 41, 47, 46, 127,
            5, 0xD4, 8, 121, 3, 77, 44, 127,
            5, 0xD4, 9, 121, 4, 42, 44, 127,
            // System lists use three address bits and unsigned WORD storage.
            5, 121, 5, 125, 36, 0, 44, 127,
            5, 121, 14, 125, 255, 255, 44, 127,
            5, 0xDC, 10, 121, 6, 44, 127,
            // Assign and add to each selected slot. Empty lists make no writes.
            5, 121, 3, 41, 39, 125, 64, 0, 45, 127,
            5, 121, 3, 41, 39, 125, 2, 0, 57, 127,
            5, 125, 0, 0, 41, 39, 125, 1, 0, 45, 127,
            9, 1, 128, 4
        ]));
        byte[] actor = Script((0, [4]), (5, [0x38, 0, 2, 4]), (6, [0x38, 0, 3, 4]), (7, [0x38, 0, 4, 4]), (9, [0x38, 0, 5, 4]));
        BattleProbe probe = new() { ActiveMask = 0xD3 };
        probe.Stats[4, 36] = 10;
        probe.Stats[6, 36] = -1;
        probe.Stats[7, 36] = 10;
        probe.Stats[6, 47] = 1;
        probe.Stats[7, 47] = 4;
        EventMachine machine = probe.Start(EventProgram.Parse(Build(root, actor)));
        machine.Tick();
        Require(machine.Globals.AsSpan(0, 10).SequenceEqual(new byte[] { 208, 64, 144, 64, 16, 10, 144, 192, 64, 5 }), "list comparisons, tie breaking, selection and counting");
        EventSnapshot words = machine.Capture();
        machine.Restore(words);
        Require(words.SystemList[5] == 36 && words.SystemList[6] == ushort.MaxValue && machine.Globals[10] == 255 && machine.Globals[11] == 255, "list six is an independent word across a save");
        Require(probe.Stats[4, 39] == 66 && probe.Stats[5, 39] == 0 && probe.Stats[6, 39] == 66 && probe.Stats[7, 39] == 66, "member writes preserve physical indices");
        machine.Tick();
        Require(machine.RequestBattleAction(4, BattleEvent.Reaction) && machine.RequestBattleAction(4, BattleEvent.Counter, 2), "counter interrupts reaction");
        Require(machine.TargetMask == 2, "counter publishes the triggering caster");
        Require(!machine.RequestBattleAction(4, BattleEvent.Counter, 1) && machine.TargetMask == 1, "an equal priority request cannot enter but still publishes the most recent source");
        machine.Tick();
        Require(probe.Actions.Single() == (0x38, 16, 1, 3), "the interrupted actor reads the common source selector at execution");
        Require(machine.RequestBattleAction(4, BattleEvent.Death, 1), "death event has the highest priority");
        machine.Tick();
        Require(probe.Actions[^1] == (0x38, 16, 1, 5), "death request selects the triggering caster");
    }

    private static void TestInstalledBattleScripts(string root, UnityArchive events)
    {
        using UnityArchive scenes = UnityArchive.Open(Path.Combine(root, "StreamingAssets", "p0data2.bin"));
        bool openingChecked = false;
        foreach ((string path, UnityObject asset) in events.Assets)
        {
            if (!path.StartsWith("assets/resources/commonasset/eventengine/eventbinary/battle/us/evt_battle_th_", StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".eb.bytes", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string name = Path.GetFileName(path)[..^".eb.bytes".Length];
            string directory = $"assets/resources/battlemap/battlescene/{name}/";
            BattleScene scene = BattleScene.Read(scenes.ReadTextAsset(scenes.Assets[directory + "dbfile0000.raw16.bytes"]));
            EventProgram program = EventProgram.Parse(events.ReadTextAsset(asset));
            foreach (BattlePattern pattern in scene.Patterns)
            {
                BattleProbe host = new(scene, pattern);
                EventMachine machine = host.Start(program);
                for (int tick = 0; tick < 6; tick++)
                {
                    machine.Tick();
                }

                Require(host.Phase == 4 && machine.Objects.Count(actor => actor.BattleSlot >= 4) == pattern.Spawns.Count, $"battle initialization for {name}");
                Require(machine.RequestBattleAction(4, BattleEvent.Turn) && !machine.RequestBattleAction(4, BattleEvent.Turn), $"ATB request for {name}");
                EventSnapshot pending = machine.Capture();
                BattleProbe resumedHost = host.Fork();
                EventMachine resumed = resumedHost.Start(program);
                resumed.Restore(pending);
                int initialCount = host.Actions.Count;
                machine.Tick();
                resumed.Tick();
                Require(host.Actions.Count == initialCount, "ATB function is scheduled after the event pass");
                machine.Tick();
                resumed.Tick();
                Require(host.Actions.Count == initialCount + 1 && host.Actions[^1].Opcode == 0x38 && host.Actions[^1].Actor == 16 && host.Actions[^1].Target != 0, $"enemy command for {name}");
                Require(host.Actions[^1].Attack < scene.Attacks.Count && resumedHost.Actions.Single() == host.Actions[^1], $"restored ATB action for {name}");

                if (scenes.Assets.ContainsKey(directory + "336.raw17.bytes"))
                {
                    TestOpeningBattle(host, machine, program);
                    openingChecked = true;
                }
            }
        }

        Require(openingChecked, "opening battle scripts");
    }

    private static void TestOpeningBattle(BattleProbe host, EventMachine machine, EventProgram program)
    {
        Require(host.Stats[5, 53] == 1 && host.Stats[6, 53] == 1 && host.Stats[5, 52] == 0 && host.Stats[6, 52] == 0, "mask fragments hidden during the opening fight");
        host.Stats[4, 36] = 10001;
        host.Stats[0, 47] |= 512;
        machine.Tick();
        Require(host.Phase == 4 && (machine.Globals[199] & 2) != 0, "lead enemy above the scripted HP threshold and party status carried to the result");
        host.Stats[4, 36]--;
        for (int i = 0; i < 10 && host.Result == 0; i++)
        {
            machine.Tick();
        }

        Require(host.Actions.TakeLast(3).SequenceEqual([(0xE5, 16, 16, 3), (0xE5, 32, 32, 5), (0xE5, 64, 64, 7)]), "mask break command order");
        Require(host.Stats[5, 53] == 0 && host.Stats[6, 53] == 0 && host.Stats[4, 59] == 32 && host.Result == 1, "scripted battle end at the HP threshold");

        BattleProbe after = new() { IsResult = true };
        EventMachine result = after.Start(program);
        result.Tick();
        Require(after.Closed && !after.Terminated, "result event closes windows and waits");
        for (int i = 0; i < 5; i++)
        {
            result.Tick();
        }

        Require(after.Terminated && result.Objects.Count == 1, "result event terminates without spawning the formation");

        BattleProbe withStatus = new() { IsResult = true };
        EventMachine dialogue = withStatus.Start(program, machine.Globals);
        for (int i = 0; i < 10 && !withStatus.Terminated; i++)
        {
            dialogue.Tick();
        }

        Require(withStatus.Terminated && withStatus.Message == 19 && after.Message == null, "result event branches on the preserved status flag");
    }

    private static void ValidateInstalledPrograms(string gameRoot)
    {
        using UnityArchive archive = UnityArchive.Open(Path.Combine(gameRoot, "StreamingAssets", "p0data7.bin"));
        int parsed = 0;
        foreach ((string path, UnityObject asset) in archive.Assets)
        {
            if (path.Contains("/eventbinary/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".eb.bytes", StringComparison.OrdinalIgnoreCase))
            {
                EventProgram.Parse(archive.ReadTextAsset(asset));
                parsed++;
            }
        }

        Require(parsed > 0, "installed event binaries");
        TestInstalledBattleScripts(gameRoot, archive);
    }

    private static EventMachine Machine(Probe host, params byte[][] scripts)
    {
        return new EventMachine(EventProgram.Parse(Build(scripts)), host, new byte[2048]);
    }

    private static byte[] Build(params byte[][] scripts)
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write("EV"u8);
        writer.Write((byte)2);
        writer.Write((byte)scripts.Length);
        stream.Position = 128;
        int offset = scripts.Length * 8;
        foreach (byte[] script in scripts)
        {
            writer.Write((ushort)offset);
            writer.Write((ushort)script.Length);
            writer.Write(8);
            offset += script.Length;
        }

        foreach (byte[] script in scripts)
        {
            writer.Write(script);
        }

        return stream.ToArray();
    }

    private static byte[] Script(params (int Tag, byte[] Body)[] functions)
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write((byte)0);
        writer.Write((byte)functions.Length);
        int displacement = functions.Length * 4;
        foreach ((int tag, byte[] body) in functions)
        {
            writer.Write((ushort)tag);
            writer.Write((ushort)displacement);
            displacement += body.Length;
        }

        foreach (var function in functions)
        {
            writer.Write(function.Body);
        }

        return stream.ToArray();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Event test failed: {message}.");
        }
    }

    private static void ExpectInvalid(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidDataException)
        {
            return;
        }

        throw new InvalidOperationException("Expected an invalid event resource or snapshot.");
    }

    // Deterministic host for testing the VM, with immediate command acknowledgement.
    private sealed class BattleProbe : IEventHost, IBattleEventHost
    {
        private EventMachine _machine = null!;
        internal readonly List<(int Opcode, int Actor, int Target, int Attack)> Actions = [];
        internal int[,] Stats { get; private init; } = new int[8, 128];
        internal int Phase { get; private set; } = 1;
        internal int Result { get; private set; }
        internal bool IsResult { get; init; }
        internal bool Terminated { get; private set; }
        internal bool Closed { get; private set; }
        internal int? Message { get; private set; }
        public int ActiveMask { get; init; }

        internal BattleProbe()
        {
        }

        internal BattleProbe(BattleScene scene, BattlePattern pattern)
        {
            ActiveMask = (16 << pattern.Spawns.Count) - 1;
            for (int i = 0; i < 4; i++)
            {
                Stats[i, 66] = i;
            }

            for (int i = 0; i < pattern.Spawns.Count; i++)
            {
                BattleSpawn spawn = pattern.Spawns[i];
                BattleMonster monster = scene.Monsters[spawn.MonsterIndex];
                int slot = 4 + i;
                Stats[slot, 35] = monster.MaxHp;
                Stats[slot, 36] = monster.MaxHp;
                Stats[slot, 38] = monster.MaxMp;
                Stats[slot, 39] = 1000;
                Stats[slot, 46] = (int)(monster.InitialStatuses >> 24);
                Stats[slot, 47] = (int)(monster.InitialStatuses & 0xFFFFFF);
                Stats[slot, 52] = spawn.Targetable ? 1 : 0;
                Stats[slot, 54] = 1;
                Stats[slot, 70] = i;
            }
        }

        internal EventMachine Start(EventProgram program, byte[]? globals = null)
        {
            _machine = new EventMachine(program, this, globals ?? new byte[2048], this);
            return _machine;
        }

        internal BattleProbe Fork()
        {
            return new BattleProbe { ActiveMask = ActiveMask, Phase = Phase, Stats = (int[,])Stats.Clone() };
        }

        public int ReadMember(int slot, int property) => Stats[slot, property];

        public void WriteMember(int slot, int property, int value)
        {
            Stats[slot, property] = value;
        }

        public int ReadSystem(int index)
        {
            return index switch
            {
                0 => 144,
                25 or 31 => 0,
                26 => IsResult ? 1 : 0,
                30 => Phase,
                40 => 24,
                _ => throw new NotSupportedException($"Unexpected battle system variable {index}.")
            };
        }

        public int ReadObject(int id, int property) => throw new NotSupportedException();

        public int Evaluate(EventObject actor, int operation, int[] operands) => throw new NotSupportedException();

        public EventResult Execute(EventObject actor, int opcode, EventArguments args)
        {
            switch (opcode)
            {
                case 0x4A:
                {
                    int command = args.Byte();
                    int value = args.Int16();
                    if (command == 33)
                    {
                        Result = value;
                    }

                    Phase = command switch
                    {
                        32 => 1,
                        33 => 7,
                        35 => 4,
                        36 or 37 => Phase,
                        _ => throw new NotSupportedException($"Unexpected battle command {command}.")
                    };
                    break;
                }
                case 0x38:
                case 0xE5:
                    Actions.Add((opcode, actor.ActorMask, _machine.TargetMask, args.Byte()));
                    break;
                case 0x1F:
                    args.Byte();
                    args.Byte();
                    Message = args.UInt16();
                    break;
                case 0xEC:
                    for (int i = 0; i < 6; i++)
                    {
                        args.Byte();
                    }

                    break;
                case 0xEB:
                    Closed = true;
                    break;
                case 0xE1:
                    Terminated = true;
                    return EventResult.Stop;
                default:
                    throw new NotSupportedException($"Unexpected battle opcode {opcode}.");
            }

            return EventResult.Continue;
        }
    }

    private sealed class Probe : IEventHost
    {
        internal readonly List<int> Commands = [];
        internal readonly List<int> Values = [];
        internal int Created;
        internal int Deleted;
        internal int? WaitingLevel;

        public bool IsWaiting(EventObject thread) => thread.Level == WaitingLevel;

        public void OnCreated(EventObject actor)
        {
            Created++;
        }

        public void OnDeleted(EventObject actor)
        {
            Deleted++;
        }

        public int ReadSystem(int index) => 3 * index;

        public int ReadObject(int id, int property) => 100 + id + property;

        public int Evaluate(EventObject actor, int operation, int[] operands)
        {
            return operation == 97 ? operands[0] : throw new NotSupportedException();
        }

        public EventResult Execute(EventObject actor, int opcode, EventArguments args)
        {
            Commands.Add(opcode);
            switch (opcode)
            {
                case 0x70:
                    Values.AddRange([args.Byte(), args.Int16(), args.Int24(), args.UInt24()]);
                    break;
                case 0x71:
                    Values.AddRange([args.Byte(), args.Int16(), args.Int16()]);
                    break;
                case 0x73:
                    Values.Add(args.Byte());
                    return Values.Count == 1 ? EventResult.Retry : EventResult.Continue;
                case 0x74:
                    return EventResult.Stop;
                case 0x72:
                    Values.AddRange([actor.Id, args.ObjectId()]);
                    break;
            }

            return EventResult.Continue;
        }
    }
}
