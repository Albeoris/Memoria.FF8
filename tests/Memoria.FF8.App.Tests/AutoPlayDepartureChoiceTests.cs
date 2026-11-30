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

    [Theory]
    [InlineData(0, 173, 250)]
    [InlineData(1, 250, 173)]
    public void ReadsBothDestinationsFromTheOriginalDoorChoice(int comparedResult, int firstDestination, int lastDestination)
    {
        JsmProgram program = CreateTransferPrompt(comparedResult, 250);
        Assert.Equal(new AutoPlayTransferChoice("138:line:0", firstDestination, lastDestination), AutoPlayTransferChoice.Read(program, 138, 0, 7, 23, 20, 0, 1));
        Assert.Null(AutoPlayTransferChoice.Read(program, 138, 0, 6, 23, 20, 0, 1));
        Assert.Null(AutoPlayTransferChoice.Read(program, 138, 0, 7, 23, 21, 0, 1));
        Assert.Null(AutoPlayTransferChoice.Read(CreateTransferPrompt(comparedResult, 251), 138, 0, 7, 23, 20, 0, 1));
    }

    [Fact]
    public void OnlyAnAuthenticatedPreviousRouteReopensAnUnvisitedDestinationInTheSamePhase()
    {
        const string key = "138:884:11:100:900:20:0:1";
        AutoPlayRunState state = new();
        AutoPlayTransferChoice transfer = new("138:line:11", 173, 250);
        AutoPlayEventCoverage coverage = new() { ObservedConditionSignature = "guard" };
        coverage.Routes.Add(new("173:884", "different", false, [new(key, 0)]));
        Assert.Null(AutoPlayController.UnvisitedTransferRow(state, transfer, coverage, key, 0, 0, 1, "884"));
        coverage.Routes.Add(new("173:884", "guard", false, [new(key, 0)]));
        Assert.Equal(1, AutoPlayController.UnvisitedTransferRow(state, transfer, coverage, key, 0, 0, 1, "884"));
        Assert.Null(AutoPlayController.UnvisitedTransferRow(state, transfer, coverage, key, 0, 0, 1, "885"));
        state.Coverage.Visits.Add(new() { Visit = new("250:884", "garden") });
        Assert.Null(AutoPlayController.UnvisitedTransferRow(state, transfer, coverage, key, 0, 0, 1, "884"));
    }

    private static JsmProgram CreateTransferPrompt(int comparedResult, int preparedDestination)
    {
        (Jsm.Opcode Code, int? Operand)[] instructions =
        [
            (LBL, 0), (RET, 8), (LBL, 1), (RET, 8), (LBL, 2), (RET, 8), (LBL, 3), (RET, 8),
            (LBL, 4), (RET, 8), (LBL, 5), (RET, 8), (LBL, 6), (RET, 8), (LBL, 7),
            (PSHN_L, 0), (PSHN_L, 20), (PSHN_L, 0), (PSHN_L, 1), (PSHN_L, 0), (PSHN_L, 1), (PSHN_L, 10), (PSHN_L, 10),
            (AASK, 111), (PSHI_L, 0), (PSHN_L, comparedResult), (CAL, 6), (JPF, 10),
            (PSHN_L, 173), (PREMAPJUMP2, null), (PSHN_L, 173), (PSHN_L, -64), (PSHN_L, -2290), (PSHN_L, 1347), (PSHN_L, 0), (MAPJUMP3, 92), (JMP, 9),
            (PSHN_L, preparedDestination), (PREMAPJUMP2, null), (PSHN_L, 250), (PSHN_L, 11), (PSHN_L, 21), (PSHN_L, 0), (PSHN_L, 135), (MAPJUMP3, 34), (RET, 8)
        ];
        ushort[] pointers = [0, 2, 4, 6, 8, 10, 12, 14, (ushort)instructions.Length];
        return CreateProgram(instructions, pointers, door: true);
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
        return CreateProgram(instructions, [0, (ushort)instructions.Length], door: false);
    }

    private static JsmProgram CreateProgram((Jsm.Opcode Code, int? Operand)[] instructions, ushort[] pointers, bool door)
    {
        int operationsOffset = 10 + pointers.Length * 2;
        byte[] bytes = new byte[operationsOffset + instructions.Length * 4];
        bytes[door ? 1 : 3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), (ushort)operationsOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), (ushort)(pointers.Length - 2));
        for (int index = 0; index < pointers.Length; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10 + index * 2), pointers[index]);
        }
        for (int index = 0; index < instructions.Length; index++)
        {
            (Jsm.Opcode code, int? operand) = instructions[index];
            int encoded = operand is int value ? (int)code << 24 | value & 0xFFFFFF : (int)code;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(operationsOffset + index * 4), encoded);
        }
        return JsmProgram.Read(bytes);
    }
}
