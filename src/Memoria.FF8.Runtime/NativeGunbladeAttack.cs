using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeGunbladeSharedPhysical([property: JsonRequired] int TimingBase, [property: JsonRequired] int CriticalScale256)
{
    internal bool IsValid => TimingBase is >= 1 and <= 8 && CriticalScale256 is >= 256 and <= 512;

    internal static byte FormulaCommand(byte command) => command == 248 ? (byte)253 : command;

    internal static bool UsesOrdinaryDispatch(byte command) => (sbyte)command <= -3;

    internal static bool UsesTriggerTiming(byte command) => FormulaCommand(command) is 243 or 251 or 253;

    internal int ScaleCritical(int amount, byte command)
    {
        return FormulaCommand(command) is 5 or 243 or 253 ? amount * CriticalScale256 >> 8 : amount * 2;
    }
}


/// <summary>Original48F480 damage and48FE10 trigger acceptance, independent of ordinary critical hits.</summary>
public static class NativeGunbladeAttack
{
    public static short ForecastTiming(BattleGunbladeMode mode, bool blind) => blind ? (short)1 : mode == BattleGunbladeMode.Automatic ? (short)25 : (short)0;

    public static bool HasTrigger(int? modelId) => modelId is 0 or 6;

    public static bool TriggerSucceeded(short timing)
    {
        return timing >= 20;
    }

    public static int Damage(int strength, int vitality, int power, int randomByte, short timing)
    {
        return Damage(strength, vitality, power, randomByte, timing, 2, null);
    }

    internal static int Damage(int strength, int vitality, int power, int randomByte, short timing, int timingBase, int? randomBase, int defenseBase = 265, int? varianceRadius = null)
    {
        int accumulator = 4 * power * ((defenseBase - vitality) * (strength + strength * strength / 16) / 256) / 128;
        return NativeBattleDamage.VarianceNumerator(randomByte, varianceRadius, randomBase) * (timing / 20 + timingBase) * accumulator / 256;
    }
}
