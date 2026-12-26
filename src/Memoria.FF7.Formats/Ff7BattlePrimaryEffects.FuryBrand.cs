using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFuryBrandController(ushort Targets, Ff7BattleBraverPoint? Center, Ff7BattleFuryBrandTarget[] Anchors) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFuryBrandLayer(int Resource, Ff7BattleParticlePoint Position, int Scale, int Offset = 0, int Velocity = 0, short Roll = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFuryBrandDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, int Scale, byte Weight, int Offset = 0, short Roll = 0) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattleFuryBrandTarget(Ff7BattleParticlePoint Ground, int Offset);

public static partial class Ff7BattlePrimaryEffects
{
    public static (short Cosine, short Sine) LimitSpriteTilt(short angle)
    {
        (short x, short y, _) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, 0, angle));
        return (x, y);
    }

    public static Ff7BattlePrimaryState ScheduleFuryBrand(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryFuryBrandController(targets, null, []) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteFuryBrand(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryFuryBrandController controller)
        {
            return AdvanceFuryBrand(controller, pass);
        }

        Ff7BattlePrimaryFuryBrandLayer layer = (Ff7BattlePrimaryFuryBrandLayer)callback;
        int age = layer.Age;
        Ff7BattleParticlePoint point = layer.Position;
        switch (layer.Resource)
        {
            case 0:
                if (age == 15)
                {
                    return null;
                }
                int fade = Math.Max(0, age - 5) * 4096 / 10;
                pass.Emit(new Ff7BattlePrimaryFuryBrandDraw(0, point, 0, age * 4096 / 15, Ff7BattleStageFade.Alpha((short)fade)));
                break;
            case 1:
                pass.Emit(new Ff7BattlePrimaryFuryBrandDraw(1, point, 0, layer.Scale, Ff7BattleStageFade.Alpha((short)(age * 512))));
                if (age == 7)
                {
                    return null;
                }
                break;
            case 2:
                if (age == 10)
                {
                    return null;
                }
                int light = 128 - Math.Max(0, age - 5) * 128 / 5;
                pass.Emit(new Ff7BattlePrimaryFuryBrandDraw(2, point, layer.Roll == 0 ? 1 : 0, layer.Scale, (byte)Math.Min(255, light * 2), layer.Offset, layer.Roll));
                break;
            case 3 or 4:
                pass.Emit(new Ff7BattlePrimaryFuryBrandDraw(layer.Resource, point, age, layer.Scale, 255));
                if (age == 7)
                {
                    return null;
                }
                point = point with { Y = (short)(point.Y + layer.Velocity) };
                break;
            case 5:
                for (int i = 0; i < 2; i++)
                {
                    int angle = (2 * age + i) * 2048 / 30;
                    int y = -((4096 - WaveCosine(angle)) * 500 >> 12);
                    int scale = Ff7BattleSearchScopeEffect.Sine(angle) * 768 >> 12;
                    pass.Allocate(new Ff7BattlePrimaryFuryBrandLayer(1, point with { Y = (short)y }, scale) { Owner = layer.Owner });
                }
                if (age == 14)
                {
                    return null;
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Fury Brand layer.");
        }
        return layer with { Age = age + 1, Position = point };
    }

    private static Ff7BattlePrimaryCallback? AdvanceFuryBrand(Ff7BattlePrimaryFuryBrandController controller, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = controller.Age;
        int owner = controller.Owner;
        if (age == 0)
        {
            Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.TargetMaskCenter?.Invoke(controller.Targets) ?? throw new InvalidOperationException("FFVII Fury Brand requires the group center."));
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Fury Brand requires target joints.");
            Ff7BattleFuryBrandTarget[] anchors = new Ff7BattleFuryBrandTarget[BitOperations.PopCount(controller.Targets)];
            int index = 0;
            for (int target = 0; target < 10; target++)
            {
                if ((controller.Targets & (1 << target)) != 0)
                {
                    Vector3 position = joint(target, 0);
                    anchors[index++] = new(new((short)position.X, 0, (short)position.Z), -context.UnscaledRadius(target));
                }
            }
            return controller with { Center = center, Anchors = anchors, Age = 1 };
        }

        if (age is 55 or 75)
        {
            pass.PositionedSounds.Add(new((ushort)(age == 55 ? 314 : 372), -1, 64, Point: controller.Center));
            if (age == 75)
            {
                pass.ReleaseSound(314, 15);
                pass.ReleaseSound(372, 15);
            }
        }
        if (age is 55 or 57 or 59)
        {
            short roll = age switch
            {
                55 => -256,
                57 => 256,
                _ => 0
            };
            foreach (Ff7BattleFuryBrandTarget anchor in controller.Anchors)
            {
                pass.Allocate(new Ff7BattlePrimaryFuryBrandLayer(2, anchor.Ground, 12288, anchor.Offset, Roll: roll) { Owner = owner });
            }
            pass.Allocate(new Ff7BattlePrimaryGoblinPunchFlash(1) { Owner = owner });
        }
        if (age is >= 65 and < 70)
        {
            foreach (Ff7BattleFuryBrandTarget anchor in controller.Anchors)
            {
                for (int i = 0; i < 3; i++)
                {
                    int resource = 3 + (context.NextCrt() & 1);
                    int angle = context.NextCrt() & 4095;
                    int x = anchor.Ground.X + (Ff7BattleSearchScopeEffect.Sine(angle) * 400 >> 12);
                    int y = -(context.NextCrt() % 1000);
                    int z = anchor.Ground.Z + (WaveCosine(angle) * 400 >> 12);
                    int velocity = -(50 + context.NextCrt() % 50);
                    pass.Allocate(new Ff7BattlePrimaryFuryBrandLayer(resource, new((short)x, (short)y, (short)z), 6144, Velocity: velocity) { Owner = owner });
                }
            }
        }
        if (age == 75)
        {
            foreach (Ff7BattleFuryBrandTarget anchor in controller.Anchors)
            {
                pass.Allocate(new Ff7BattlePrimaryFuryBrandLayer(5, anchor.Ground, 0) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimaryFuryBrandLayer(0, anchor.Ground, 0) { Owner = owner });
            }
        }
        if (age == 85)
        {
            pass.ContactMask(controller.Targets);
            return null;
        }
        return controller with { Age = age + 1 };
    }
}
