using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeRelativeBranchOriginalTests
{
    public static void Run()
    {
        string path = Environment.GetEnvironmentVariable("MEMORIA_FF7_BRANCH_CONTINUATION") ?? throw new InvalidOperationException("Select an external native branch continuation.");
        string root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") ?? throw new InvalidOperationException("Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(root);
        byte[] source = File.ReadAllBytes(path);
        using MemoryStream input = new(source, writable: false);
        using Ff7Session original = Ff7Session.Restore(installation, CombinedSessionCodec.Read(input).Ff7!);
        string fieldName = original.Field.Name;
        using Ff7Session cold = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(original.Capture()))!);
        var observed = new List<(int Entity, int Priority, int Pc, byte Opcode)>();
        var repeated = new List<(int Entity, int Priority, int Pc, byte Opcode)>();
        original.Machine.InstructionExecuted += (entity, priority, pc, opcode) => observed.Add((entity, priority, pc, opcode));
        cold.Machine.InstructionExecuted += (entity, priority, pc, opcode) => repeated.Add((entity, priority, pc, opcode));
        for (int tick = 0; tick < 8; tick++)
        {
            original.AdvanceTick();
            cold.AdvanceTick();
            if (original.Field.Name != fieldName || cold.Field.Name != fieldName || !observed.SequenceEqual(repeated) ||
                JsonSerializer.Serialize(original.Machine.Capture()) != JsonSerializer.Serialize(cold.Machine.Capture()))
            {
                throw new InvalidOperationException("Cold restoration changed the original field instruction trace or snapshot.");
            }
            if (observed.FirstOrDefault(entry => entry.Opcode is >= 0x10 and <= 0x13) is { Opcode: >= 0x10 and <= 0x13 } branch)
            {
                ReadOnlySpan<byte> code = original.Field.Scripts.Data.Span;
                if (!FieldRelativeBranch.TryRead(code, branch.Pc, out var decoded))
                {
                    throw new InvalidOperationException("An executed original branch lost its native operand bytes.");
                }
                FieldScriptAnalysis analysis = original.Machine.AnalyzeScriptAtProgramCounter(branch.Entity, branch.Pc);
                if (!analysis.ProgramCounters.Contains(unchecked((ushort)decoded.Destination)) || !source.AsSpan().SequenceEqual(File.ReadAllBytes(path)))
                {
                    throw new InvalidOperationException("Read-only analysis lost the original destination or the external source changed.");
                }
                Console.WriteLine($"PASS installed field {fieldName}, entity {branch.Entity}, script priority {branch.Priority}, opcode {branch.Opcode:X2}, PC {branch.Pc:X4} to {decoded.Destination:X4}, {tick + 1} cold callback(s).");
                return;
            }
        }
        throw new InvalidOperationException("The selected original continuation did not reach a relative branch in eight callbacks.");
    }
}
