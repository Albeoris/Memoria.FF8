using System.Buffers.Binary;

namespace Memoria.FF8.Runtime;

/// <summary>The two signed-PC scheduling passes around an explicit finite command service.</summary>
public static class NativeBattleWaterScriptScheduler
{
    // Managed per-pass execution limits are independent of the physical slot banks.
    internal const int DefaultDiagnosticInstructionBudget = 16_384;
    internal const int DefaultDiagnosticTraversalBudget = 16_384;

    public static NativeBattleWaterExecutionFrame RunScriptPass(bool prePass, NativeBattleWaterExecutionFrame frame, Func<NativeBattleWaterExecutionFrame, uint, ushort> readInstruction, Func<NativeBattleWaterExecutionFrame, ushort, NativeBattleWaterExecutionFrame> executeOne, int instructionBudget = DefaultDiagnosticInstructionBudget, int traversalBudget = DefaultDiagnosticTraversalBudget)
    {
        ArgumentNullException.ThrowIfNull(readInstruction);
        ArgumentNullException.ThrowIfNull(executeOne);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(instructionBudget);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(traversalBudget);
        frame = frame.WriteTemporaryWord(0x13E, 0);
        if (prePass)
        {
            frame.TemporaryFrame.Copy(0x138, 0x14C, 4);
        }
        frame = frame.WriteTemporaryByte(0x144, 0);
        int executed = 0;
        int traversed = 0;
        while (true)
        {
            byte cursor = frame.ReadTemporaryByte(0x144);
            byte entry = frame.Core.Read(checked(0x2797454u + cursor), 1)[0];
            if (entry == 0xFF)
            {
                return frame;
            }
            if (++traversed > traversalBudget)
            {
                throw new NotSupportedException("Native script diagnostic traversal budget was exhausted before its terminator.");
            }
            if (frame.ReadTemporaryByte(0x145) == 0 || (entry & 0x80) != 0)
            {
                frame = frame.WriteTemporaryByte(0x142, (byte)(entry & 0x7F));
                uint manager = NativeBattleWaterExecutionFields.CoreDword(frame, 0x27973EC);
                uint bank = NativeBattleWaterExecutionFields.CoreDword(frame, checked(manager + 0x90));
                frame = NativeBattleWaterExecutionFields.WriteCoreDword(frame, 0x27973E8, unchecked(bank + (uint)(0x100 * (entry & 0x7F))));
                frame = frame.WriteTemporaryByte(0x143, 0);
                while (frame.ReadTemporaryByte(0x143) < 3)
                {
                    int stream = frame.ReadTemporaryByte(0x143);
                    uint pc = BinaryPrimitives.ReadUInt32LittleEndian(NativeBattleWaterExecutionFields.ReadSlot(frame, 4 * stream, 4));
                    frame = NativeBattleWaterExecutionFields.WriteCoreDword(frame, 0x2797450, pc);
                    bool eligible = prePass ? unchecked((int)pc) < 0 : unchecked((int)pc) > 0;
                    if (eligible)
                    {
                        short wait = unchecked((short)NativeBattleWaterExecutionFields.SlotWord(frame, 0xC + 2 * stream));
                        if (wait > 0)
                        {
                            ushort tick = NativeBattleWaterExecutionFields.SlotWord(frame, 0xC8);
                            frame = NativeBattleWaterExecutionFields.WriteSlotWord(frame, 0xC + 2 * stream, unchecked((ushort)(wait - tick)));
                        }
                        else
                        {
                            do
                            {
                                if (executed >= instructionBudget)
                                {
                                    throw new NotSupportedException("Native script exhausted its per-pass diagnostic instruction budget.");
                                }
                                ushort instruction = readInstruction(frame, NativeBattleWaterExecutionFields.CoreDword(frame, 0x2797450));
                                frame = frame.WriteTemporaryWord(0x14A, instruction);
                                executed++;
                                frame = executeOne(frame, (ushort)(instruction & 0x1FF)) ?? throw new InvalidDataException("Native command service lost its current execution owners.");
                            }
                            while (frame.ReadTemporaryWord(0x13E) == 0);
                            stream = frame.ReadTemporaryByte(0x143);
                            ushort tick = NativeBattleWaterExecutionFields.SlotWord(frame, 0xC8);
                            ushort debt = NativeBattleWaterExecutionFields.SlotWord(frame, 0xC + 2 * stream);
                            ushort waitDelta = unchecked((ushort)(frame.ReadTemporaryWord(0x13E) - tick));
                            frame = NativeBattleWaterExecutionFields.WriteSlotWord(frame, 0xC + 2 * stream, unchecked((ushort)(debt + waitDelta)));
                            frame = frame.WriteTemporaryWord(0x13E, 0);
                            stream = frame.ReadTemporaryByte(0x143);
                            frame = NativeBattleWaterExecutionFields.WriteSlotDword(frame, stream * 4, NativeBattleWaterExecutionFields.CoreDword(frame, 0x2797450));
                        }
                    }
                    frame = frame.WriteTemporaryByte(0x143, unchecked((byte)(frame.ReadTemporaryByte(0x143) + 1)));
                }
            }
            frame = frame.WriteTemporaryByte(0x144, unchecked((byte)(frame.ReadTemporaryByte(0x144) + 1)));
        }
    }
}

