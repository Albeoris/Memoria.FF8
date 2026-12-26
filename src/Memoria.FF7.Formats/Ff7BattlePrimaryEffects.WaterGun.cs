using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleWaterGunState(short Stretch = 1, int Width = 8192);
public sealed record Ff7BattlePrimaryWaterGunController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint End, bool Oil = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaterGunStream(Ff7BattleBraverPoint Origin, Ff7BattleSearchScopeBasis Basis, short Length, bool Oil = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryOilPuddle(Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaterGunSprite(int Resource, Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaterGunModelDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, bool Oil = false, int Resource = 0, byte Alpha = 255) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryWaterGunSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis OilPuddleBasis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(1024, 0, 0)), 10240, 10240, 10240);

    public static Ff7BattlePrimaryState ScheduleOil(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state with { Oil = state.Oil ?? new() }, new(Ff7BattlePrimaryFamily.Oil, targets, 4, Source: source) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleWaterGun(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state with { WaterGun = new() }, new(Ff7BattlePrimaryFamily.WaterGun, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeWaterGunTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Water Gun requires the source and target joints.");
        bool oil = group.Family == Ff7BattlePrimaryFamily.Oil;
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, oil ? 0 : 8));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryWaterGunController(target, origin, end, oil) { Owner = group.Owner });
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
                    pass.Allocate(new Ff7BattlePrimaryWaterGunStream(start, basis, (short)(Length(start, end) * 4096 / 2800), controller.Oil) { Owner = callback.Owner });
                }
                int firstSplash = controller.Oil ? 5 : 6;
                if (age >= firstSplash && age < firstSplash + 4)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
                        Ff7BattleBraverPoint point = ScatterPoint(center, i < 2 ? 600 : 300, context.NextCrt);
                        if (controller.Oil)
                        {
                            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.Oil, point, i < 2 ? 10 : 11));
                        }
                        else
                        {
                            pass.Allocate(new Ff7BattlePrimaryWaterGunSprite(i < 2 ? 1 : 2, point) { Owner = callback.Owner });
                        }
                    }
                }
                if (controller.Oil && age == 15)
                {
                    pass.Allocate(new Ff7BattlePrimaryOilPuddle(controller.End with { Y = 0 }) { Owner = callback.Owner });
                    pass.PositionedSounds.Add(new(10, controller.Target, 0));
                }
                if (age == (controller.Oil ? 40 : 10))
                {
                    pass.Contact(controller.Target);
                }
                return age == (controller.Oil ? 49 : 14) ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryWaterGunStream stream:
                ref Ff7BattleWaterGunState? current = ref (stream.Oil ? ref pass.Oil : ref pass.WaterGun);
                Ff7BattleWaterGunState dimensions = current ?? throw new InvalidDataException("Missing FFVII Water Gun scale.");
                Ff7BattleSearchScopeBasis transform = Ff7BattleEffectMatrix.Scale(stream.Basis, dimensions.Width, stream.Length * dimensions.Stretch / 4, dimensions.Width);
                pass.Emit(new Ff7BattlePrimaryWaterGunModelDraw(stream.Origin, transform, stream.Oil));
                current = age < 4 ? dimensions with { Stretch = (short)(dimensions.Stretch + 1) } : dimensions with { Width = dimensions.Width - 2048 };
                return age == 7 ? null : stream with { Age = age + 1 };
            case Ff7BattlePrimaryOilPuddle puddle:
                pass.Emit(new Ff7BattlePrimaryWaterGunModelDraw(puddle.Position, OilPuddleBasis, true, (age & 7) + 1, ExpandEffectBrightness((short)(pass.OilAlpha * 12))));
                if (age < 8)
                {
                    pass.OilAlpha++;
                }
                else if (age > 12)
                {
                    pass.OilAlpha--;
                }
                return age == 19 ? null : puddle with { Age = age + 1 };
            case Ff7BattlePrimaryWaterGunSprite sprite:
                pass.Emit(new Ff7BattlePrimaryWaterGunSpriteDraw(sprite.Resource, sprite.Position, age));
                return age == (sprite.Resource == 1 ? 11 : 5) ? null : sprite with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Water Gun callback.");
        }
    }
}
