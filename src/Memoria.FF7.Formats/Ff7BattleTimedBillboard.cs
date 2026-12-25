using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public enum Ff7BattleBillboardBank
{
    DragonFang,
    Fireball,
    ColdBreath,
    GrandSpark,
    FireShell,
    UltimaBeam,
    Gas,
    SouthernCross,
    WaterWave,
    BadMouth
}

public sealed record Ff7BattleTimedBillboard(Ff7BattleBillboardBank Bank, Ff7BattleBraverPoint Position, int Resource, int Roll = 0) : Ff7BattleSecondaryCallback
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleBraverPoint? Velocity { get; init; }

    [JsonIgnore]
    public int Duration => (Bank, Resource) switch
    {
        (Ff7BattleBillboardBank.DragonFang, 21 or 22) => 28,
        (Ff7BattleBillboardBank.DragonFang, 23 or 24) => 14,
        (Ff7BattleBillboardBank.Fireball, 9 or 10 or 11) => 8,
        (Ff7BattleBillboardBank.ColdBreath, 3) => 16,
        (Ff7BattleBillboardBank.GrandSpark, 2) => 12,
        (Ff7BattleBillboardBank.GrandSpark, 3) => 8,
        (Ff7BattleBillboardBank.FireShell, 8 or 10) => 8,
        (Ff7BattleBillboardBank.FireShell, 11) => 16,
        (Ff7BattleBillboardBank.UltimaBeam, 17) => 16,
        (Ff7BattleBillboardBank.WaterWave, 10) => 8,
        (Ff7BattleBillboardBank.BadMouth, 6) => 8,
        (Ff7BattleBillboardBank.BadMouth, 7) => 6,
        (Ff7BattleBillboardBank.Gas, 9 or 11) => 8,
        (Ff7BattleBillboardBank.Gas, 10) => 16,
        (Ff7BattleBillboardBank.SouthernCross, 5) => 8,
        (Ff7BattleBillboardBank.SouthernCross, >= 6 and <= 9) => 12,
        (Ff7BattleBillboardBank.SouthernCross, 10) => 16,
        _ => 0
    };

    [JsonIgnore]
    public bool IsValid => Position is not null && Age >= 0 && Age < Duration;

    [JsonIgnore]
    public int Frame => Bank == Ff7BattleBillboardBank.DragonFang && Age >= 14 ? Age - 12 : Age;

    internal Ff7BattleTimedBillboard? Advance()
    {
        if (Age + 1 == Duration)
        {
            return null;
        }
        if (Velocity is not { } step)
        {
            return this with { Age = Age + 1 };
        }
        if (Bank is Ff7BattleBillboardBank.UltimaBeam or Ff7BattleBillboardBank.BadMouth)
        {
            return this with { Age = Age + 1, Position = Ff7BattleEffectMatrix.Add(Position, step) };
        }
        return this with { Age = Age + 1, Position = Ff7BattleEffectMatrix.Add(Position, step), Velocity = Ff7BattleEffectMatrix.ApplyEighthDrag(step) };
    }
}
