using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleCinematicRibbonInputResult(NativeBattleActionMatrix Matrix, NativeBattleScriptedColorRegisters Registers);

public static class NativeBattleCinematicRibbonInput
{
    public static NativeBattleScriptedColorRegisters Capture(NativeBattleWaterExecutionFrame frame, uint address, NativeBattleScriptedColorRegisters registers)
    {
        registers.Validate();
        Span<byte> raw = stackalloc byte[8];
        Span<bool> known = stackalloc bool[8];
        Read(frame, address, raw, known);
        return Publish(registers, raw, known);
    }

    internal static void Read(NativeBattleWaterExecutionFrame frame, uint address, Span<byte> raw, Span<bool> known)
    {
        if (address >= frame.TemporaryFrame.Address && (long)address - frame.TemporaryFrame.Address <= 0x180 - 8)
        {
            int offset = checked((int)(address - frame.TemporaryFrame.Address));
            frame.TemporaryFrame.ReadWithKnownness(offset, raw, known);
        }
        else if (address >= NativeBattleScriptedEffectMemory.Address && (long)address - NativeBattleScriptedEffectMemory.Address <= NativeBattleScriptedEffectMemory.Length - 8)
        {
            frame.Core.ReadWithKnownness(address, raw, known);
        }
        else
        {
            int offset = checked((int)(address - NativeBattleEffectNodeMemory.ArenaAddress));
            for (int index = 0; index < raw.Length; index++)
            {
                frame.Arena.ReadWithKnownness(offset + index, raw.Slice(index, 1), known.Slice(index, 1));
                if (!known[index])
                {
                    raw[index] = 0;
                }
            }
        }
    }

    internal static NativeBattleScriptedColorRegisters Publish(NativeBattleScriptedColorRegisters registers, ReadOnlySpan<byte> raw, ReadOnlySpan<bool> known)
    {
        return registers with { NormalInput = ImmutableArray.Create(raw), NormalInputKnown = known.Contains(false) ? ImmutableArray.Create(known) : null };
    }

    public static NativeBattleCinematicRibbonInputResult PrepareParent(NativeBattleActionMatrix basis, NativeBattleScriptedColorRegisters registers)
    {
        registers.Validate();
        byte[] input = registers.NormalInput?.ToArray() ?? throw new NotSupportedException("Native cinematic ribbon parent transform requires its retained packed V0 input.");
        bool[] known = registers.NormalInputKnown?.ToArray() ?? Enumerable.Repeat(true, 8).ToArray();
        if (known.Take(4).Any(value => !value))
        {
            throw new NotSupportedException("Native cinematic ribbon parent transform requires its actual retained V0 X/Y WORDs.");
        }
        Array.Clear(input, 4, 4);
        Array.Fill(known, true, 4, 4);
        registers = registers with { NormalInput = input.ToImmutableArray(), NormalInputKnown = null };
        NativeBattleVector point = new(BinaryPrimitives.ReadInt16LittleEndian(input), BinaryPrimitives.ReadInt16LittleEndian(input.AsSpan(2)), 0);
        NativeBattleFullMacVertex translated = NativeBattleGfMatrices.TransformMac460840(basis, point);
        return new(basis with { X = translated.X, Y = translated.Y, Z = translated.Z }, registers);
    }
}
