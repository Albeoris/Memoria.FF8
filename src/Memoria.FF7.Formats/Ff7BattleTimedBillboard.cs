using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public enum Ff7BattleBillboardBank
{
    DragonFang,
    Fireball,
    ColdBreath
}

public sealed record Ff7BattleTimedBillboard(Ff7BattleBillboardBank Bank, Ff7BattleBraverPoint Position, int Resource, int Roll = 0) : Ff7BattleSecondaryCallback
{
    [JsonIgnore]
    public int Duration => (Bank, Resource) switch
    {
        (Ff7BattleBillboardBank.DragonFang, 21 or 22) => 28,
        (Ff7BattleBillboardBank.DragonFang, 23 or 24) => 14,
        (Ff7BattleBillboardBank.Fireball, 9 or 10 or 11) => 8,
        (Ff7BattleBillboardBank.ColdBreath, 3) => 16,
        _ => 0
    };

    [JsonIgnore]
    public bool IsValid => Position is not null && Age >= 0 && Age < Duration;

    [JsonIgnore]
    public int Frame => Bank == Ff7BattleBillboardBank.DragonFang && Age >= 14 ? Age - 12 : Age;
}
