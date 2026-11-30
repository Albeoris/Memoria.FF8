using System.Numerics;
using Albeoris.Games.FF8.Jsm;

namespace Memoria.FF8.Events;

public sealed record NativeRepeatedPressLoop(long Fiber, int Ticks, int Presses, int Limit);

public sealed partial class EventEngine
{
    private const int MaximumRecognizedRepeatCallbacks = 600;

    public NativeRepeatedPressLoop? ReadNativeRepeatedPressLoop(ScriptedInputQuery query)
    {
        if (program is null || query is not { Opcode: "KEYON", Mask: int mask } || mask is <= 0 or > ushort.MaxValue || !BitOperations.IsPow2((uint)mask))
        {
            return null;
        }
        int operation = query.Operation;
        if (operation < 5 || operation >= program.Operations.Count - 15)
        {
            return null;
        }
        Fiber[] owners = fibers.Where(fiber => !fiber.Complete && fiber.ObjectId == query.ObjectId && fiber.Script.Id == query.ScriptId && fiber.Position >= operation - 5 && fiber.Position <= operation + 11).Take(2).ToArray();
        if (owners is not [var fiber] || !Enumerable.Range(operation - 5, 21).All(fiber.Script.ContainsOperation))
        {
            return null;
        }
        IReadOnlyList<JsmOperation> code = program.Operations;
        int tick = code[operation - 5].Parameter;
        int limit = code[operation - 4].Parameter;
        int press = code[operation + 3].Parameter;
        int required = code[operation + 13].Parameter;
        if (tick is < 1 or > 7 || press is < 1 or > 7 || tick == press || limit is < 2 or > MaximumRecognizedRepeatCallbacks || required < 1 || required > limit / 2 ||
            !Matches(-5, Jsm.Opcode.PSHI_L, tick) || !Matches(-4, Jsm.Opcode.PSHN_L, limit) || !Matches(-3, Jsm.Opcode.CAL, 10) || !Jumps(-2, Jsm.Opcode.JPF, 12) ||
            !Matches(-1, Jsm.Opcode.PSHN_L, mask) || code[operation].Opcode != Jsm.Opcode.KEYON || !Matches(1, Jsm.Opcode.PSHI_L, 0) || !Jumps(2, Jsm.Opcode.JPF, 7) ||
            !AddsOne(3, press) || !AddsOne(7, tick) || !Jumps(11, Jsm.Opcode.JMP, -5) ||
            !Matches(12, Jsm.Opcode.PSHI_L, press) || !Matches(13, Jsm.Opcode.PSHN_L, required) || !Matches(14, Jsm.Opcode.CAL, 8) || code[operation + 15].Opcode != Jsm.Opcode.JPF)
        {
            return null;
        }
        if (fiber.Results.GetValueOrDefault(tick) is not { IsExact: true } elapsed || fiber.Results.GetValueOrDefault(press) is not { IsExact: true } hits)
        {
            return null;
        }
        int ticks = elapsed.RequireExact();
        int presses = hits.RequireExact();
        return ticks >= 0 && ticks <= limit && presses >= 0 && presses <= ticks ? new(fiber.Sequence, ticks, presses, limit) : null;

        bool Matches(int offset, Jsm.Opcode opcode, int parameter) => code[operation + offset].Opcode == opcode && code[operation + offset].Parameter == parameter;
        bool Jumps(int offset, Jsm.Opcode opcode, int target) => code[operation + offset].Opcode == opcode && JsmProgram.JumpTarget(operation + offset, code[operation + offset].Parameter) == operation + target;
        bool AddsOne(int offset, int register) => Matches(offset, Jsm.Opcode.PSHI_L, register) && Matches(offset + 1, Jsm.Opcode.PSHN_L, 1) && Matches(offset + 2, Jsm.Opcode.CAL, 0) && Matches(offset + 3, Jsm.Opcode.POPI_L, register);
    }
}
