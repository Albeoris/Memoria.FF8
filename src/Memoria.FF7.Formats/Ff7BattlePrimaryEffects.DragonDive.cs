using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryDragonDiveController(int Source, Ff7BattleBraverPoint Origin, short Yaw, ImmutableArray<byte> Rows) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDragonDiveStrike(int Source, int Target, byte Row, Ff7BattleParticlePoint Position, short Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDragonDiveBurst(Ff7BattleParticlePoint Position, bool First) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDragonDiveSpark(Ff7BattleParticlePoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDragonDiveModelDraw(Ff7BattleParticlePoint Position, int Phase, int Width, int Height) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryDragonDiveSparkDraw(Ff7BattleParticlePoint Position, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleDragonDive(Ff7BattlePrimaryState state, int source, ImmutableArray<byte> rows, Ff7BattlePrimaryContext context, int owner = 0)
    {
        if (rows.IsDefaultOrEmpty || rows.Length > 6)
        {
            throw new InvalidDataException("FFVII Dragon Dive requires a valid strike sequence.");
        }
        var root = context.ActorRoot?.Invoke(source) ?? throw new InvalidOperationException("FFVII Dragon Dive requires actor roots.");
        PrimaryPass pass = new(state, context);
        pass.Allocate(new Ff7BattlePrimaryDragonDiveController(source, Ff7BattleBraverPoint.At(root), context.ActorRotation(source).Y, rows) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteDragonDive(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        switch (callback)
        {
            case Ff7BattlePrimaryDragonDiveController controller:
                if (age == 54)
                {
                    pass.PositionedSounds.Add(new(48, controller.Source, 0));
                }
                if (age >= 70 && (age - 70) % 28 == 0 && (age - 70) / 28 < controller.Rows.Length)
                {
                    byte row = (byte)((age - 70) / 28);
                    int target = controller.Rows[row];
                    Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.ActorRoot!(target));
                    short yaw = (short)(2048 + Ff7BattleEffectMatrix.ProjectileYaw(controller.Origin, center));
                    var point = AddCidParticleStep(new(center.X, 0, center.Z), CidParticleStep(yaw, 3500 + context.UnscaledRadius(target)));
                    pass.Allocate(new Ff7BattlePrimaryDragonDiveStrike(controller.Source, target, row, point, yaw) { Owner = controller.Owner });
                }
                if (age == 239)
                {
                    WriteLimitPlacement(pass, controller.Source, new(controller.Origin.X, controller.Origin.Y, controller.Origin.Z), controller.Yaw);
                    pass.ReleaseSound(48, 15);
                    pass.ReleaseSound(346, 15);
                    pass.ReleaseSound(250, 15);
                    return null;
                }
                return controller with { Age = age + 1 };
            case Ff7BattlePrimaryDragonDiveStrike strike:
                if (age == 10)
                {
                    pass.TargetReactions.Add(new(strike.Target, false) { Row = strike.Row });
                    pass.Hitmarks.Add(new(strike.Target, 35));
                    pass.PositionedSounds.Add(new(346, strike.Source, 0));
                }
                if (age == 15)
                {
                    Vector3 point = context.ActorRoot!(strike.Target);
                    pass.Allocate(new Ff7BattlePrimaryDragonDiveBurst(new((short)point.X, 0, (short)point.Z), strike.Row == 0) { Owner = strike.Owner });
                    pass.PositionedSounds.Add(new(250, strike.Source, 0));
                }
                WriteLimitPlacement(pass, strike.Source, strike.Position, strike.Yaw);
                return age == 27 ? null : strike with { Age = age + 1 };
            case Ff7BattlePrimaryDragonDiveBurst burst:
                // The shared mesh is drawn before interpolation advances. Later strikes start with the previous end pose.
                int phase = age == 0 && !burst.First ? 5 : Math.Min(age, 5);
                int width = 2000 - 400 * Math.Max(0, age - 10);
                int height = 2000 + 400 * Math.Clamp(age - 5, 0, 5) + 200 * Math.Max(0, age - 10);
                pass.Emit(new Ff7BattlePrimaryDragonDiveModelDraw(burst.Position, phase, width, height));
                byte red = (byte)(24 * Math.Clamp(5 - Math.Abs(5 - age), 0, 5));
                byte blue = (byte)(24 * Math.Min(Math.Min(age, 5), 15 - age));
                pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(red, 0, blue));
                if (age < 10)
                {
                    Ff7BattleParticlePoint offset = CidParticleStep(context.NextCrt() & 4095, 1500, -context.NextCrt() % 1000);
                    pass.Allocate(new Ff7BattlePrimaryDragonDiveSpark(AddCidParticleStep(burst.Position, offset)) { Owner = burst.Owner });
                }
                return age == 14 ? null : burst with { Age = age + 1 };
            case Ff7BattlePrimaryDragonDiveSpark spark:
                pass.Emit(new Ff7BattlePrimaryDragonDiveSparkDraw(spark.Position, age));
                return age == 7 ? null : spark with { Age = age + 1, Position = spark.Position with { Y = (short)(spark.Position.Y - 400) } };
            default:
                throw new InvalidDataException("Unknown FFVII Dragon Dive callback.");
        }
    }
}
