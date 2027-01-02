using System.Reflection.PortableExecutable;
using Memoria.FF9.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private QuadMistRules? cardRules;
    public QuadMistRules CardRules => cardRules ??= LoadCardRules();

    private QuadMistRules LoadCardRules()
    {
        using FileStream assembly = File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll"));
        using PEReader pe = new(assembly);
        return new PartyTableReader(pe).ReadCardRules(QuadMist);
    }
}

public sealed record QuadMistRules(QuadMistDecks Decks, IReadOnlyList<int> ArrowWeights, IReadOnlyList<int> CardThresholds, IReadOnlyList<int> WisdomThresholds, IReadOnlyList<int> TournamentStages, IReadOnlyList<int> CategoryLimits)
{
    public int Category(int id)
    {
        if ((uint)id >= Decks.Cards.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }
        int category = 0;
        while (id > CategoryLimits[category])
        {
            category++;
        }
        return category;
    }

    public int OpponentCard(int stage, byte roll)
    {
        int position = 0;
        while (position < CardThresholds.Count && roll > CardThresholds[position])
        {
            position++;
        }
        return Decks.Candidates(stage)[position];
    }
}

internal sealed partial class PartyTableReader
{
    public QuadMistRules ReadCardRules(QuadMistDecks decks)
    {
        Open("CardPool", afterField: "TOTAL_CARDS");
        int[] arrows = Values("Int32");
        Field(Stsfld, "probability");

        Open("EnemyData", ".ctor");
        foreach (string field in new[] { "cardLevelDataPath", "stageDataPath" })
        {
            Expect(Ldarg_0);
            _ = Text();
            Field(Stfld, field);
        }
        Expect(Ldarg_0);
        int[] thresholds = Values("Int32");
        Field(Stfld, "probability");

        Open("EnemyAI", ".ctor");
        Expect(Ldarg_0);
        int[] wisdom = Values("Int32");
        Field(Stfld, "wiseResetChance");

        Open("CardIcon");
        List<int> categories = [];
        foreach (string field in new[] { "MONSTER", "SUMMON", "WEAPON", "SHIP", "ANIMAL", "CASTLE", "MYSTERY" })
        {
            categories.Add(Number());
            Field(Stsfld, "MAXID_" + field);
        }

        Open("QuadMistGame", "Rematch");
        Expect(Ldarg_0);
        Field(Ldfld, "matchResult");
        Field(Ldfld, "type");
        Expect(Ldc_i4_2, Bne_un);
        _ = Word();
        List<int> tournament = [];
        do
        {
            Method(Call, "get_Common");
            Field(Ldfld, "FF9");
            Field(Ldfld, "miniGameArg");
            tournament.Add(Number());
            bool last = Next(Bne_un);
            Expect(last ? Bne_un : Beq);
            _ = Word();
            if (last)
            {
                break;
            }
        } while (tournament.Count < decks.Stages.Count);

        if (arrows.Length != 9 || arrows.Any(x => x < 0) || arrows.Sum() != 100 ||
            thresholds.Length != 15 || !thresholds.SequenceEqual(thresholds.Order()) || thresholds.Any(x => x is < 0 or > 255) ||
            wisdom.Length == 0 || decks.Stages.Any(x => x.Wisdom >= wisdom.Length) ||
            categories[^1] != decks.Cards.Count - 1 || !categories.SequenceEqual(categories.Order()) ||
            tournament.Any(x => (uint)x >= decks.Stages.Count) || tournament.Count != tournament.Distinct().Count())
        {
            throw Invalid();
        }
        return new QuadMistRules(decks, arrows, thresholds, wisdom, tournament, categories);
    }
}