internal static class NativeBattleWaterExecutionFields
{
    public static uint CoreDword(NativeBattleWaterExecutionFrame frame, uint address)
    {
        Span<byte> bytes = stackalloc byte[4];
        frame.Core.ReadInto(address, bytes);
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    }

    public static ushort CoreWord(NativeBattleWaterExecutionFrame frame, uint address)
    {
        Span<byte> bytes = stackalloc byte[2];
        frame.Core.ReadInto(address, bytes);
        return BinaryPrimitives.ReadUInt16LittleEndian(bytes);
    }

    public static ushort SlotWord(NativeBattleWaterExecutionFrame frame, int offset)
    {
        return frame.Arena.ReadUInt16(SlotOffset(frame, offset, 2));
    }

    public static int ArenaOffset(uint address, int length)
    {
        return ArenaOffset(address, length, NativeBattleEffectArena.Length);
    }

    internal static int ArenaOffset(uint address, int length, int arenaLength)
    {
        long offset = (long)address - NativeBattleEffectNodeMemory.ArenaAddress;
        if (length < 0 || offset < 0 || offset > arenaLength - length)
        {
            throw new NotSupportedException($"Native scripted-effect pointer 0x{address:X8} and length 0x{length:X} leave its 0x{arenaLength:X}-byte resource arena.");
        }
        return (int)offset;
    }

    public static byte[] ReadSlot(NativeBattleWaterExecutionFrame frame, int offset, int length) => frame.Arena.Read(SlotOffset(frame, offset, length), length);

    public static int SlotOffset(NativeBattleWaterExecutionFrame frame, int offset, int length)
    {
        if (offset < 0 || length < 0 || offset > 0x100 - length)
        {
            throw new NotSupportedException("Native current-slot access leaves its physical 256-byte owner.");
        }
        return checked(ArenaOffset(CoreDword(frame, 0x27973E8), 0x100) + offset);
    }

    public static NativeBattleWaterExecutionFrame WriteCoreDword(NativeBattleWaterExecutionFrame frame, uint address, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        frame.Core.Write(address, bytes);
        return frame;
    }

    public static NativeBattleWaterExecutionFrame WriteCoreWord(NativeBattleWaterExecutionFrame frame, uint address, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        frame.Core.Write(address, bytes);
        return frame;
    }

    public static NativeBattleWaterExecutionFrame WriteSlotWord(NativeBattleWaterExecutionFrame frame, int offset, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        frame.Arena.Write(SlotOffset(frame, offset, 2), bytes);
        return frame;
    }

    public static NativeBattleWaterExecutionFrame WriteSlotDword(NativeBattleWaterExecutionFrame frame, int offset, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        frame.Arena.Write(SlotOffset(frame, offset, 4), bytes);
        return frame;
    }
}
