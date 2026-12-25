using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimarySmokeBulletController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint End) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySmokeBulletTrail(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySmokeBulletSprite(Ff7BattleBraverPoint Position, int Resource) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySmokeBulletCloud(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySmokeBulletSpriteDraw(Ff7BattleBraverPoint Position, int Resource, int Frame, int Scale, byte Brightness) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimarySmokeBulletCloudDraw(Ff7BattleBraverPoint Position, int Phase, byte Brightness) : Ff7BattlePrimaryDraw
{
    public int RowOffset(int row) => Ff7BattlePrimaryEffects.RibbonOffset(Phase + row * 800);
}

public static partial class Ff7BattlePrimaryEffects
{
    public static int RibbonOffset(int angle) => Ff7BattleSearchScopeEffect.Sine(angle) * 8 >> 12;

    public static Ff7BattlePrimaryState ScheduleSmokeBullet(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.SmokeBullet, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeSmokeBulletTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Smoke Bullet requires source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimarySmokeBulletController(target, origin, end) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteSmokeBullet(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimarySmokeBulletController controller:
                AdvanceSmokeBullet(pass, controller);
                return age == 29 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimarySmokeBulletTrail trail:
                pass.Emit(new Ff7BattlePrimarySmokeBulletSpriteDraw(trail.Position, 0, 0, trail.Scale, ExpandEffectBrightness(128 - age * 4)));
                return age == 7 ? null : trail with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(trail.Position, trail.Step) };
            case Ff7BattlePrimarySmokeBulletSprite sprite:
                int duration = sprite.Resource switch
                {
                    2 => 16,
                    3 => 5,
                    >= 4 and <= 7 => 12,
                    8 => 8,
                    _ => throw new InvalidDataException("Unknown FFVII Smoke Bullet sprite.")
                };
                pass.Emit(new Ff7BattlePrimarySmokeBulletSpriteDraw(sprite.Position, sprite.Resource, age, sprite.Resource == 2 ? 4096 : 8192, 255));
                return age + 1 == duration ? null : sprite with { Age = age + 1 };
            case Ff7BattlePrimarySmokeBulletCloud cloud:
                pass.Emit(new Ff7BattlePrimarySmokeBulletCloudDraw(cloud.Position, age * 256, (byte)(120 - age * 6)));
                return age == 19 ? null : cloud with
                {
                    Age = age + 1,
                    Position = Ff7BattleEffectMatrix.Add(cloud.Position, cloud.Velocity),
                    Velocity = Ff7BattleEffectMatrix.ApplyEighthDrag(cloud.Velocity)
                };
            default:
                throw new InvalidDataException("Unknown FFVII Smoke Bullet callback.");
        }
    }

    private static void AdvanceSmokeBullet(PrimaryPass pass, Ff7BattlePrimarySmokeBulletController controller)
    {
        Ff7BattleBraverPoint end = controller.End;
        int age = controller.Age;
        if (age == 0)
        {
            ReadOnlySpan<short> scales = [4096, 6144, 5120, 4352, 2432, 1536];
            Ff7BattleBraverPoint source = controller.Origin;
            Ff7BattleBraverPoint delta = new((short)(end.X - source.X), (short)(end.Y - source.Y), (short)(end.Z - source.Z));
            Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, 0, 300), Ff7BattleSearchScopeEffect.AimFromDirection(delta));
            Ff7BattleBraverPoint step = new((short)(delta.X / 14), (short)(delta.Y / 14), (short)(delta.Z / 14));
            for (int i = 0; i < scales.Length; i++)
            {
                int distance = scales.Length - i;
                Ff7BattleBraverPoint point = new((short)(source.X + offset.X * distance), (short)(source.Y + offset.Y * distance), (short)(source.Z + offset.Z * distance));
                pass.Allocate(new Ff7BattlePrimarySmokeBulletTrail(point, step, scales[i] * 6 >> 2) { Owner = controller.Owner });
            }
        }
        Func<int> random = pass.Context!.NextCrt;
        if (age == 8)
        {
            pass.Allocate(new Ff7BattlePrimarySmokeBulletSprite(ScatterPoint(end, 300, random), 3) { Owner = controller.Owner });
            for (int i = 0; i < 4; i++)
            {
                pass.Allocate(new Ff7BattlePrimarySmokeBulletSprite(ScatterPoint(end, 600, random), 2) { Owner = controller.Owner });
            }
            for (int i = 0; i < 12; i++)
            {
                BattleRotationWords rotation = new((short)(random() & 4095), (short)(random() & 4095), 0);
                Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.Transform(new(0, 0, 200), Ff7BattleEffectMatrix.RotateYxz(rotation));
                pass.Allocate(new Ff7BattlePrimarySmokeBulletCloud(end, velocity) { Owner = controller.Owner });
            }
        }
        if (age is >= 9 and <= 27)
        {
            pass.Allocate(new Ff7BattlePrimarySmokeBulletSprite(ScatterPoint(end, 500, random), 8) { Owner = controller.Owner });
            pass.Allocate(new Ff7BattlePrimarySmokeBulletSprite(ScatterPoint(end, 500, random), (random() & 3) + 4) { Owner = controller.Owner });
        }
        if (age == 25)
        {
            pass.Contact(controller.Target);
        }
    }
}
