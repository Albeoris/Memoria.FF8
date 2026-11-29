using System.Buffers.Binary;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;
using static Albeoris.Games.FF8.Jsm.Jsm.Opcode;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayDepartureChoiceTests
{
    [Theory]
    [InlineData(0, 2, 3)]
    [InlineData(1, 3, 2)]
    public void SelectsTheOriginalRelativeAnswerForAnUnambiguousDeparture(int comparedResult, int decline, int depart)
    {
        JsmProgram program = CreatePrompt(comparedResult, false, 917);
        Assert.Equal(new AutoPlayDepartureChoice(decline, depart), AutoPlayDepartureChoice.Read(program, 0, 0, 11, 25, 2, 3));
    }

    [Fact]
    public void LeavesTwoMeaningfulBranchesToOrdinaryChoicePolicy()
    {
        JsmProgram program = CreatePrompt(0, true, 917);
        Assert.Null(AutoPlayDepartureChoice.Read(program, 0, 0, 11, 25, 2, 3));
    }

    [Fact]
    public void RejectsATransferToADifferentFieldThanTheScriptPrepared()
    {
        JsmProgram program = CreatePrompt(0, false, 918);
        Assert.Null(AutoPlayDepartureChoice.Read(program, 0, 0, 11, 25, 2, 3));
    }

    private static JsmProgram CreatePrompt(int comparedResult, bool refusalWritesProgress, int transferField)
    {
        (Jsm.Opcode Code, int? Operand)[] instructions =
        [
            (LBL, 0), (PSHN_L, 917), (PREMAPJUMP2, null),
            (PSHN_L, 0), (PSHN_L, 25), (PSHN_L, 2), (PSHN_L, 3), (PSHN_L, 2), (PSHN_L, 3), (PSHN_L, 20), (PSHN_L, 140),
            (AASK, null), (PSHI_L, 0), (PSHN_L, comparedResult), (CAL, 6), (JPF, 5),
            refusalWritesProgress ? (PSHN_L, 271) : (NOP, null),
            refusalWritesProgress ? (POPM_W, 256) : (NOP, null),
            (UCON, null), (RET, 8),
            (PSHN_L, transferField), (PSHN_L, 401), (PSHN_L, -220), (PSHN_L, 0), (PSHN_L, 0), (MAPJUMP3, 225), (RET, 8)
        ];
        const int operationsOffset = 14;
        byte[] bytes = new byte[operationsOffset + instructions.Length * 4];
        bytes[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), operationsOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), checked((ushort)instructions.Length));
        for (int index = 0; index < instructions.Length; index++)
        {
            (Jsm.Opcode code, int? operand) = instructions[index];
            int encoded = operand is int value ? (int)code << 24 | value & 0xFFFFFF : (int)code;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(operationsOffset + index * 4), encoded);
        }
        return JsmProgram.Read(bytes);
    }
}
