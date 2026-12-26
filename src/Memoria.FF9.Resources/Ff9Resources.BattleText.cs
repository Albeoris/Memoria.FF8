namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private string[]? battleFollow;
    private string[]? battleLibra;

    public IReadOnlyList<string> BattleLibra => battleLibra ??= ReadMenuText("etc/libra");

    public string BattleElementName(int element)
    {
        battleFollow ??= ReadMenuText("etc/follow");
        return battleFollow[element];
    }

    public string BattleWeakness(int element)
    {
        if (Language == "JP")
        {
            return BattleElementName(element) + BattleLibra[14];
        }
        return BattleLibra[14 + element];
    }

    public string BattleDetect(int item)
    {
        return Language == "JP" ? ItemNames[item] + BattleLibra[8] : BattleLibra[8] + ItemNames[item];
    }

    public string BattleFollowText(int message, string? value = null)
    {
        battleFollow ??= ReadMenuText("etc/follow");
        int index = message + 7;
        if ((uint)index >= battleFollow.Length || battleFollow[index].Length == 0)
        {
            throw new InvalidDataException($"Missing battle follow message {message}.");
        }

        // The leading digit is HUD priority and isn't part of the text.
        string text = battleFollow[index][1..];
        return value == null ? text : text.Replace("%", value);
    }
}
