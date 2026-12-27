using System.Numerics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed record BlackjackButton(HudSprite Background, HudLabel Label, string Title);
public sealed record BlackjackPip(Vector2 Position, bool Inverted);
public sealed record BlackjackHud(HudLabel Bankroll, HudLabel Amount, HudLabel Wager, BlackjackButton[] Bets, BlackjackButton[] Moves, HudSprite Back, HudSprite Icon, HudLabel[] Scores, BlackjackPip[][] Pips);

public sealed partial class Ff9Resources
{
    private BlackjackHud? blackjack;
    private string[]? endingControls;

    public BlackjackHud Blackjack => blackjack ??= ReadBlackjackHud();
    public IReadOnlyList<string> EndingControls => endingControls ??= ReadEndingTable(reader => reader.EndingControls());

    private T ReadEndingTable<T>(Func<PartyTableReader, T> read)
    {
        using FileStream assembly = File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll"));
        using PEReader pe = new(assembly);
        return read(new PartyTableReader(pe));
    }

    private BlackjackHud ReadBlackjackHud()
    {
        HudNode root = UiRoot.Child("End Game HUD Container");
        HudNode scores = root.Child("Scores");
        HudNode back = root.Child("BACK");
        HudLabel Label(HudNode node, Vector2 origin = default) => HudLabelAt(node, origin) with { Caption = node.Component("UILabel")["mText"].String() };
        BlackjackButton Button(string name)
        {
            HudNode node = root.Child(name);
            return new(HudSpriteAt(node.Child("BackGround"), node.Position), Label(node.Child("Label"), node.Position), node.Name);
        }
        HudLabel Score(string name) => Label(scores.Child(name + "Label"), scores.Position);

        return new(Label(root.Child("Bankroll")), Label(root.Child("BankrollAmount")), Label(root.Child("WagerTitle")),
            [Button("Minus Button"), Button("Commit Wage Button"), Button("Plus Button")],
            [Button("STAND"), Button("HIT"), Button("DOUBLE"), Button("SPLIT")],
            HudSpriteAt(back.Child("BackGround"), back.Position), HudSpriteAt(back.Child("Icon"), back.Position),
            [Score("DealerCardTotal"), Score("PlayerCardTotal"), Score("PlayerMinTotal"), Score("PlayerSplitCardTotal"), Score("PlayerSplitMinTotal"), Score("SplitCardTotal"), Score("SplitMinTotal")],
            ReadEndingTable(reader => reader.BlackjackPips()));
    }
}

internal sealed partial class PartyTableReader
{
    internal string[] EndingControls()
    {
        Dictionary<int, string> controls = [];
        foreach (FieldDefinitionHandle handle in FindType("Control").GetFields())
        {
            FieldDefinition field = metadata.GetFieldDefinition(handle);
            if (!field.GetDefaultValue().IsNil)
            {
                Constant constant = metadata.GetConstant(field.GetDefaultValue());
                controls.Add(metadata.GetBlobReader(constant.Value).ReadInt32(), metadata.GetString(field.Name));
            }
        }
        Open("EndingUI", ".ctor");
        Expect(Ldarg_0);
        Method(Newobj, ".ctor");
        Expect(Stloc_0, Ldloc_0);
        List<string> keys = [];
        while (!Next(Stfld))
        {
            if (!controls.TryGetValue(Number(), out string? key))
            {
                throw Invalid();
            }
            keys.Add(key);
            Method(Callvirt, "Add");
            Expect(Ldloc_0);
        }
        Field(Stfld, "blackjackKeyCodeList");
        return keys.Count > 0 ? keys.ToArray() : throw Invalid();
    }

    internal BlackjackPip[][] BlackjackPips()
    {
        Open("EndGameDef", afterField: "ff9endingGameWhitePaletteStrip");
        if (Count() != 9 || Count() != 10 || Count() != 2)
        {
            throw Invalid();
        }
        Method(Newobj, ".ctor");
        int[] positions = Blob(9 * 10 * 2, 4);
        Field(Stsfld, "ff9endingGameSuitLoc");
        if (Count() != 9 || Count() != 10)
        {
            throw Invalid();
        }
        Method(Newobj, ".ctor");
        BlackjackPip[][] pips = Enumerable.Range(2, 9).Select(count => new BlackjackPip[count]).ToArray();
        while (Next(Dup))
        {
            Expect(Dup);
            int rank = Number();
            int pip = Number();
            int direction = Number();
            Method(Call, "Set");
            if ((uint)rank >= pips.Length || (uint)pip >= pips[rank].Length || direction is not (1 or 2) || pips[rank][pip] != null)
            {
                throw Invalid();
            }
            int offset = (rank * 10 + pip) * 2;
            pips[rank][pip] = new BlackjackPip(new Vector2(positions[offset], positions[offset + 1]), direction == 2);
        }
        Field(Stsfld, "ff9endingGameSuitDirection");
        return pips.Any(row => row.Contains(null)) ? throw Invalid() : pips;
    }
}
