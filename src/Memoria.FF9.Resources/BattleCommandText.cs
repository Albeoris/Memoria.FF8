using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private BattleCommandText? commandText;

    private BattleCommandText CommandText
    {
        get
        {
            if (commandText == null)
            {
                using PEReader pe = new(File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll")));
                commandText = new PartyTableReader(pe).ReadBattleCommandText(ReadMenuText("etc/cmdtitle"), Party.Abilities.Length);
            }
            return commandText;
        }
    }

    /// <summary>Message time on the original 15 Hz battle clock at the default speed.</summary>
    public int BattleMessageTicks => CommandText.Durations[3];

    public string? BattleCommandTitle(int ability)
    {
        BattleCommandText rules = CommandText;
        if ((uint)ability >= rules.Abilities.Length)
        {
            return null;
        }
        int title = rules.Abilities[ability];
        return title switch
        {
            0 => null,
            255 => AbilityNames[ability],
            254 => AbilityNames[ability] + (Language == "JP" ? "" : " ") + rules.Labels[0],
            >= 192 => rules.Labels[1 + (title & 63)],
            _ => AbilityNames[title]
        };
    }
}

internal sealed record BattleCommandText(int[] Durations, int[] Abilities, string[] Labels);

internal sealed partial class PartyTableReader
{
    public BattleCommandText ReadBattleCommandText(string[] labels, int count)
    {
        Open("BattleHUD");
        int[] durations = Values();
        Field(ILOpCode.Stsfld, "BattleMessageTimeTick");
        int[] titles = Values();
        Field(ILOpCode.Stsfld, "CmdTitleTable");
        if (durations.Length <= 3 || durations[3] <= 0 || titles.Length != count || labels.Length == 0 ||
            titles.Any(value => value is >= 192 and < 254 && 1 + (value & 63) >= labels.Length))
        {
            throw Invalid();
        }
        return new BattleCommandText(durations, titles, labels);
    }
}
