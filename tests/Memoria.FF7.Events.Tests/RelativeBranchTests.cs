using System.Text.Json;
using Memoria.FF7.Events;

internal static class RelativeBranchTests
{
    public static void Run()
    {
        CheckExecution(0x10, 5, 9);
        CheckExecution(0x11, 5, 300);
        CheckExecution(0x12, 9, 5);
        CheckExecution(0x13, 300, 5);

        CheckExecution(0x10, 5, 6);
        CheckExecution(0x11, 5, 6);
        CheckExecution(0x12, 5, 5);
        CheckExecution(0x13, 5, 5);
        CheckWrappedExecution(0x11, 65533, 65538, 2);
        CheckWrappedExecution(0x13, 1, -1, 65535);
        CheckTruncated([0, 0x10]);
        CheckTruncated([0, 0x11]);
        CheckTruncated([0, 0x11, 4]);
        CheckTruncated([0, 0x12]);
        CheckTruncated([0, 0x13]);
        CheckTruncated([0, 0x13, 4]);
        Console.WriteLine("PASS FFVII relative branch operand widths, analysis bounds, yield and cold continuation");
    }

    private static void CheckExecution(byte opcode, int pc, int destination)
    {
        byte[] code = new byte[512];
        WriteBranch(code, opcode, pc, destination);
        bool backward = opcode >= 0x12;
        if (destination != pc && destination != pc + 1)
        {
            code[destination] = 0x5F;
        }
        Check(FieldRelativeBranch.TryRead(code, pc, out FieldRelativeBranch branch) && branch == new FieldRelativeBranch(destination, pc + ((opcode & 1) == 1 ? 3 : 2), backward), "The decoded branch operands disagree with their native coordinates.");
        FieldProgram program = Program(code, pc);
        FieldMachine machine = Start(program);
        Check(machine.AnalyzeScript(0, 1) is { Complete: true } analysis && analysis.ProgramCounters.Contains(destination), "Analysis failed to visit the branch destination.");
        Check(machine.AnalyzeEntryDependencies(0, 1).Complete, "Entry dependency analysis rejected the bounded branch.");
        List<int> instructions = [];
        machine.InstructionExecuted += (_, priority, offset, _) =>
        {
            if (priority == 1)
            {
                instructions.Add(offset);
            }
        };
        machine.AdvanceTick();
        if (backward)
        {
            Check(instructions.SequenceEqual([pc]) && machine.Capture().Entities[0].ProgramCounter == destination, "A backward branch must yield at its exact destination.");
        }
        else
        {
            Check(instructions.SequenceEqual([pc, destination]), "A forward branch must continue in its original tick.");
        }
        FieldMachine restored = FieldMachine.Restore(program, JsonSerializer.Deserialize<FieldVmSnapshot>(JsonSerializer.Serialize(machine.Capture()))!);
        machine.AdvanceTick();
        restored.AdvanceTick();
        Check(JsonSerializer.Serialize(machine.Capture()) == JsonSerializer.Serialize(restored.Capture()), "A cold field VM lost its branch continuation.");
    }

    private static void CheckWrappedExecution(byte opcode, int pc, int destination, int wrapped)
    {
        byte[] code = new byte[65536];
        code[wrapped] = 0x5F;
        WriteBranch(code, opcode, pc, destination);
        FieldMachine machine = Start(Program(code, pc));
        FieldScriptAnalysis analysis = machine.AnalyzeScript(0, 1);
        Check(analysis.Complete && analysis.ProgramCounters.Contains(wrapped), "Full analysis must keep its native 16-bit PC.");
        Check(!machine.AnalyzeEntryDependencies(0, 1).Complete, "Entry dependency analysis must reject a destination outside the section.");
        int visited = -1;
        machine.InstructionExecuted += (_, priority, offset, _) =>
        {
            if (priority == 1)
            {
                visited = offset;
            }
        };
        machine.AdvanceTick();
        if (opcode == 0x13)
        {
            Check(machine.Capture().Entities[0].ProgramCounter == wrapped && visited == pc, "The native backward PC must wrap before yielding.");
            machine.AdvanceTick();
        }
        Check(visited == wrapped, "The VM did not execute the wrapped native destination.");
    }

    private static void CheckTruncated(byte[] code)
    {
        FieldMachine machine = Start(Program(code, 1));
        Check(!FieldRelativeBranch.TryRead(code, 1, out _), "A truncated branch has no destination.");
        Check(!machine.AnalyzeScript(0, 1).Complete && !machine.AnalyzeEntryDependencies(0, 1).Complete, "Truncated operands cannot prove a complete script.");
        try
        {
            machine.AdvanceTick();
        }
        catch (FieldExecutionException error) when (error.Context.ProgramCounter == 1 && error.Context.Opcode == code[1] &&
            error.InnerException is InvalidDataException && error.InnerException.Message == $"FFVII bytecode read outside section at {code.Length:X4}.")
        {
            return;
        }
        throw new InvalidOperationException("The VM must report the original opcode and the first missing operand.");
    }

    private static void WriteBranch(byte[] code, byte opcode, int pc, int destination)
    {
        int distance = opcode < 0x12 ? destination - (pc + 1) : pc - destination;
        code[pc] = opcode;
        code[pc + 1] = (byte)distance;
        if ((opcode & 1) != 0)
        {
            code[pc + 2] = (byte)(distance >> 8);
        }
    }

    private static FieldProgram Program(byte[] code, int entry)
    {
        ushort[] entries = new ushort[32];
        entries[1] = checked((ushort)entry);
        return new(code, [entries]);
    }

    private static FieldMachine Start(FieldProgram program)
    {
        FieldMachine machine = new(program);
        machine.Initialize();
        Check(machine.RequestExternalScript(0, 1).Started, "The authored branch script was not admitted.");
        return machine;
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
