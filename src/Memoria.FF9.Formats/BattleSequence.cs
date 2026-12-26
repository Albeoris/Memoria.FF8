using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

/// <summary>A script-visible callback dispatched by a sequence's effect, in logical effect frames.</summary>
public sealed record BattleSequenceSignal(int EffectId, int Callback, int TriggerFrame, int FinishFrame)
{
    public const int MoonlightSlash = 418;

    public static int ReadInitialEffect(ReadOnlySpan<byte> sequenceFile, int sequence)
    {
        if (sequenceFile.Length < 8 || sequenceFile.U16(0) != 4 || (uint)sequence >= sequenceFile.U16(4))
        {
            throw new InvalidDataException("Invalid battle sequence directory.");
        }

        int entry = 8 + sequence * 2;
        if (entry + 2 > sequenceFile.Length)
        {
            throw new InvalidDataException("Missing battle sequence offset.");
        }

        int offset = sequenceFile.U16(entry);
        int start = offset + sequenceFile.U16(0);
        if (offset == 0 || start + 9 > sequenceFile.Length || sequenceFile[start] is not (8 or 26))
        {
            throw new NotSupportedException($"Battle sequence {sequence} does not start with a visual effect.");
        }

        return sequenceFile.U16(start + 1);
    }

    public static BattleSequenceSignal Read(int effectId, ReadOnlySpan<byte> data)
    {
        if (effectId != MoonlightSlash)
        {
            throw new NotSupportedException($"No script callback decoder for effect {effectId}.");
        }

        return new MoonlightScript(FindOverlay(data)).ReadSignal();
    }

    private static ReadOnlySpan<byte> FindOverlay(ReadOnlySpan<byte> data)
    {
        const int sector = 2048;
        if (data.Length < sector || data.U16(0) != 1)
        {
            throw new InvalidDataException("Expected a single group of effect data.");
        }

        int count = data.U16(4);
        int position = 6;
        int offset = sector;
        for (int i = 0; i < count; i++)
        {
            if (position + 4 > sector)
            {
                throw new InvalidDataException("Truncated effect directory.");
            }

            int kind = data[position];
            int size = data.U16(position + 2) * sector;
            if (kind == 2 && data[position + 1] != 0)
            {
                if (position + 6 > sector)
                {
                    throw new InvalidDataException("Missing secondary effect data length.");
                }

                size += data.U16(position + 4) * sector;
                position += 2;
            }

            if (size > data.Length - offset)
            {
                throw new InvalidDataException("An effect section extends beyond the resource.");
            }

            if (kind == 3)
            {
                return data.Slice(offset, size);
            }

            position += 4;
            offset += size;
        }

        throw new InvalidDataException("Missing effect program.");
    }

