using System.Reflection.PortableExecutable;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private int[]? swordSpells;

    /// <summary>Returns the black magic ability required by a sword skill in menu order.</summary>
    public int SwordSpell(int index)
    {
        if (swordSpells == null)
        {
            using PEReader pe = new(File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll")));
            swordSpells = new PartyTableReader(pe).SwordSpells(Party.Commands[31].Count);
        }
        return swordSpells[index];
    }
}

internal sealed partial class PartyTableReader
{
    public int[] SwordSpells(int count)
    {
        Open("BattleHUD", "SetAbilityMagic");
        Locate([(byte)Ldc_i4_s, (byte)count, (byte)Newarr]);
        int[] values = Values("Int32");
        if (values.Length != count || values.Any(value => value is <= 0 or > byte.MaxValue))
        {
            throw Invalid();
        }

        return values;
    }
}
