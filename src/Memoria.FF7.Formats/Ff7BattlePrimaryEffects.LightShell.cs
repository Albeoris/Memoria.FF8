using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryLightShellController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool FourLaser = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLightShellLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Step = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool FourLaser = false, int Frame = 0, int Scale = 4096) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLightShellDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Weight = 255, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool FourLaser = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleLightShell(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0, bool fourLaser = false)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.LightShell, targets, 4, Source: source, Variant: fourLaser ? (byte)1 : (byte)0) { Owner = owner });
    }

    private static void InitializeLightShellTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Light Shell requires the source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryLightShellController(target, origin, destination, group.Variant != 0) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteLightShell(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryLightShellController controller)
        {
            bool fourLaser = controller.FourLaser;
            if (fourLaser && age == 0)
            {
                pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
                pass.FadeTo(4096, 10);
            }
            if (age == 0 || (fourLaser && age is 3 or 6))
            {
                Ff7BattleBraverPoint step = Ff7BattleEffectMatrix.ProjectileStep(controller.Origin, controller.Destination, fourLaser ? 15 : 20);
                pass.Allocate(new Ff7BattlePrimaryLightShellLayer(1, controller.Origin, step, fourLaser) { Owner = controller.Owner });
            }
            if (age == 20)
            {
                pass.Contact(controller.Target);
            }
            if (age >= 19 && age < (fourLaser ? 38 : 28))
            {
                Ff7BattlePrimaryContext context = pass.Context!;
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Light Shell requires the selected actor joint.");
                if (age == (fourLaser ? 25 : 20))
                {
                    pass.Allocate(new Ff7BattlePrimaryLightShellLayer(0, Ff7BattleBraverPoint.At(joint(controller.Target, 0)), FourLaser: fourLaser) { Owner = controller.Owner });
                    pass.PositionedSounds.Add(new(393, controller.Target, 64));
                }
                short Scatter(float value) => (short)((short)value + context.NextCrt() % 1600 - 800);
                int count = fourLaser && age < 28 ? 6 : 3;
                for (int i = 0; i < count; i++)
                {
                    Vector3 center = joint(controller.Target, 0);
                    Ff7BattleBraverPoint spark = new(Scatter(center.X), Scatter(center.Y), Scatter(center.Z));
                    if (!fourLaser)
                    {
                        pass.Allocate(new Ff7BattlePrimaryLightShellLayer(15 + i, spark) { Owner = controller.Owner });
                        continue;
                    }
                    bool ray = i >= 3;
                    int resource = ray ? 15 : 16 + context.NextCrt() % 3;
                    int frame = ray ? context.NextCrt() % 7 : 0;
                    int scale = ray ? 4096 + (context.NextCrt() % 3 << 11) : 8192;
                    int angle = context.NextCrt() & 4095;
                    int speed = ray ? 60 : 120;
                    short x = (short)(WaveCosine(angle) * speed >> 12);
                    short y = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * speed >> 12);
                    var axis = Ff7BattleEffectMatrix.RotateYxzRight(new(0, (short)(context.NextCrt() & 4095), 0));
                    Ff7BattleBraverPoint step = new((short)(x * axis.X / 4096), y, (short)(x * axis.Z / 4096));
                    pass.Allocate(new Ff7BattlePrimaryLightShellLayer(resource, spark, step, true, frame, scale) { Owner = controller.Owner });
                }
            }
            if (fourLaser && age == 40)
            {
                pass.FadeTo(0, 10);
            }
            return age == (fourLaser ? 49 : 39) ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryLightShellLayer layer = (Ff7BattlePrimaryLightShellLayer)callback;
        Ff7BattleBraverPoint position = layer.Position;
        if (layer.Resource == 0)
        {
            pass.Emit(new Ff7BattlePrimaryLightShellDraw(0, position, age, 4096 + age * 800, Ff7BattleStageFade.Alpha((short)(age * 256)), layer.FourLaser));
            return age == 14 ? null : layer with { Age = age + 1 };
        }
        if (layer.Resource >= 15)
        {
            bool ray = layer.FourLaser && layer.Resource == 15;
            byte weight = ray ? ExpandEffectBrightness(Ff7BattleSearchScopeEffect.Sine(age * 128) * 80 >> 12) : (byte)255;
            int scale = ray ? layer.Scale + age * 384 : 8192;
            pass.Emit(new Ff7BattlePrimaryLightShellDraw(layer.Resource, position, ray ? layer.Frame : age, scale, weight, layer.FourLaser));
            return age == (ray ? 15 : 5) ? null : layer with { Age = age + 1, Position = layer.Step is null ? position : Ff7BattleEffectMatrix.Add(position, layer.Step) };
        }

        // Eleven positions span the world origin. The second submits three overlapping quads.
        for (int index = 0; index < 11; index++)
        {
            int numerator = 6 - index;
            Ff7BattleBraverPoint point = new((short)(position.X * numerator / 6), (short)(position.Y * numerator / 6), (short)(position.Z * numerator / 6));
            if (index == 1)
            {
                int scale = 8192 + (Ff7BattleSearchScopeEffect.Sine(age * 1024) >> 1);
                pass.Emit(new Ff7BattlePrimaryLightShellDraw(2, point, 0, scale, FourLaser: layer.FourLaser));
                pass.Emit(new Ff7BattlePrimaryLightShellDraw(3, point, 0, 4096, FourLaser: layer.FourLaser));
            }
            pass.Emit(new Ff7BattlePrimaryLightShellDraw(index == 0 ? 1 : index + 3, point, 0, 4096, FourLaser: layer.FourLaser));
        }
        return age == (layer.FourLaser ? 14 : 19) ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(position, layer.Step!) };
    }
}
