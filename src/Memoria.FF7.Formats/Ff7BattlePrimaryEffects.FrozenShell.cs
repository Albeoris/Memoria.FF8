using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleColdSnapState(Ff7BattleSearchScopeBasis Aim, int ShatterAge = 0);
public sealed record Ff7BattlePrimaryColdSnapController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAvalancheController(ushort Targets, int Direction) : Ff7BattlePrimaryCallback;
public enum Ff7BattleFrozenLayer
{
    Lance,
    Mist,
    Ice,
    Snow,
    SnowCover,
    SnowThaw
}
public sealed record Ff7BattlePrimaryFrozenLayer(Ff7BattleFrozenLayer Layer, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Step = null, int Direction = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFrozenSprite(int Resource, Ff7BattleBraverPoint Position, int Angle = 0, int Radius = 0, int Direction = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFrozenModelDraw(bool Avalanche, int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight = 255) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFrozenSpriteDraw(bool Avalanche, int Resource, Ff7BattleBraverPoint Position, int Frame, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFrozenShellDraw(bool Avalanche, Ff7BattleBraverPoint Position, int Step) : Ff7BattlePrimaryDraw
{
    public int FallAge(int rank)
    {
        return Math.Max(0, Step - rank / (Avalanche ? 2 : 4));
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleColdSnap(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null) { StageRed = 0, StageGreen = 0, StageBlue = 64, ColdSnap = null };
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.ColdSnap, targets, 4, Source: source) { Owner = owner });
        pass.FadeTo(3072, 10);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState ScheduleAvalanche(Ff7BattlePrimaryState state, ushort targets, Vector3 origin, Vector3 center, int owner = 0)
    {
        ValidateTargets(targets);
        int direction = Ff7BattleBraverPoint.At(origin).Z > Ff7BattleBraverPoint.At(center).Z ? -1 : 1;
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryAvalancheController(targets, direction) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeColdSnapTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Cold Snap requires the source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 6));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(Ff7BattleEffectMatrix.ProjectileStep(origin, end, 8));
        pass.ColdSnap = new(aim, pass.ColdSnap?.ShatterAge ?? 0);
        pass.Allocate(new Ff7BattlePrimaryColdSnapController(target, origin, end) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteFrozenShell(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryColdSnapController cold:
                Ff7BattleBraverPoint source = AdvanceColdSnap(cold, pass, context.NextCrt);
                return cold.Age == 69 ? null : cold with { Age = cold.Age + 1, Origin = source };
            case Ff7BattlePrimaryAvalancheController snow:
                AdvanceAvalanche(snow, pass, context);
                return snow.Age == 99 ? null : snow with { Age = snow.Age + 1 };
            case Ff7BattlePrimaryFrozenLayer layer:
                return AdvanceFrozenLayer(layer, pass, context.NextCrt);
            case Ff7BattlePrimaryFrozenSprite sprite:
                return AdvanceFrozenSprite(sprite, pass);
            default:
                throw new InvalidDataException("Unknown FFVII frozen shell callback.");
        }
    }

    private static Ff7BattleBraverPoint AdvanceColdSnap(Ff7BattlePrimaryColdSnapController controller, PrimaryPass pass, Func<int> random)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattleBraverPoint end = controller.Destination;
        Ff7BattleBraverPoint source = controller.Origin;
        if (age < 15)
        {
            Ff7BattleSearchScopeBasis aim = pass.ColdSnap!.Aim;
            if (age == 0)
            {
                source = Ff7BattleEffectMatrix.Add(source, Ff7BattleEffectMatrix.Transform(new(0, 0, 200), aim));
                pass.Allocate(new Ff7BattlePrimaryFrozenSprite(12, source) { Owner = owner });
            }
            Ff7BattleBraverPoint step = Ff7BattleEffectMatrix.ProjectileStep(source, end, 8);
            for (int i = 0; i < 3; i++)
            {
                int angle = (age << 9) + 1365 * i;
                Ff7BattleBraverPoint local = new((short)(WaveCosine(angle) * 80 >> 12), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 80 >> 12), (short)(random() % 100 - 50));
                Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Add(source, Ff7BattleEffectMatrix.Transform(local, aim));
                pass.Allocate(new Ff7BattlePrimaryFrozenLayer(Ff7BattleFrozenLayer.Lance, point, step) { Owner = owner });
            }
        }
        if (age is >= 9 and < 18)
        {
            pass.Allocate(new Ff7BattlePrimaryFrozenSprite(10, ScatterPoint(end, 400, random)) { Owner = owner });
        }
        if (age == 13)
        {
            pass.Allocate(new Ff7BattlePrimaryFrozenLayer(Ff7BattleFrozenLayer.Ice, end) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryFrozenLayer(Ff7BattleFrozenLayer.Mist, end with { Y = (short)(end.Y - 1400) }) { Owner = owner });
            pass.PositionedSounds.Add(new(391, controller.Target, 0));
        }
        if (age == 65)
        {
            pass.Contact(controller.Target);
        }
        if (age == 69)
        {
            pass.FadeTo(0, 10);
        }
        return source;
    }

    private static void AdvanceAvalanche(Ff7BattlePrimaryAvalancheController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryFrozenLayer(Ff7BattleFrozenLayer.Snow, new(0, 0, (short)(-8192 * controller.Direction)), Direction: controller.Direction) { Owner = owner });
        }
        if (age is 40 or >= 87 and < 94)
        {
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Avalanche requires the target joints.");
            for (int mask = controller.Targets; mask != 0; mask &= mask - 1)
            {
                Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(joint(BitOperations.TrailingZeroCount(mask), 0));
                if (age == 40)
                {
                    pass.Allocate(new Ff7BattlePrimaryFrozenLayer(Ff7BattleFrozenLayer.SnowCover, center) { Owner = owner });
                }
                else
                {
                    pass.Allocate(new Ff7BattlePrimaryFrozenSprite(3, ScatterPoint(center, 300, context.NextCrt)) { Owner = owner });
                }
            }
            if (age == 40)
            {
                pass.Allocate(new Ff7BattlePrimaryFrozenLayer(Ff7BattleFrozenLayer.SnowThaw, new(0, 0, 0)) { Owner = owner });
                pass.PositionedSounds.Add(new(393, -1, 64));
            }
        }
        if (age == 90)
        {
            pass.ContactMask(controller.Targets);
        }
    }

    private static Ff7BattlePrimaryFrozenLayer? AdvanceFrozenLayer(Ff7BattlePrimaryFrozenLayer layer, PrimaryPass pass, Func<int> random)
    {
        int age = layer.Age;
        Ff7BattleBraverPoint point = layer.Position;
        switch (layer.Layer)
        {
            case Ff7BattleFrozenLayer.Lance:
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(new(-1024, 0, 0)), pass.ColdSnap!.Aim);
                pass.Emit(new Ff7BattlePrimaryFrozenModelDraw(false, 0, point, Ff7BattleEffectMatrix.Scale(basis, 1024, 1024, 1024)));
                return age == 6 ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(point, layer.Step!) };
            case Ff7BattleFrozenLayer.Mist:
                int sine = Ff7BattleSearchScopeEffect.Sine(age << 7);
                for (int i = 0; i < 2; i++)
                {
                    int width = (sine * (i == 0 ? 16384 : 12288) + 8192) >> 12;
                    short turn = (short)((i == 0 ? age : -age) << 8);
                    Ff7BattleSearchScopeBasis swirl = Ff7BattleEffectMatrix.RotateYxz(new(0, turn, 0));
                    pass.Emit(new Ff7BattlePrimaryFrozenModelDraw(false, 9, point, Ff7BattleEffectMatrix.Scale(swirl, width, 12288, width), 64));
                }
                point = point with { Y = (short)(point.Y + 190) };
                int radius = (sine * 800 + 400) >> 12;
                for (int i = 0; i < 3; i++)
                {
                    pass.Allocate(new Ff7BattlePrimaryFrozenSprite(11, point, random() & 4095, radius) { Owner = layer.Owner });
                }
                return age == 14 ? null : layer with { Age = age + 1, Position = point };
            case Ff7BattleFrozenLayer.Ice:
                if (age < 30)
                {
                    pass.Emit(new Ff7BattlePrimaryFrozenModelDraw(false, 1 + Math.Min(age / 2, 7), point, StoneShellBasis));
                }
                else
                {
                    Ff7BattleColdSnapState shared = pass.ColdSnap!;
                    pass.Emit(new Ff7BattlePrimaryFrozenShellDraw(false, point, shared.ShatterAge));
                    pass.ColdSnap = shared with { ShatterAge = shared.ShatterAge + 1 };
                }
                return age == 59 ? null : layer with { Age = age + 1 };
            case Ff7BattleFrozenLayer.Snow:
                int direction = layer.Direction;
                Ff7BattleSearchScopeBasis snow = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(direction * -1024), 0));
                Ff7BattleSearchScopeBasis mountain = Ff7BattleEffectMatrix.Scale(snow, 8192 + 300 * age, 400 * age, 20480);
                pass.Emit(new Ff7BattlePrimaryFrozenModelDraw(true, age <= 42 ? 0 : 1, point, mountain, ExpandEffectBrightness(Math.Min(128, (50 - age) << 4))));
                if (age < 15)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        Ff7BattleBraverPoint bank = new((short)((random() & 16383) - 8192), 0, point.Z);
                        pass.Allocate(new Ff7BattlePrimaryFrozenSprite(2, bank, Direction: direction) { Owner = layer.Owner });
                    }
                }
                pass.CameraFocusYDelta += (short)(64 - (age & 1) * 128);
                point = point with { Z = (short)(point.Z + (1000 - 15 * age) * direction) };
                return age == 49 ? null : layer with { Age = age + 1, Position = point };
            case Ff7BattleFrozenLayer.SnowCover:
                pass.Emit(new Ff7BattlePrimaryFrozenShellDraw(true, point, Math.Max(0, age - 30)));
                if (age is >= 30 and < 48)
                {
                    int angle = random() & 4095;
                    short x = (short)(point.X + (Ff7BattleSearchScopeEffect.Sine(angle) * 700 >> 12));
                    short z = (short)(point.Z + (WaveCosine(angle) * 700 >> 12));
                    short y = (short)(-90 * (age - 30) + random() % 400 - 200);
                    pass.Allocate(new Ff7BattlePrimaryFrozenSprite(4, new(x, y, z)) { Owner = layer.Owner });
                }
                return age == 59 ? null : layer with { Age = age + 1 };
            case Ff7BattleFrozenLayer.SnowThaw:
                if (age == 30)
                {
                    pass.PositionedSounds.Add(new(394, -1, 64));
                }
                return age == 59 ? null : layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII frozen shell layer.");
        }
    }

    private static Ff7BattlePrimaryFrozenSprite? AdvanceFrozenSprite(Ff7BattlePrimaryFrozenSprite sprite, PrimaryPass pass)
    {
        int age = sprite.Age;
        Ff7BattleBraverPoint point = sprite.Position;
        int resource = sprite.Resource;
        if (resource == 12)
        {
            Ff7BattleSearchScopeBasis aim = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(new(0, -1024, 0)), pass.ColdSnap!.Aim);
            pass.Emit(new Ff7BattlePrimaryFrozenSpriteDraw(false, resource, point, age & 3, Ff7BattleEffectMatrix.Scale(aim, 4608, 4608, 4608)));
            return age == 19 ? null : sprite with { Age = age + 1 };
        }
        if (resource == 11)
        {
            short x = (short)(point.X + (WaveCosine(sprite.Angle) * sprite.Radius >> 12));
            short z = (short)(point.Z + (Ff7BattleSearchScopeEffect.Sine(sprite.Angle) * sprite.Radius >> 12));
            pass.Emit(new Ff7BattlePrimaryFrozenSpriteDraw(false, resource, new(x, point.Y, z), age));
            return age == 7 ? null : sprite with { Age = age + 1, Angle = sprite.Angle + 256, Position = point with { Y = (short)(point.Y - 50) } };
        }
        pass.Emit(new Ff7BattlePrimaryFrozenSpriteDraw(resource < 10, resource, point, age));
        if (resource == 2)
        {
            point = point with { Y = (short)(point.Y - 100), Z = (short)(point.Z + 900 * sprite.Direction) };
        }
        if (resource == 4)
        {
            point = point with { Y = (short)(point.Y + 80) };
        }
        int last = resource switch { 3 => 11, 4 => 7, _ => 15 };
        return age == last ? null : sprite with { Age = age + 1, Position = point };
    }
}
