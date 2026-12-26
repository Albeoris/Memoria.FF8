using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryCardSuitController(int Target, Ff7BattleBraverPoint Position, int Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCardDiamondCoin(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, short Gravity, short PitchStep, short RollStep) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleDiamondSpark(Ff7BattleParticlePoint Position, short Scale);
public sealed record Ff7BattlePrimaryCardDiamondBurst(int Resource, ImmutableArray<Ff7BattleDiamondSpark> Sparks) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCardSuitSpriteDraw(int Resource, int Frame, ImmutableArray<Ff7BattleDiamondSpark> Sparks) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryCardSuitModelDraw(int Resource, Ff7BattleParticlePoint Position, short Pitch, short Roll, byte Weight) : Ff7BattlePrimaryDraw
{
    [JsonIgnore]
    public Matrix4x4 Rotation => Ff7BattleEffectMatrix.RotateScaledXz(Pitch, Roll, 1170);
}

internal static partial class Ff7BattleEffectMatrix
{
    public static Matrix4x4 RotateScaledXz(short pitch, short roll, int scale)
    {
        (float sx, float cx) = Trig(pitch);
        (float sz, float cz) = Trig(roll);
        float Axis(float component) => (Word(component) * scale / 4096) / 4096f;
        return new(
            Axis(cz), Axis(cx * sz), Axis(sx * sz), 0,
            Axis(-sz), Axis(cx * cz), Axis(sx * cz), 0,
            0, Axis(-sx), Axis(cx), 0,
            0, 0, 0, 1);
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static void StartCardSuit(Ff7BattlePrimaryCardOutcome outcome, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int target = outcome.Target;
        if (outcome.Selector == 0x30)
        {
            AllocateQuakeTarget(target, outcome.Owner, pass, context, club: true);
            Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.TargetMaskCenter!(outcome.Targets));
            pass.PositionedSounds.Add(new(71, -1, 64, Point: center));
            return;
        }

        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Diamond requires the target joints.");
        Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(joint(target, 0));
        short y = (short)(Ff7BattleBraverPoint.At(joint(target, 10)).Y - 512);
        position = position with { Y = y };
        int radius = Math.Min(1900, context.UnscaledRadius(target) + 768);
        pass.Allocate(new Ff7BattlePrimaryCardSuitController(target, position, radius) { Owner = outcome.Owner });
        pass.PositionedSounds.Add(new(475, -1, 64, Point: position));
    }

    private static Ff7BattlePrimaryCallback? ExecuteCardSuit(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryCardSuitController controller:
                if (age is >= 4 and <= 10)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        SpawnDiamondCoin(controller, pass, context.NextCrt);
                    }
                }
                if (age is >= 1 and <= 13)
                {
                    SpawnDiamondBurst(controller, pass, context.NextCrt, 3);
                }
                if (age is >= 8 and <= 19)
                {
                    SpawnDiamondBurst(controller, pass, context.NextCrt, 2);
                }
                if (age == 35)
                {
                    pass.Contact(controller.Target);
                }
                return age == 40 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryCardDiamondBurst burst:
                pass.Emit(new Ff7BattlePrimaryCardSuitSpriteDraw(burst.Resource, age, burst.Sparks));
                return age == (burst.Resource == 2 ? 2 : 7) ? null : burst with { Age = age + 1 };
            case Ff7BattlePrimaryCardDiamondCoin coin:
                return AdvanceDiamondCoin(coin, pass, context.NextCrt);
            default:
                throw new InvalidDataException("Unknown FFVII Diamond callback.");
        }
    }

    private static void SpawnDiamondBurst(Ff7BattlePrimaryCardSuitController controller, PrimaryPass pass, Func<int> random, int resource)
    {
        bool wide = resource == 2;
        Ff7BattleBraverPoint position = controller.Position;
        int radius = wide ? controller.Radius : 256;
        int count = wide ? 4 : 2;
        ImmutableArray<Ff7BattleDiamondSpark>.Builder sparks = ImmutableArray.CreateBuilder<Ff7BattleDiamondSpark>(count);
        for (int i = 0; i < count; i++)
        {
            short x = (short)(position.X + random() % (radius * 2) - radius);
            short y = (short)(position.Y + (wide ? random() % -position.Y : random() % 512 - 256));
            short z = (short)(position.Z + random() % (radius * 2) - radius);
            int size = wide ? random() % 3584 + 2048 : (random() & 4095) + 2560;
            sparks.Add(new(new(x, y, z), (short)(5120 * size >> 12)));
        }
        pass.Allocate(new Ff7BattlePrimaryCardDiamondBurst(resource, sparks.MoveToImmutable()) { Owner = controller.Owner });
    }

    private static void SpawnDiamondCoin(Ff7BattlePrimaryCardSuitController controller, PrimaryPass pass, Func<int> random)
    {
        Ff7BattleBraverPoint direction = Ff7BattleSearchScopeEffect.Normalize(new((random() & 4095) - 2048, 0, (random() & 4095) - 2048));
        int speed = 60 + random() % 80;
        Ff7BattleParticlePoint velocity = new((short)(direction.X * speed >> 12), (short)(-165 - random() % 60), (short)(direction.Z * speed >> 12));
        short gravity = (short)(26 + random() % 22);
        int multiplier = random() % 6 - 3;
        if (multiplier == 0)
        {
            multiplier = 3;
        }
        short pitch = (short)((84 + random() % 72) * multiplier);
        short roll = (short)((46 + random() % 67) * multiplier);
        Ff7BattleBraverPoint point = controller.Position;
        pass.Allocate(new Ff7BattlePrimaryCardDiamondCoin(new(point.X, point.Y, point.Z), velocity, gravity, pitch, roll) { Owner = controller.Owner });
    }

    private static Ff7BattlePrimaryCardDiamondCoin? AdvanceDiamondCoin(Ff7BattlePrimaryCardDiamondCoin coin, PrimaryPass pass, Func<int> random)
    {
        int age = coin.Age;
        short pitch = (short)(coin.PitchStep * (age + 2));
        short roll = (short)(coin.RollStep * (age + 1));
        byte weight = ExpandEffectBrightness(128 - Math.Max(0, age - 24) * 21);
        pass.Emit(new Ff7BattlePrimaryCardSuitModelDraw(age < 24 ? 4 : 5, coin.Position, pitch, roll, weight));

        // The retiring pass still performs the bounce and consumes the original CRT samples.
        Ff7BattleParticlePoint v = coin.Velocity;
        Ff7BattleParticlePoint p = coin.Position;
        short x = (short)(p.X + v.X);
        short z = (short)(p.Z + v.Z);
        short y;
        short gravity = coin.Gravity;
        if (p.Y < 0)
        {
            y = (short)(p.Y + v.Y);
            v = v with { Y = (short)(v.Y + gravity) };
            gravity -= (short)(gravity >> 4);
        }
        else
        {
            v = new((short)(v.X / 3 * 2), (short)(-(v.Y >> 2) - random() % 45), (short)(v.Z / 3 * 2));
            gravity = (short)((gravity >> 3) + random() % 25);
            y = (short)(p.Y + v.Y);
        }
        return age == 30 ? null : coin with { Age = age + 1, Position = new(x, y, z), Velocity = v, Gravity = gravity };
    }
}