    // Only decode the state transitions and their script callback. No resource
    // instructions execute on the host. A different control flow needs its own decoder.
    private readonly ref struct MoonlightScript
    {
        private readonly ReadOnlySpan<byte> code;

        public MoonlightScript(ReadOnlySpan<byte> code)
        {
            this.code = code;
        }

        private const uint Address = 0x801E7700;
        private const int FrameRegister = 22;
        private const int StateRegister = 21;
        private const int ImportsRegister = 20;
        private const int ResultRegister = 2;

        public BattleSequenceSignal ReadSignal()
        {
            int directory = Pointer(0);
            int handler = Pointer(directory + 8);
            int end = Pointer(directory + 12);
            int state = Pointer(4);
            Require(handler < state && state < end && end <= directory);

            // Validate that the selected handler reads its clock from the
            // fourth argument and its imports from the context's dispatch table.
            Require(HasInstruction(handler, state, 35, 6, ImportsRegister, 16));
            Require(HasInstruction(handler, state, 35, 9, FrameRegister, 0));
            int elapsed = 0;
            for (int index = 1; index < 5; index++)
            {
                int next = Pointer((index + 1) * 4);
                Require(next > state && next < end);
                elapsed += ReadTransition(state, next, index) + 1;
                state = next;
            }

            // In the last state a conditional call to import 211 raises the event flag.
            for (int pc = state + 12; pc + 24 <= end; pc += 4)
            {
                Instruction load = Decode(pc);
                if (!load.Is(35, ImportsRegister, ResultRegister, 211 * 4))
                {
                    continue;
                }

                Instruction constant = Decode(pc - 12);
                Instruction condition = Decode(pc - 8);
                Instruction call = Decode(pc + 8);
                Require(constant.Is(9, 0, ResultRegister) && constant.Immediate >= 0);
                Require(condition.Is(5, FrameRegister, ResultRegister) && condition.Immediate == 6);
                Require(Word(pc + 4) == 0 && call.Is(0, ResultRegister, 0) && call.Destination == 31 && call.Function == 9);
                Instruction finish = Decode(pc + 16);
                Require(finish.Is(10, FrameRegister, ResultRegister) && finish.Immediate > constant.Immediate);
                Require(Decode(pc + 20).Is(5, ResultRegister, 0));
                return new BattleSequenceSignal(MoonlightSlash, 112, elapsed + constant.Immediate, elapsed + finish.Immediate);
            }

            throw new InvalidDataException("Missing effect callback.");
        }

        private int ReadTransition(int start, int end, int nextState)
        {
            // The state counter advances when the frame reaches the SLTI limit.
            // Both the direct and delayed jump forms reset the local clock to -1.
            for (int pc = end - 16; pc >= start; pc -= 4)
            {
                Instruction compare = Decode(pc);
                if (!compare.Is(10, FrameRegister, ResultRegister) || !Decode(pc + 4).Is(5, ResultRegister, 0) || !Decode(pc + 8).Is(9, 0, ResultRegister, nextState))
                {
                    continue;
                }

                Instruction branch = Decode(pc + 12);
                bool delayed = branch.Operation == 2;
                int store = pc + (delayed ? 16 : 12);
                Require(compare.Immediate >= 0 && Decode(store).Is(43, StateRegister, ResultRegister, 0));
                int reset = delayed ? Offset(0x80000000u | ((branch.Word & 0x03FFFFFF) << 2)) : store + 4;
                Instruction address = Decode(reset);
                Require(address.Is(35, 29, address.Target) && Decode(reset + 4).Is(9, 0, ResultRegister, -1));
                Require(Decode(reset + 8).Operation == 2 && Decode(reset + 12).Is(43, address.Target, ResultRegister, 0));
                return compare.Immediate;
            }

            throw new InvalidDataException($"Missing transition to effect state {nextState}.");
        }

        private bool HasInstruction(int start, int end, int op, int source, int target, int value)
        {
            for (int pc = start; pc < end; pc += 4)
            {
                if (Decode(pc).Is(op, source, target, value))
                {
                    return true;
                }
            }

            return false;
        }

        private int Pointer(int offset) => Offset(Word(offset));

        private int Offset(uint address)
        {
            Require(address >= Address && address - Address < code.Length && (address & 3) == 0);
            return (int)(address - Address);
        }

        private Instruction Decode(int pc) => new(Word(pc));

        private uint Word(int offset)
        {
            Require(offset >= 0 && offset <= code.Length - 4);
            return BinaryPrimitives.ReadUInt32LittleEndian(code[offset..]);
        }

        private static void Require(bool valid)
        {
            if (!valid)
            {
                throw new InvalidDataException("Unexpected effect program structure.");
            }
        }

        private readonly record struct Instruction(uint Word)
        {
            public int Operation => (int)(Word >> 26);
            public int Source => (int)(Word >> 21 & 31);
            public int Target => (int)(Word >> 16 & 31);
            public int Destination => (int)(Word >> 11 & 31);
            public int Function => (int)(Word & 63);
            public int Immediate => (short)Word;

            public bool Is(int op, int source, int target, int? immediate = null)
            {
                return Operation == op && Source == source && Target == target && (immediate == null || Immediate == immediate);
            }
        }
    }
}
