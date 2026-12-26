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
    BadMouth,
    WLaser,
    BigBreath,
    Refuse,
    TriangleAttack,
    BombBlast,
    IcicleDrop,
    SwampShoot
}

public sealed record Ff7BattleTimedBillboard(Ff7BattleBillboardBank Bank, Ff7BattleBraverPoint Position, int Resource, int Roll = 0) : Ff7BattleSecondaryCallback
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleBraverPoint? Velocity { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int FixedFrame { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSearchScopeBasis? Basis { get; init; }

    [JsonIgnore]
    public int Duration => (Bank, Resource) switch
    {
        (Ff7BattleBillboardBank.DragonFang, 21 or 22) => 28,
        (Ff7BattleBillboardBank.DragonFang, 23 or 24) => 14,
        (Ff7BattleBillboardBank.Fireball, 9 or 10 or 11) => 8,
        (Ff7BattleBillboardBank.ColdBreath, 3) => 16,
        (Ff7BattleBillboardBank.GrandSpark, 2) => 12,
        (Ff7BattleBillboardBank.GrandSpark, 3) => 8,
        (Ff7BattleBillboardBank.SwampShoot, 1) => 12,
        (Ff7BattleBillboardBank.SwampShoot, 2) => 8,
        (Ff7BattleBillboardBank.FireShell, 8 or 10) => 8,
        (Ff7BattleBillboardBank.FireShell, 11) => 16,
        (Ff7BattleBillboardBank.UltimaBeam, 17) => 16,
        (Ff7BattleBillboardBank.BigBreath, 14) => 16,
        (Ff7BattleBillboardBank.TriangleAttack, 18 or 19) => 14,
        (Ff7BattleBillboardBank.Refuse, 3) => 8,
        (Ff7BattleBillboardBank.WaterWave, 10) => 8,
        (Ff7BattleBillboardBank.BadMouth, 6) => 8,
        (Ff7BattleBillboardBank.BadMouth, 7) => 6,
        (Ff7BattleBillboardBank.Gas, 9 or 11) => 8,
        (Ff7BattleBillboardBank.Gas, 10) => 16,
        (Ff7BattleBillboardBank.SouthernCross, 5) => 8,
        (Ff7BattleBillboardBank.SouthernCross, >= 6 and <= 9) => 12,
        (Ff7BattleBillboardBank.SouthernCross, 10) => 16,
        (Ff7BattleBillboardBank.WLaser, 1) => 3,
        (Ff7BattleBillboardBank.WLaser, 2) => 6,
        (Ff7BattleBillboardBank.WLaser, 3) => 16,
        (Ff7BattleBillboardBank.BombBlast, 8) => 15,
        (Ff7BattleBillboardBank.BombBlast, 9) => 8,
        (Ff7BattleBillboardBank.IcicleDrop, 5 or 6) => 20,
        _ => 0
    };

    [JsonIgnore]
    public bool IsValid => Position is not null && Age >= 0 && Age < Duration && (Bank switch
    {
        Ff7BattleBillboardBank.BombBlast when Resource == 8 => Velocity is not null && FixedFrame is >= 0 and < 20,
        Ff7BattleBillboardBank.BombBlast => Velocity is not null && Basis is not null && FixedFrame == 0,
        Ff7BattleBillboardBank.IcicleDrop => Velocity is not null,
        _ => true
    });

    [JsonIgnore]
    public int Frame => Bank switch
    {
        Ff7BattleBillboardBank.DragonFang when Age >= 14 => Age - 12,
        Ff7BattleBillboardBank.BombBlast => FixedFrame,
        Ff7BattleBillboardBank.IcicleDrop => 0,
        _ => Age
    };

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
        if (Bank == Ff7BattleBillboardBank.BombBlast && Resource == 8)
        {
            (Ff7BattleBraverPoint position, Ff7BattleBraverPoint velocity) = Ff7BattlePrimaryEffects.StepBlastFragment(Position, step);
            return this with { Age = Age + 1, Position = position, Velocity = velocity, Roll = (short)(Roll + 512) };
        }
        if (Bank == Ff7BattleBillboardBank.IcicleDrop)
        {
            step = step with { Y = (short)(step.Y + 40) };
            return this with { Age = Age + 1, Position = Ff7BattleEffectMatrix.Add(Position, step), Velocity = step, Roll = (short)(Roll + 256) };
        }
        if (Bank is Ff7BattleBillboardBank.UltimaBeam or Ff7BattleBillboardBank.BigBreath or Ff7BattleBillboardBank.BadMouth or Ff7BattleBillboardBank.BombBlast)
        {
            return this with { Age = Age + 1, Position = Ff7BattleEffectMatrix.Add(Position, step) };
        }
        return this with { Age = Age + 1, Position = Ff7BattleEffectMatrix.Add(Position, step), Velocity = Ff7BattleEffectMatrix.ApplyEighthDrag(step) };
    }
}
