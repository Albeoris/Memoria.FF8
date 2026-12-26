using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryTarotStarController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint End, int Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTarotStarLayer(int Resource, Ff7BattleBraverPoint Position, int First, int FirstStep, int Second, int SecondStep, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTarotStarStone(int Model, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, int Flight, int Spin, int Scale, int Growth) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTarotStarRay(int Resource, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Midpoint, Ff7BattleSearchScopeBasis Aim, int Length) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTarotStarModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTarotStarSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, byte Brightness, int Scale, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryCardOutcome? AdvanceTarotStar(Ff7BattlePrimaryCardOutcome outcome, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = outcome.Age;
        if (outcome.Selector == 0x34)
        {
            if (age != 90)
            {
                return outcome with { Age = age + 1 };
            }
            int radius = Math.Min(1900, context.UnscaledRadius(outcome.Target) + 224);
            Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.TargetMaskCenter?.Invoke(outcome.Targets) ?? throw new InvalidOperationException("FFVII Hidden One requires a target center."));
            pass.Allocate(new Ff7BattlePrimaryRemoveController((ushort)(outcome.Targets & outcome.HitMask), center, radius, (ushort)(outcome.Targets & ~outcome.HitMask)) { Owner = outcome.Owner });
            pass.PositionedSounds.Add(new(79, -1, 64, Point: center));
            return null;
        }
        if (age == 90)
        {
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Star requires the source and target joints.");
            Ff7BattleBraverPoint target = Ff7BattleBraverPoint.At(joint(outcome.Target, 0));
            int radius = Math.Min(1900, context.UnscaledRadius(outcome.Target) + 672);
            Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(outcome.Source, 10));
            source = source with { Y = (short)(source.Y - 504) };
            pass.Allocate(new Ff7BattlePrimaryTarotStarController(outcome.Target, source, target, radius) { Owner = outcome.Owner });
            pass.PositionedSounds.Add(new(473, -1, 64, Point: target));
        }
        if (age is >= 78 and < 90)
        {
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
        }
        pass.StageTransparency = (short)(age switch
        {
            < 78 => 0,
            < 90 => (age - 78) * 341,
            < 142 => 4096,
            _ => (150 - age) * 512
        });
        return age == 150 ? null : outcome with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? ExecuteTarotStar(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryTarotStarController controller:
                AdvanceTarotStarController(controller, pass, context.NextCrt);
                return callback.Age == 60 ? null : controller with { Age = callback.Age + 1 };
            case Ff7BattlePrimaryTarotStarLayer layer:
                return AdvanceTarotStarLayer(layer, pass);
            case Ff7BattlePrimaryTarotStarStone stone:
                return AdvanceTarotStarStone(stone, pass, context.NextCrt);
            case Ff7BattlePrimaryTarotStarRay ray:
                SceneCameraPlacement camera = context.ScriptCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Star requires its script camera.");
                Ff7BattleSearchScopeBasis facing = Ff7BattleEffectMatrix.FaceCameraXZ(ray.Midpoint, camera);
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(facing, ray.Aim), 8192, ray.Length, 8192);
                int repeat = ray.Resource == 1 ? 12 : 4;
                int frame = ray.Age < repeat ? ray.Age : repeat + ((ray.Age - repeat) & 3);
                byte brightness = ExpandEffectBrightness(128 - Math.Max(0, ray.Age - 36) * 10);
                pass.Emit(new Ff7BattlePrimaryTarotStarSpriteDraw(ray.Resource, ray.Origin, frame, brightness, 4096, basis));
                return ray.Age == 48 ? null : ray with { Age = ray.Age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Star callback.");
        }
    }

    private static void AdvanceTarotStarController(Ff7BattlePrimaryTarotStarController controller, PrimaryPass pass, Func<int> random)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattleBraverPoint start = controller.Origin;
        Ff7BattleBraverPoint end = controller.End;
        int radius = controller.Radius;
        if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryTarotStarLayer(4, start, 0, random() % 72 + 64, 0, random() % 58 + 44, 1462) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryTarotStarLayer(12, start, 224, -(random() % 30 + 24), -100, random() % 20 + 12, 1376) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryTarotStarLayer(11, start, 18, -(random() % 40 + 36), 36, (random() & 31) + 22, 1339) { Owner = owner });
        }
        if (age == 6)
        {
            Ff7BattleBraverPoint midpoint = new((short)((start.X + end.X) >> 1), 0, (short)((start.Z + end.Z) >> 1));
            for (int i = 0; i < 10; i++)
            {
                short x = (short)(end.X + random() % (2 * radius) - radius);
                short z = (short)(end.Z + random() % (2 * radius) - radius);
                Vector3 delta = new(x - start.X, -start.Y, z - start.Z);
                (short dx, short dy, short dz) = Ff7BattleSearchScopeEffect.NormalizeComponents(delta, out int squared);
                int length = Math.Min(short.MaxValue, (int)Math.Sqrt(squared) * 4096 / 1920);
                Ff7BattleSearchScopeBasis aim = Ice3SmokeBasis(-dx, -dy, -dz, 4096);
                pass.Allocate(new Ff7BattlePrimaryTarotStarRay(i < 5 ? 1 : 2, start, midpoint, aim, length) { Owner = owner });
            }
        }
        if (age is >= 10 and <= 49)
        {
            int half = radius >> 1;
            Ff7BattleBraverPoint point = new((short)(end.X + random() % radius - half), (short)(end.Y + random() % radius - half), (short)(end.Z + random() % radius - half));
            int size = 3200 * (random() % 3584 + 2560) >> 12;
            pass.Allocate(new Ff7BattlePrimaryTarotStarLayer(22, point, 0, 0, 0, 0, size) { Owner = owner });
        }
        if (age is >= 15 and <= 39 && (age & 1) != 0)
        {
            int flight = 12 + (random() & 3);
            int spread = (radius / 3) * 2;
            short x = (short)(end.X + random() % (2 * spread) - spread);
            short z = (short)(end.Z + random() % (2 * spread) - spread);
            Ff7BattleBraverPoint velocity = new((short)((x - start.X) / flight), (short)(-start.Y / flight), (short)((z - start.Z) / flight));
            int model = 5 + random() % 6;
            int spin = random() % 96 + 48;
            int scale = (random() % 3584 + 2560) * 1764 >> 13;
            pass.Allocate(new Ff7BattlePrimaryTarotStarStone(model, start, velocity, flight, spin, scale, scale / flight) { Owner = owner });
        }
        if (age == 55)
        {
            pass.Contact(controller.Target);
        }
    }

    private static Ff7BattlePrimaryTarotStarStone? AdvanceTarotStarStone(Ff7BattlePrimaryTarotStarStone stone, PrimaryPass pass, Func<int> random)
    {
        int age = stone.Age;
        short pitch = (short)(age * stone.Spin);
        Ff7BattleSearchScopeBasis turn = Ff7BattleEffectMatrix.RotateXyz(new(pitch, 0, (short)(age * (stone.Spin >> 1))));
        int size = stone.Scale;
        pass.Emit(new Ff7BattlePrimaryTarotStarModelDraw(stone.Model, stone.Position, Ff7BattleEffectMatrix.Scale(turn, size, size, size), 255));
        if (age >= stone.Flight + 4 || stone.Position.Y >= -120)
        {
            int spin = random() % 68 + 78;
            int width = size + (random() & 511) + 256;
            pass.Allocate(new Ff7BattlePrimaryTarotStarLayer(3, stone.Position with { Y = 0 }, pitch, spin, size * 2, 0, width) { Owner = stone.Owner });
            return null;
        }
        Ff7BattleBraverPoint speed = stone.Velocity;
        Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(stone.Position, speed);
        Ff7BattleBraverPoint velocity = new((short)(speed.X - (speed.X >> 6)), (short)(speed.Y - (speed.Y >> 6)), (short)(speed.Z - (speed.Z >> 6)));
        return stone with { Age = age + 1, Position = position, Velocity = velocity, Scale = size + stone.Growth, Growth = stone.Growth + (stone.Growth >> 6) };
    }

    private static Ff7BattlePrimaryTarotStarLayer? AdvanceTarotStarLayer(Ff7BattlePrimaryTarotStarLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        int model = layer.Resource;
        int first = layer.First;
        int second = layer.Second;
        int scale = layer.Scale;
        if (model == 22)
        {
            pass.Emit(new Ff7BattlePrimaryTarotStarSpriteDraw(22, layer.Position, age, 255, scale));
            return age == 3 ? null : layer with { Age = age + 1 };
        }
        if (model == 3)
        {
            Ff7BattleSearchScopeBasis turn = Ff7BattleEffectMatrix.RotateXyz(new(0, (short)first, 0));
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(turn, scale, second, scale);
            pass.Emit(new Ff7BattlePrimaryTarotStarModelDraw(3, layer.Position, basis, ExpandEffectBrightness(128 - 12 * age)));
            return age == 10 ? null : layer with
            {
                Age = age + 1,
                First = first + layer.FirstStep,
                FirstStep = layer.FirstStep - (layer.FirstStep >> 3),
                Second = second - (second >> 3),
                Scale = scale + (scale >> 3)
            };
        }
        BattleRotationWords rotation = model == 11 ? new((short)first, (short)second, 0) : new((short)first, 0, (short)second);
        Ff7BattleSearchScopeBasis orientation = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(rotation), scale, scale, scale);
        int level = Math.Min(8, Math.Min(age, 54 - age));
        int cycle = age % 6;
        byte weight = model switch
        {
            4 => ExpandEffectBrightness(cycle < 3 ? cycle * 42 : 128 - (cycle - 3) * 42),
            11 => (byte)Math.Max(0, 255 - ((8 - level) << 5)),
            12 => ExpandEffectBrightness(level * 24),
            _ => throw new InvalidDataException("Unknown FFVII Star model.")
        };
        pass.Emit(new Ff7BattlePrimaryTarotStarModelDraw(model == 12 ? 12 + age % 10 : model, layer.Position, orientation, weight));
        return age == 54 ? null : layer with { Age = age + 1, First = first + layer.FirstStep, Second = second + layer.SecondStep };
    }
}
