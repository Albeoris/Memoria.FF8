using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleWaterGunState(short Stretch = 1, int Width = 8192);
public sealed record Ff7BattlePrimaryWaterGunController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint End) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaterGunStream(Ff7BattleBraverPoint Origin, Ff7BattleSearchScopeBasis Basis, short Length) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaterGunSprite(int Resource, Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaterGunModelDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryWaterGunSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleWaterGun(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state with { WaterGun = new() }, new(Ff7BattlePrimaryFamily.WaterGun, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeWaterGunTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Water Gun requires the source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryWaterGunController(target, origin, end) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteWaterGun(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryWaterGunController controller:
                if (age == 0)
                {
                    Ff7BattleBraverPoint start = controller.Origin;
                    Ff7BattleBraverPoint end = controller.End;
                    Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(new((short)(end.X - start.X), (short)(end.Y - start.Y), (short)(end.Z - start.Z)));
                    Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(new(-1024, 0, 0)), aim);
                    pass.Allocate(new Ff7BattlePrimaryWaterGunStream(start, basis, (short)(Length(start, end) * 4096 / 2800)) { Owner = callback.Owner });
                }
                if (age is >= 6 and < 10)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
                        Ff7BattleBraverPoint point = ScatterPoint(center, i < 2 ? 600 : 300, context.NextCrt);
                        pass.Allocate(new Ff7BattlePrimaryWaterGunSprite(i < 2 ? 1 : 2, point) { Owner = callback.Owner });
                    }
                }
                if (age == 10)
                {
                    pass.Contact(controller.Target);
                }
                return age == 14 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryWaterGunStream stream:
                Ff7BattleWaterGunState dimensions = pass.WaterGun ?? throw new InvalidDataException("Missing FFVII Water Gun scale.");
                Ff7BattleSearchScopeBasis transform = Ff7BattleEffectMatrix.Scale(stream.Basis, dimensions.Width, stream.Length * dimensions.Stretch / 4, dimensions.Width);
                pass.Emit(new Ff7BattlePrimaryWaterGunModelDraw(stream.Origin, transform));
                pass.WaterGun = age < 4 ? dimensions with { Stretch = (short)(dimensions.Stretch + 1) } : dimensions with { Width = dimensions.Width - 2048 };
                return age == 7 ? null : stream with { Age = age + 1 };
            case Ff7BattlePrimaryWaterGunSprite sprite:
                pass.Emit(new Ff7BattlePrimaryWaterGunSpriteDraw(sprite.Resource, sprite.Position, age));
                return age == (sprite.Resource == 1 ? 11 : 5) ? null : sprite with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Water Gun callback.");
        }
    }
}
