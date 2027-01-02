using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7TifaReelResult(byte Technique, Ff7BeatRushSlot Symbol, bool Stopped)
{
    [JsonIgnore]
    public byte SecondaryAttackId => checked((byte)(0x62 + Technique - 0x95));
}

public readonly record struct Ff7TifaReelState(byte Technique, short Position, bool Stopped);

/// <summary>Tifa's reel positions and shared input latch, in learned technique order.</summary>
public readonly record struct Ff7BeatRushReel(short Position, byte InputDelay, bool Stopped)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<Ff7TifaReelState> Rows { get; init; }

    [JsonIgnore]
    public bool CanCancel => !Stopped && (Rows.IsDefaultOrEmpty || !Rows[0].Stopped);

    [JsonIgnore]
    public ImmutableArray<short> Positions => Rows.IsDefaultOrEmpty ? [Position] : Rows.Select(row => row.Position).ToImmutableArray();

    public static Ff7BeatRushReel Start(short previousPosition = 0) => new(previousPosition, 10, false);

    public static Ff7BeatRushReel Start(IReadOnlyList<byte> techniques, short previousPosition = 0, ImmutableArray<short> previousPositions = default)
    {
        ArgumentNullException.ThrowIfNull(techniques);
        if (techniques.Count is < 1 or > 7 || !previousPositions.IsDefaultOrEmpty && previousPositions.Length > 7)
        {
            throw new InvalidDataException("A Tifa Limit requires one to seven learned techniques.");
        }
        if (techniques.Count == 1 && techniques[0] == 0x95)
        {
            return Start(previousPositions.IsDefaultOrEmpty ? previousPosition : previousPositions[0]);
        }
        ImmutableArray<Ff7TifaReelState>.Builder rows = ImmutableArray.CreateBuilder<Ff7TifaReelState>(techniques.Count);
        for (int index = 0; index < techniques.Count; index++)
        {
            byte technique = techniques[index];
            if (technique is < 0x95 or > 0x9B || index > 0 && technique <= techniques[index - 1])
            {
                throw new InvalidDataException("Tifa's learned techniques must follow native Limit order.");
            }
            short position = !previousPositions.IsDefaultOrEmpty && index < previousPositions.Length ? previousPositions[index] : index == 0 ? previousPosition : (short)0;
            rows.Add(new(technique, position, false));
        }
        return new(rows[0].Position, 10, false) { Rows = rows.MoveToImmutable() };
    }

    public Ff7BeatRushReel Advance(bool confirmPressed, bool inputBlocked = false)
    {
        byte delay = InputDelay == 0 ? (byte)0 : (byte)(InputDelay - 1);
        bool stopNext = !Stopped && delay == 0 && confirmPressed && !inputBlocked;
        if (Rows.IsDefaultOrEmpty)
        {
            return new(AdvancePosition(Position, Stopped), delay, Stopped || stopNext);
        }
        ImmutableArray<Ff7TifaReelState>.Builder rows = Rows.ToBuilder();
        for (int index = 0; index < rows.Count; index++)
        {
            Ff7TifaReelState row = rows[index];
            rows[index] = row with { Position = AdvancePosition(row.Position, row.Stopped), Stopped = row.Stopped || stopNext };
            if (!row.Stopped)
            {
                stopNext = false;
            }
        }
        return new(rows[0].Position, delay, rows[^1].Stopped) { Rows = rows.MoveToImmutable() };
    }

    private static short AdvancePosition(short position, bool stopped)
    {
        return stopped && (position & 3) == 0 ? position : unchecked((short)(position + 1));
    }

    public Ff7BeatRushSlot ReadVisibleSymbol(IReadOnlyList<byte> symbols)
    {
        return Rows.IsDefaultOrEmpty ? ReadSymbol(symbols, 0x95, Position) : ReadSymbol(symbols, Rows[0].Technique, Rows[0].Position);
    }

    public IReadOnlyList<Ff7TifaReelResult> ReadVisibleSymbols(IReadOnlyList<byte> symbols)
    {
        if (Rows.IsDefaultOrEmpty)
        {
            return [new(0x95, ReadVisibleSymbol(symbols), Stopped)];
        }
        Ff7TifaReelResult[] result = new Ff7TifaReelResult[Rows.Length];
        for (int index = 0; index < Rows.Length; index++)
        {
            Ff7TifaReelState row = Rows[index];
            result[index] = new(row.Technique, ReadSymbol(symbols, row.Technique, row.Position), row.Stopped);
        }
        return Array.AsReadOnly(result);
    }

    internal static int SymbolRow(byte technique)
    {
        if (technique is < 0x95 or > 0x9B)
        {
            throw new InvalidDataException("Tifa's selected technique has no original reel.");
        }
        int ordinal = technique - 0x95;
        return ordinal / 2 * 3 + ordinal % 2;
    }

    private static Ff7BeatRushSlot ReadSymbol(IReadOnlyList<byte> symbols, byte technique, short position)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        int row = SymbolRow(technique);
        if (symbols.Count != 160 && (row != 0 || symbols.Count != 16))
        {
            throw new InvalidDataException("Tifa's selected technique requires its original sixteen-position reel.");
        }
        byte symbol = symbols[row * 16 + ((2 - position / 4) & 15)];
        return symbol <= (byte)Ff7BeatRushSlot.Yeah
            ? (Ff7BeatRushSlot)symbol
            : throw new InvalidDataException($"Invalid FFVII Beat Rush symbol {symbol}.");
    }

    public IReadOnlyList<Ff7TifaReelResult> ReadResults(IReadOnlyList<byte> symbols) => Stopped
        ? ReadVisibleSymbols(symbols)
        : throw new InvalidOperationException("Tifa's Limit reels have not all stopped.");

    public Ff7BeatRushSlot ReadResult(IReadOnlyList<byte> symbols) => Stopped
        ? ReadVisibleSymbol(symbols)
        : throw new InvalidOperationException("FFVII Beat Rush reel has not stopped.");
}
