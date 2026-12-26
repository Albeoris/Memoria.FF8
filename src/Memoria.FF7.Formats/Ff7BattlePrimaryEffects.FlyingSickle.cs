using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFlyingSickleController(int Target, int PrimaryTarget, Ff7BattleBraverPoint Source, Ff7BattleBraverPoint End, bool ShamSeal = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFlyingSickleFlight(Ff7BattleBraverPoint Center, short Yaw, short Roll, int Radius, Ff7BattleSearchScopeBasis Orbit, bool ShamSeal = false, bool Reverse = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFlyingSickleSprite(Ff7BattleBraverPoint Position, int Sprite, bool ShamSeal = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFlyingSickleModelDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, bool ShamSeal = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFlyingSickleSpriteDraw(Ff7BattleBraverPoint Position, int Sprite, int Frame, bool ShamSeal = false) : Ff7BattlePrimaryDraw
{
    public bool Launch => Sprite == 1;
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleFlyingSickle(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0, bool shamSeal = false)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.FlyingSickle, targets, 4, Source: source, Variant: (byte)(shamSeal ? 1 : 0)) { Owner = owner });
    }

    private static void InitializeFlyingSickleTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Flying Sickle requires model joints.");
        bool shamSeal = group.Variant != 0;
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, shamSeal ? 6 : 0));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryFlyingSickleController(target, BitOperations.TrailingZeroCount(group.Targets), source, end, shamSeal) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteFlyingSickle(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryFlyingSickleController controller:
                if (age == 0)
                {
                    LaunchFlyingSickle(controller, pass);
                }
                if (age == 17)
                {
                    pass.Hitmarks.Add(new(controller.PrimaryTarget, 9));
                    pass.Contact(controller.Target);
                }
                if (age is >= 14 and <= 16)
                {
                    Ff7BattlePrimaryContext context = pass.Context!;
                    Func<int> next = context.NextCrt;
                    for (int i = 0; i < 2; i++)
                    {
                        int bone = context.JointSelector?.Invoke(controller.PrimaryTarget, 0) ?? throw new InvalidOperationException("FFVII Flying Sickle requires the primary target joint selector.");
                        Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(context.ActorPoint(controller.Target, bone, Vector3.Zero));
                        Ff7BattleBraverPoint position = ScatterPoint(anchor, 500, next);
                        pass.Allocate(new Ff7BattlePrimaryFlyingSickleSprite(position, next() % 5 + 2, controller.ShamSeal) { Owner = controller.Owner });
                    }
                }
                return age == 39 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryFlyingSickleSprite sprite:
                pass.Emit(new Ff7BattlePrimaryFlyingSickleSpriteDraw(sprite.Position, sprite.Sprite, age, sprite.ShamSeal));
                if (sprite.Sprite == 1)
                {
                    return age == 7 ? null : sprite with { Age = age + 1, Position = sprite.Position with { Y = (short)(sprite.Position.Y - 50) } };
                }
                return age == 5 ? null : sprite with { Age = age + 1 };
            case Ff7BattlePrimaryFlyingSickleFlight flight:
                int phase = 2048 + ((flight.Reverse ? -age : age) << 12) / 35;
                Ff7BattleBraverPoint local = new((short)(Ff7BattleSearchScopeEffect.Sine(phase) * flight.Radius >> 12), 0, (short)(WaveCosine(phase) * flight.Radius >> 12));
                Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Add(flight.Center, Ff7BattleEffectMatrix.Transform(local, flight.Orbit));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateProjectile(flight.Yaw, (short)(age << 10), flight.Roll);
                pass.Emit(new Ff7BattlePrimaryFlyingSickleModelDraw(point, basis, flight.ShamSeal));
                return age == 34 ? null : flight with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Flying Sickle callback.");
        }
    }

    private static void LaunchFlyingSickle(Ff7BattlePrimaryFlyingSickleController controller, PrimaryPass pass)
    {
        Ff7BattleBraverPoint source = controller.Source;
        Ff7BattleBraverPoint end = controller.End;
        Func<int> next = pass.Context!.NextCrt;
        Ff7BattleBraverPoint center = new((short)((end.X + source.X) / 2), (short)((end.Y + source.Y) / 2), (short)((end.Z + source.Z) / 2));
        short yaw = Ff7BattleEffectMatrix.ProjectileYaw(source, end);
        int dx = (short)(end.X - source.X);
        int dy = (short)(end.Y - source.Y);
        int dz = (short)(end.Z - source.Z);
        int radius = (int)Math.Sqrt(dx * dx + dy * dy + dz * dz) >> 1;
        int count = controller.ShamSeal ? 6 : 1;
        for (int i = 0; i < count; i++)
        {
            Ff7BattleBraverPoint launch = ScatterPoint(source, 400, next);
            pass.Allocate(new Ff7BattlePrimaryFlyingSickleSprite(launch, 1, controller.ShamSeal) { Owner = controller.Owner });
            short roll = (short)(next() & 1023);
            Ff7BattleSearchScopeBasis orbit = Ff7BattleEffectMatrix.RotateYxz(new(0, yaw, roll));
            pass.Allocate(new Ff7BattlePrimaryFlyingSickleFlight(center, yaw, roll, radius, orbit, controller.ShamSeal, (i & 1) != 0) { Owner = controller.Owner });
        }
    }
}
