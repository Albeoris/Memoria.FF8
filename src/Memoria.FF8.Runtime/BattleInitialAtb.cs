namespace Memoria.FF8.Runtime;

/// <summary>Shared entry gauge policy using each participant's current speed.</summary>
public static class BattleInitialAtb
{
    public static int Calculate(int speed, byte randomByte, BattleInitialAtbRule? rule = null)
    {
        int percent = (speed >> 2) + (randomByte & 0x7F) - 34;
        if (rule is not null)
        {
            if (percent < 0)
            {
                percent += rule.NegativePercentBonus;
            }
            else if (percent <= rule.LowPercentThreshold)
            {
                percent += rule.LowPercentBonus;
            }
        }
        return Math.Clamp(percent, 0, 100) * (BattleSession.AtbMaximum / 100);
    }
}
