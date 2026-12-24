using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record BattleNativeRenzokukenBlock(byte ShowBar, ImmutableArray<byte> Segments, BattleNativeRenzokukenTimeline Timeline)
{
    public int EndOffset { get; init; }
}

public static partial class NativeBattleRenzokukenRules
{
    /// <summary>504BB0 AB scans the reached pose bytes through A1; A0 separates contact segments.</summary>
    public static BattleNativeRenzokukenBlock ReadBlock(ReadOnlySpan<byte> program, int opcodeOffset, IReadOnlyList<byte> animationFrameCounts, int attackPoseDivisor = 1)
    {
        int end = ReadBlockEnd(program, opcodeOffset);
        if (attackPoseDivisor is not (1 or 2))
        {
            throw new InvalidDataException("A gunblade attack pose requires native or double-rate animation frames.");
        }
        // 5094D0 reads each actor pose separately. Embedded Limit animations already supply native frame counts.
        int divisor = program[opcodeOffset + 1] == 0 ? attackPoseDivisor : 1;
        List<byte> segments = [1];
        for (int position = opcodeOffset + 2; position < end - 1; position++)
        {
            byte opcode = program[position];
            if (opcode == 0xA0)
            {
                segments.Add(0);
            }
            else if (opcode < 0x80)
            {
                if (opcode >= animationFrameCounts.Count)
                {
                    throw new InvalidDataException("Native AB pose selector lacks its BYTE animation frame count.");
                }
                int frames = (animationFrameCounts[opcode] + divisor - 1) / divisor;
                segments[^1] = unchecked((byte)(segments[^1] + frames));
            }
        }
        ImmutableArray<byte> lengths = segments.ToImmutableArray();
        return new(program[opcodeOffset + 1], lengths, Timeline(lengths)) { EndOffset = end };
    }

    internal static int ReadBlockEnd(ReadOnlySpan<byte> program, int opcodeOffset)
    {
        if (opcodeOffset < 0 || opcodeOffset + 1 >= program.Length || program[opcodeOffset] != 0xAB)
        {
            throw new InvalidDataException("Renzokuken timing requires an actual reached AB opcode and its display operand.");
        }
        int first = opcodeOffset + 2;
        int terminator = program[first..].IndexOf((byte)0xA1);
        return terminator < 0 ? throw new InvalidDataException("Native AB timing block has no A1 terminator in its original sequence.") : first + terminator + 1;
    }
}
