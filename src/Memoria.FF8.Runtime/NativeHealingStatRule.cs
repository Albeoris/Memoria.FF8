using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeHealingStatRule(
    [property: JsonRequired] int MagicWeight,
    [property: JsonRequired] int SpiritWeight,
    [property: JsonRequired] int PowerScaleNumerator,
    [property: JsonRequired] int PowerScaleDivisor,
    [property: JsonRequired] int FlatBonus,
    bool UseForZombieRevival = false)
{
    public void Validate()
    {
        if (MagicWeight is < 0 or > 255 || SpiritWeight is < 0 or > 255 || MagicWeight + SpiritWeight == 0
            || PowerScaleNumerator < 1 || PowerScaleDivisor is < 1 or > 10000 || PowerScaleNumerator > PowerScaleDivisor || FlatBonus is < 0 or > ushort.MaxValue)
        {
            throw new InvalidDataException("A healing statistic rule requires nonnegative byte weights with a positive sum, a bounded positive scale, and an unsigned HP bonus.");
        }
    }

    internal int CureBase(int magic, int spirit, int power)
    {
        return checked((int)((long)power * WeightedStat(magic, spirit) * PowerScaleNumerator / PowerScaleDivisor + FlatBonus));
    }

    internal int ZombieRevivalMagic(int magic, int spirit)
    {
        return WeightedStat(magic, spirit) / (MagicWeight + SpiritWeight);
    }

    private int WeightedStat(int magic, int spirit)
    {
        return MagicWeight * magic + SpiritWeight * spirit;
    }
}
