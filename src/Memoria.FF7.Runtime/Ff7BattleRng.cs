namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleRngState(byte[] Indices, int Stream = 0, uint WordCounter = 0, uint CrtSeed = 1)
{
    public void Validate()
    {
        if (Indices is not { Length: 8 } || Stream is < 0 or > 7)
        {
            throw new InvalidDataException("FFVII battle random continuation is invalid.");
        }
    }
}

public sealed class Ff7BattleRng
{
    private readonly byte[] table;
    private readonly byte[] indices;
    private int stream;
    private uint wordCounter;
    private uint crtSeed;

    public Ff7BattleRng(ReadOnlySpan<byte> kernelSection, Ff7BattleRngState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        if (kernelSection.Length != 3988)
        {
            throw new InvalidDataException("FFVII battle randomness requires the original battle kernel section.");
        }
        table = kernelSection.Slice(0xE1C, 256).ToArray();
        indices = new byte[8];
        ReadState(state);
    }

    public void Restore(Ff7BattleRngState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        ReadState(state);
    }

    private void ReadState(Ff7BattleRngState state)
    {
        state.Indices.CopyTo(indices, 0);
        stream = state.Stream;
        wordCounter = state.WordCounter;
        crtSeed = state.CrtSeed;
    }

    public static Ff7BattleRngState BeginBattle(uint crtSeed = 1)
    {
        uint next = unchecked(crtSeed * 214013 + 2531011);
        uint seed = next >> 16 & 32767;
        byte[] indices = new byte[8];
        for (int index = 0; index < indices.Length; index++)
        {
            indices[index] = unchecked((byte)(seed >> index));
        }
        return new(indices, CrtSeed: next);
    }

    public byte NextByte()
    {
        byte result = table[indices[stream]];
        indices[stream] = unchecked((byte)(indices[stream] + 1));
        return result;
    }

    public ushort NextWord()
    {
        byte low = NextByte();
        uint previous = wordCounter++;
        if ((previous & 7) != 0)
        {
            AdvanceStream();
        }
        return (ushort)(low | NextByte() << 8);
    }

    internal void AdvanceStream()
    {
        stream = (stream + 1) & 7;
    }

    public int NextCrt()
    {
        crtSeed = unchecked(crtSeed * 214013 + 2531011);
        return (int)(crtSeed >> 16 & 32767);
    }

    public Ff7BattleRngState Capture()
    {
        return new((byte[])indices.Clone(), stream, wordCounter, crtSeed);
    }

    internal void Adopt(Ff7BattleRng candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (!table.AsSpan().SequenceEqual(candidate.table))
        {
            throw new InvalidDataException("A battle random transaction must use its original kernel table.");
        }
        candidate.indices.CopyTo(indices, 0);
        stream = candidate.stream;
        wordCounter = candidate.wordCounter;
        crtSeed = candidate.crtSeed;
    }
}
