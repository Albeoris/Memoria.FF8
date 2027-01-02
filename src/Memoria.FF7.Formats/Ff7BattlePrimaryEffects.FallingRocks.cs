using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFallingRocksController(int Target) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFallingRocksShake : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFallingRocksLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleParticlePoint Velocity = default, short Roll = 0, short Spin = 0, int Frame = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFallingRocksDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, byte Weight, Ff7BattleSearchScopeBasis? Basis = null, short Roll = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleFallingRocks(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.FallingRocks, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeFallingRocksTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Falling Rocks requires the actor joints.");
        joint(group.Source, 5);
        joint(target, 0);
        pass.Allocate(new Ff7BattlePrimaryFallingRocksController(target) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteFallingRocks(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryFallingRocksController controller)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            if (age == 0)
            {
                Ff7BattleBraverPoint target = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
                pass.Allocate(new Ff7BattlePrimaryFallingRocksLayer(0, target with { Y = -2000 }, new(0, 100, 0)) { Owner = controller.Owner });
            }
            if (age == 4)
            {
                for (int i = 0; i < 5; i++)
                {
                    Vector3 p = context.JointPoint!(controller.Target, 0);
                    Ff7BattleBraverPoint point = new((short)((short)p.X + context.NextCrt() % 800 - 400), (short)((short)p.Y + context.NextCrt() % 400 - 800), (short)((short)p.Z + context.NextCrt() % 800 - 400));
                    pass.Allocate(new Ff7BattlePrimaryFallingRocksLayer(11, point) { Owner = controller.Owner });
                }
            }
            if (age is 5 or 20)
            {
                pass.Allocate(new Ff7BattlePrimaryFallingRocksShake { Owner = controller.Owner });
            }
            if (age == 5)
            {
                pass.Contact(controller.Target);
            }
            return age == 49 ? null : controller with { Age = age + 1 };
        }
        if (callback is Ff7BattlePrimaryFallingRocksShake shake)
        {
            pass.CameraFocusYDelta += (short)((6 - age) * ((age & 1) == 0 ? 5 : -5));
            return age == 5 ? null : shake with { Age = age + 1 };
        }

        Ff7BattlePrimaryFallingRocksLayer layer = (Ff7BattlePrimaryFallingRocksLayer)callback;
        if (layer.Resource == 11)
        {
            pass.Emit(new Ff7BattlePrimaryFallingRocksDraw(11, layer.Position, age, 255));
            return age == 7 ? null : layer with { Age = age + 1 };
        }
        if (layer.Resource == 13)
        {
            pass.Emit(new Ff7BattlePrimaryFallingRocksDraw(13, layer.Position, layer.Frame, 255, Roll: (short)(age * 256)));
        }
        else
        {
            EmitFallingRock(layer, pass);
        }

        int gravity = layer.Resource switch
        {
            0 => 30,
            1 or 2 => 10,
            13 => 40,
            _ => 80
        };
        Ff7BattleParticlePoint velocity = layer.Velocity with { Y = (short)(layer.Velocity.Y + gravity) };
        Ff7BattleBraverPoint position = new((short)(layer.Position.X + velocity.X), (short)(layer.Position.Y + velocity.Y), (short)(layer.Position.Z + velocity.Z));
        short roll = (short)(layer.Roll + layer.Spin);
        if (layer.Resource < 3)
        {
            if (age == (layer.Resource == 0 ? 4 : 9))
            {
                SplitFallingRock(layer, pass, position, velocity, roll);
                return null;
            }
        }
        else if (layer.Resource == 13)
        {
            if (age == 14)
            {
                return null;
            }
            if (position.Y > 0)
            {
                position = position with { Y = (short)-position.Y };
                velocity = velocity with { Y = (short)-velocity.Y };
            }
        }
        else
        {
            if (age == 19)
            {
                return null;
            }
            if (position.Y > -100)
            {
                position = position with { Y = -100 };
                velocity = velocity with { Y = (short)-velocity.Y };
            }
        }
        return layer with { Age = age + 1, Position = position, Velocity = velocity, Roll = roll };
    }

    private static void SplitFallingRock(Ff7BattlePrimaryFallingRocksLayer layer, PrimaryPass pass, Ff7BattleBraverPoint position, Ff7BattleParticlePoint velocity, short roll)
    {
        Func<int> random = WaveRandom(pass);
        bool first = layer.Resource == 0;
        short y = first ? (short)-140 : velocity.Y;
        for (int i = 0; i < 2; i++)
        {
            int sign = i == 0 ? 1 : -1;
            short x = (short)(velocity.X + (first ? 50 : 40) * sign);
            Ff7BattleParticlePoint step = new(x, y, (short)(random() % 200 - 100));
            int resource = first ? 1 + i : 3 + (layer.Resource - 1) * 2 + i;
            pass.Allocate(new Ff7BattlePrimaryFallingRocksLayer(resource, position, step, roll, (short)(sign * 100)) { Owner = layer.Owner });
        }
        for (int i = 0; i < 6; i++)
        {
            int radial = 100 + random() % 100;
            int angle = random() & 4095;
            Ff7BattleParticlePoint step = new((short)(WaveCosine(angle) * radial >> 12), y, (short)(Ff7BattleSearchScopeEffect.Sine(angle) * radial >> 12));
            pass.Allocate(new Ff7BattlePrimaryFallingRocksLayer(13, position, step, Frame: random() & 15) { Owner = layer.Owner });
        }
    }

    private static void EmitFallingRock(Ff7BattlePrimaryFallingRocksLayer layer, PrimaryPass pass)
    {
        int resource = layer.Resource;
        int intensity = 8;
        if (resource >= 3)
        {
            if (layer.Age == 0)
            {
                pass.FallingRocksAlternate = false;
            }
            if (pass.FallingRocksAlternate)
            {
                resource += 4;
            }
            intensity = Math.Min(8, 20 - layer.Age);
        }

        Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new(0, 0, layer.Roll));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(rotation, 6144, 6144, 6144);
        pass.Emit(new Ff7BattlePrimaryFallingRocksDraw(resource, layer.Position, layer.Age, ExpandEffectBrightness(intensity * 16), basis));
        if (layer.Resource < 3)
        {
            return;
        }

        int shadow = 128 - (-layer.Position.Y >> 4);
        if (shadow > 0)
        {
            Ff7BattleBraverPoint ground = layer.Position with { Y = 0 };
            SceneCameraPlacement camera = pass.Context?.CurrentCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Falling Rocks requires the rendered camera.");
            if ((int)BattleCameraBasis.Create(camera).Transform(ground.Position).Z > 0)
            {
                pass.FallingRocksAlternate = true;
                pass.Emit(new Ff7BattlePrimaryFallingRocksDraw(12, ground, 0, ExpandEffectBrightness(shadow * intensity >> 3)));
            }
        }
    }
}
