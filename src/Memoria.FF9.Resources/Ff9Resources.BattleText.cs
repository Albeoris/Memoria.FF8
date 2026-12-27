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

    public static int BattleFollowIndex(int message) => message + 7;

    private string BattleFollow(int message)
    {
        battleFollow ??= ReadMenuText("etc/follow");
        int index = BattleFollowIndex(message);
        if ((uint)index >= battleFollow.Length || battleFollow[index].Length == 0)
        {
            throw new InvalidDataException($"Missing battle follow message {message}.");
        }

        return battleFollow[index];
    }

    public int BattleFollowPriority(int message) => BattleFollow(message)[0] - '0';

    public string BattleFollowText(int message, string? value = null)
    {
        string text = BattleFollow(message)[1..];
        return value == null ? text : text.Replace(int.TryParse(value, out _) ? "&" : "%", value);
    }
}
