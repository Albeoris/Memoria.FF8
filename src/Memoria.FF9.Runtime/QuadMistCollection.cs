using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class FieldState
{
    public QuadMistMatch? QuadMist { get; set; }
}

public sealed partial class GameProgress
{
    public QuadMistCollection CardCollection { get; set; } = new();

    internal void ValidateCards(FieldState field, Ff9Resources resources)
    {
        if (CardCollection == null || Cards == null || CardCollection.Pieces == null || CardCollection.Random == null ||
            CardCollection.Wins < 0 || CardCollection.Losses < 0 || CardCollection.Draws < 0 || !Enum.IsDefined(CardCollection.Result) ||
            Cards.Count > (field.QuadMist is { Discarding: true } or { Phase: QuadMistPhase.Transfer or QuadMistPhase.ReturnPrize } ? 105 : 100) || Cards.Any(id => (uint)id >= 100) ||
            CardCollection.Pieces.Count > Cards.Count || !CardCollection.Pieces.Select(x => (int)x.Id).SequenceEqual(Cards.Take(CardCollection.Pieces.Count)))
        {
            throw new InvalidDataException("Invalid Tetra Master collection.");
        }
        if (CardCollection.Pieces.Count != 0 || field.QuadMist != null)
        {
            QuadMistRules rules = resources.CardRules;
            foreach (QuadMistPiece piece in CardCollection.Pieces)
            {
                piece.Validate(rules);
            }
            field.QuadMist?.Validate(this, rules);
        }
    }

    internal void ClearCards()
    {
        Cards.Clear();
        CardCollection.Pieces.Clear();
    }

    internal void RemoveCardAt(int index)
    {
        Cards.RemoveAt(index);
        if (index < CardCollection.Pieces.Count)
        {
            CardCollection.Pieces.RemoveAt(index);
        }
    }
}

public enum QuadMistResult
{
    Win,
    Loss,
    Draw
}

public sealed class QuadMistCollection
{
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Draws { get; set; }
    public QuadMistResult Result { get; set; } = QuadMistResult.Loss;
    public GameplayRandom Random { get; set; } = new();

    // Card ids are also available to event item queries. Older sessions and new field awards can have a suffix without rolls.
    public List<QuadMistPiece> Pieces { get; set; } = [];

    // Both card screens list ids down columns, while the widgets are stored in rows.
    public static int GridIndex(int index) => index % QuadMistMatch.Columns * QuadMistMatch.Columns + index / QuadMistMatch.Columns;

    internal void Materialize(List<int> ids, QuadMistRules rules)
    {
        while (Pieces.Count < ids.Count)
        {
            Pieces.Add(QuadMistPiece.Deal(rules, ids[Pieces.Count], Random));
        }
    }

    internal void Prepare(List<int> ids, QuadMistRules rules)
    {
        Materialize(ids, rules);
        if (ids.Count < 5)
        {
            for (int i = 0; i < 8; i++)
            {
                int id = Random.Range(rules.Decks.Cards.Count);
                ids.Add(id);
                Pieces.Add(QuadMistPiece.Deal(rules, id, Random));
            }
        }
    }
}

public readonly record struct QuadMistPiece(byte Id, byte Attack, byte Type, byte Physical, byte Magical, byte Arrows)
{
    public string Label => $"{Attack >> 4:X}{"PMXA"[Type]}{Physical >> 4:X}{Magical >> 4:X}";

    internal int Value => Attack + Physical + Magical + BitOperations.PopCount(Arrows) * 32 + Math.Max(0, Type - 1) * 32;

    public static QuadMistPiece Deal(QuadMistRules rules, int id, GameplayRandom random)
    {
        QuadMistCard row = rules.Decks.Cards[id];
        byte Stat(byte cap) => cap < 2 ? (byte)0 : (byte)(cap / 2 + random.Range(cap / 2));
        byte attack = Stat(row.Attack);
        byte physical = Stat(row.PhysicalDefense);
        byte magical = Stat(row.MagicalDefense);
        int count = 0;
        int roll = random.Range(100);
        while ((roll -= rules.ArrowWeights[count]) >= 0)
        {
            count++;
        }
        Span<byte> directions = [0, 1, 2, 3, 4, 5, 6, 7];
        for (int i = 0; i < directions.Length; i++)
        {
            int target = random.Range(directions.Length);
            (directions[i], directions[target]) = (directions[target], directions[i]);
        }
        byte arrows = 0;
        foreach (byte direction in directions[..count])
        {
            arrows |= (byte)(1 << direction);
        }
        byte type = random.Range(127) == 0 ? (byte)2 : row.Type;
        return new QuadMistPiece((byte)id, attack, type, physical, magical, arrows);
    }

    internal void Validate(QuadMistRules rules)
    {
        if (Id >= rules.Decks.Cards.Count)
        {
            throw new InvalidDataException("Unknown Tetra Master card.");
        }
        QuadMistCard row = rules.Decks.Cards[Id];
        if (Type > 3 || Attack > row.Attack || Physical > row.PhysicalDefense || Magical > row.MagicalDefense)
        {
            throw new InvalidDataException("Invalid Tetra Master card stats.");
        }
    }

    internal QuadMistPiece Promote(GameplayRandom random)
    {
        if (Type < 3 && random.Range(Type == 2 ? 128 : 64) == 0)
        {
            return this with { Type = (byte)(Type == 2 ? 3 : 2) };
        }
        return this;
    }

    internal QuadMistPiece Improve(QuadMistCard cap, GameplayRandom random)
    {
        return random.Range(3) switch
        {
            0 when Attack < cap.Attack => this with { Attack = (byte)(Attack + 1) },
            1 when Physical < cap.PhysicalDefense => this with { Physical = (byte)(Physical + 1) },
            2 when Magical < cap.MagicalDefense => this with { Magical = (byte)(Magical + 1) },
            _ => this
        };
    }

    public (int Attack, int Defense) Duel(QuadMistPiece defender)
    {
        int attack = Type == 3 ? Math.Max(Attack, Math.Max(Physical, Magical)) : Attack;
        int defense = Type switch
        {
            0 => defender.Physical,
            1 => defender.Magical,
            2 => Math.Min(defender.Physical, defender.Magical),
            3 => Math.Min(defender.Attack, Math.Min(defender.Physical, defender.Magical)),
            _ => throw new InvalidDataException("Unknown Tetra Master attack type.")
        };
        return (Math.Max(1, attack), Math.Max(1, defense));
    }
}
