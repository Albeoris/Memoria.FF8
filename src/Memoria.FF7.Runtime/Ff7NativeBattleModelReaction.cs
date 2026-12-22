namespace Memoria.FF7.Runtime;

public static class Ff7NativeBattleModelReaction
{
    public static short? RowChangeSelector(int slot, byte battleType, uint conditions, bool toggle)
        => toggle && slot is >= 0 and < 3 && battleType <= 2 ? (short)(0x31 + ((conditions >> 6) & 1)) : null;

    public static short Select(bool player, byte hurtAction, byte playerHurtIndex, IReadOnlyList<byte>? playerHurtActions, byte power, uint previousStatuses, bool missed, int numericalDamage, bool magicPoints, bool revived, bool newlyKnockedOut, bool removePartyTarget = false)
    {
        short selected = power == 0 ? (short)0x33 : player ? (short)8 : (short)2;
        if (revived)
        {
            return player ? selected : (short)0x39;
        }
        if (missed)
        {
            return player ? (short)10 : selected;
        }
        if (player && removePartyTarget)
        {
            return SelectPlayerHurtAction(playerHurtIndex, playerHurtActions);
        }
        if (numericalDamage < 0)
        {
            return selected;
        }
        if (!newlyKnockedOut && (magicPoints || numericalDamage == 0))
        {
            return 0x33;
        }
        if ((previousStatuses & 0x400) != 0)
        {
            return 0x30;
        }
        if ((previousStatuses & 0x800) != 0)
        {
            return 5;
        }
        return player ? SelectPlayerHurtAction(playerHurtIndex, playerHurtActions) : hurtAction;
    }

    private static byte SelectPlayerHurtAction(byte playerHurtIndex, IReadOnlyList<byte>? playerHurtActions)
    {
        if (playerHurtActions is null || playerHurtIndex >= playerHurtActions.Count)
        {
            throw new NotSupportedException("FFVII reaction requires its original player hurt-action selector table.");
        }
        return playerHurtActions[playerHurtIndex];
    }
}
