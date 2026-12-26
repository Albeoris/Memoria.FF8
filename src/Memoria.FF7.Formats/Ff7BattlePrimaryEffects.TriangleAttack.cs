using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleTriangleLevels(short Faces, short Electricity);
public sealed record Ff7BattlePrimaryTriangleAttackController(int Target, Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;

public enum Ff7BattleTrianglePart
{
    Pyramid,
    Electricity,
    Glow,
    Light,
    Hit
}

public sealed record Ff7BattlePrimaryTriangleAttackLayer(Ff7BattleTrianglePart Part, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Step = null, int Resource = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTriangleAttackModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTriangleAttackSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis[] TriangleFaces =
    [
        Ff7BattleEffectMatrix.RotateYxz(new(1240, 0, 0)),
        Ff7BattleEffectMatrix.RotateYxz(new(1240, 1365, 0)),
        Ff7BattleEffectMatrix.RotateYxz(new(1240, 2730, 0))
    ];

    public static Ff7BattlePrimaryState ScheduleTriangleAttack(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.TriangleAttack, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeTriangleAttackTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Triangle Attack requires the original joints.");
        _ = joint(group.Source, 0);
        pass.Allocate(new Ff7BattlePrimaryTriangleAttackController(target, Ff7BattleBraverPoint.At(joint(target, 0))) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteTriangleAttack(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryTriangleAttackController controller)
        {
            AdvanceTriangleAttackController(controller, pass);
            return age == 79 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryTriangleAttackLayer layer = (Ff7BattlePrimaryTriangleAttackLayer)callback;
        Ff7BattleBraverPoint position = layer.Position;
        int duration;
        switch (layer.Part)
        {
            case Ff7BattleTrianglePart.Pyramid:
                duration = 40;
                position = AdvanceTrianglePyramid(pass, layer);
                break;
            case Ff7BattleTrianglePart.Electricity:
                duration = 20;
                DrawTriangleElectricity(pass, position with { Y = 0 }, age);
                break;
            case Ff7BattleTrianglePart.Glow:
                duration = 20;
                int scale = Ff7BattleSearchScopeEffect.Sine(age * 102) * 4;
                pass.Emit(new Ff7BattlePrimaryTriangleAttackSpriteDraw(20, position, age & 1, scale, 255));
                if (age < 12)
                {
                    ReadOnlySpan<short> turns = [2, 8, 5, 0, 3, 10, 1, 4, 6, 11, 7, 9];
                    Func<int> random = pass.Context!.NextCrt;
                    int roll = turns[age] * 340 + random() % 200 - 100;
                    pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.TriangleAttack, position, 18 + (random() & 1), roll));
                }
                break;
            case Ff7BattleTrianglePart.Light:
                duration = 16;
                int size = 2048 + age * 600;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(UltimaBeamTilt, size, size, size);
                pass.Emit(new Ff7BattlePrimaryTriangleAttackModelDraw(8, position, basis, Ff7BattleStageFade.Alpha((short)(age << 8))));
                break;
            case Ff7BattleTrianglePart.Hit:
                duration = layer.Resource == 17 ? 8 : 12;
                pass.Emit(new Ff7BattlePrimaryTriangleAttackSpriteDraw(layer.Resource, position, age, 8192, layer.Resource == 17 ? (byte)128 : (byte)192));
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Triangle Attack layer.");
        }
        return age + 1 == duration ? null : layer with { Age = age + 1, Position = position };
    }

    private static void AdvanceTriangleAttackController(Ff7BattlePrimaryTriangleAttackController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattleBraverPoint end = controller.Position;
        if (age == 0)
        {
            Ff7BattleBraverPoint origin = new(0, -600, -1700);
            Ff7BattleBraverPoint step = new((short)(end.X / 5), -280, (short)((end.Z - origin.Z) / 5));
            pass.Allocate(new Ff7BattlePrimaryTriangleAttackLayer(Ff7BattleTrianglePart.Pyramid, origin, step) { Owner = owner });
        }
        if (age == 38)
        {
            pass.Allocate(new Ff7BattlePrimaryTriangleAttackLayer(Ff7BattleTrianglePart.Electricity, end) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryTriangleAttackLayer(Ff7BattleTrianglePart.Glow, end) { Owner = owner });
            pass.StageRed = 32;
            pass.StageGreen = 32;
            pass.StageBlue = 32;
            pass.FadeTo(4096, 10);
        }
        if (age == 60)
        {
            pass.Allocate(new Ff7BattlePrimaryTriangleAttackLayer(Ff7BattleTrianglePart.Light, end) { Owner = owner });
        }
        if (age == 63)
        {
            pass.Contact(controller.Target);
            pass.PositionedSounds.Add(new(149, controller.Target, 0));
        }
        if (age is >= 59 and <= 62)
        {
            Func<int> random = pass.Context!.NextCrt;
            Ff7BattleBraverPoint point = ScatterPoint(end, 300, random);
            pass.Allocate(new Ff7BattlePrimaryTriangleAttackLayer(Ff7BattleTrianglePart.Hit, point, Resource: 13 + (random() & 3)) { Owner = owner });
            for (int i = 0; i < 2; i++)
            {
                pass.Allocate(new Ff7BattlePrimaryTriangleAttackLayer(Ff7BattleTrianglePart.Hit, ScatterPoint(end, 800, random), Resource: 17) { Owner = owner });
            }
        }
        if (age == 79)
        {
            pass.FadeTo(0, 10);
        }
    }

    private static Ff7BattleBraverPoint AdvanceTrianglePyramid(PrimaryPass pass, Ff7BattlePrimaryTriangleAttackLayer layer)
    {
        int age = layer.Age;
        Ff7BattleBraverPoint position = layer.Position;
        short level = pass.TriangleLevels.Faces;
        if (age >= 15 || (age & 1) == 0)
        {
            short pitch = (short)(Math.Clamp(age - 15, 0, 10) * 128 + Math.Max(0, age - 25) * 256);
            Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new(pitch, (short)(pitch + 2048), 0));
            int scale = 24576 - Math.Max(0, age - 25) * 2000;
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(rotation, scale, scale, scale);
            pass.Emit(new Ff7BattlePrimaryTriangleAttackModelDraw(age % 6, position, basis, ExpandEffectBrightness(level)));
            byte weight = Ff7BattleStageFade.Alpha((short)(4096 - (level << 5)));
            pass.Emit(new Ff7BattlePrimaryTriangleAttackModelDraw(6, position, basis, weight));
            pass.Emit(new Ff7BattlePrimaryTriangleAttackModelDraw(7, position, basis, weight));
            foreach (Ff7BattleSearchScopeBasis face in TriangleFaces)
            {
                Ff7BattleSearchScopeBasis tilted = Ff7BattleEffectMatrix.Compose(face, rotation);
                pass.Emit(new Ff7BattlePrimaryTriangleAttackModelDraw(7, position, Ff7BattleEffectMatrix.Scale(tilted, scale, scale, scale), weight));
            }
        }
        pass.TriangleLevels = pass.TriangleLevels with { Faces = (short)(level + (age < 15 ? 8 : age >= 25 ? -4 : 0)) };
        if (age is >= 15 and < 20)
        {
            return Ff7BattleEffectMatrix.Add(position, layer.Step!);
        }
        return age >= 25 ? position with { Y = (short)(position.Y + 80) } : position;
    }

    private static void DrawTriangleElectricity(PrimaryPass pass, Ff7BattleBraverPoint ground, int age)
    {
        short level = pass.TriangleLevels.Electricity;
        int model = 9 + (age & 3);
        byte weight = ExpandEffectBrightness(level * 4);
        for (int i = 0; i < 2; i++)
        {
            short yaw = (short)(age * (i == 0 ? 64 : -64));
            int width = i == 0 ? 12288 : 20480;
            Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateXyz(new(0, yaw, 0));
            pass.Emit(new Ff7BattlePrimaryTriangleAttackModelDraw(model, ground, Ff7BattleEffectMatrix.Scale(rotation, width, 8192, width), weight));
        }
        pass.TriangleLevels = pass.TriangleLevels with { Electricity = (short)(level + (age < 8 ? 1 : age > 12 ? -1 : 0)) };
    }
}
