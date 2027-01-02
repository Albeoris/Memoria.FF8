namespace Memoria.Battle;

internal static class BattleDamageRandomScaling
{
    internal static int Scale(int amount, byte random, byte mask, int bias, int divisor)
    {
        return checked((int)((long)amount * ((random & mask) + bias) / divisor));
    }
}
