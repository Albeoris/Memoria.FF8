using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleWaterballField(int Target, int Flight, int Intensity = 0);
public sealed record Ff7BattlePrimaryWaterballController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaterballLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Step = null, int Scale = 4096, int Phase = 0, bool Lead = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaterballDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Weight, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleWaterball(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Waterball, targets, 4, Source: source) { Owner = owner });
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.FadeTo(3072, 10);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeWaterballTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Waterball requires the actor joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleBraverPoint direction = Ff7BattleSearchScopeEffect.Normalize(end.Position - origin.Position);
        Ff7BattleBraverPoint step = new((short)(direction.X * 1000 >> 12), (short)(direction.Y * 1000 >> 12), (short)(direction.Z * 1000 >> 12));
        int flight = step.Z == 0 ? 1 : (end.Z - origin.Z) / step.Z;
        pass.Waterball = new(target, flight, pass.Waterball?.Intensity ?? 0);
        pass.Allocate(new Ff7BattlePrimaryWaterballController(target, origin, step) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(235, group.Source, 0));
    }

    private static Ff7BattlePrimaryCallback? ExecuteWaterball(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        Ff7BattleWaterballField field = pass.Waterball!;
        if (callback is Ff7BattlePrimaryWaterballController controller)
        {
            AdvanceWaterballController(controller, pass);
            if (age == 69)
            {
                pass.FadeTo(0, 10);
                for (int i = 0; i < pass.Slots.Length; i++)
                {
                    if (i != pass.Cursor && pass.Slots[i] is Ff7BattlePrimaryWaterballController)
                    {
                        return null;
                    }
                }
                pass.Waterball = null;
                return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryWaterballLayer layer = (Ff7BattlePrimaryWaterballLayer)callback;
        Ff7BattleBraverPoint p = layer.Position;
        switch (layer.Resource)
        {
            case 0:
                Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 64), 0));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(rotation, 20480, 20480, 20480);
                pass.Emit(new Ff7BattlePrimaryWaterballDraw(0, p with { Y = (short)(p.Y + 400) }, age, 20480, ExpandEffectBrightness(field.Intensity * 8), basis));
                if (age < 37)
                {
                    SpawnWaterballSpray(layer, pass);
                }
                pass.Waterball = field with { Intensity = field.Intensity + (age < 16 ? 1 : age > 29 ? -1 : 0) };
                return age == 44 ? null : layer with { Age = age + 1 };
            case 2:
                pass.Emit(new Ff7BattlePrimaryWaterballDraw(2, p, 0, layer.Scale, 255));
                if (age == field.Flight && layer.Lead)
                {
                    Ff7BattlePrimaryContext context = pass.Context!;
                    Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.JointPoint!(field.Target, 0));
                    pass.Allocate(new Ff7BattlePrimaryWaterballLayer(4, ScatterPoint(center, 400, context.NextCrt), Scale: 12288) { Owner = layer.Owner });
                }
                return age == field.Flight || age == 19 ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(p, layer.Step!) };
            case 7:
            case 9 when layer.Step is null:
                int angle = layer.Phase + age * 256;
                int x = Ff7BattleSearchScopeEffect.Sine(angle) * (100 * age) >> 12;
                int z = WaveCosine(angle) * (100 * age) >> 12;
                Ff7BattleBraverPoint point = new((short)(p.X + x), (short)(p.Y - 200 * age), (short)(p.Z + z));
                pass.Emit(new Ff7BattlePrimaryWaterballDraw(layer.Resource, point, 0, 4096, 255));
                return age == 15 ? null : layer with { Age = age + 1 };
            case 9:
                byte brightness = ExpandEffectBrightness(16 * Math.Min(8, 20 - age));
                pass.Emit(new Ff7BattlePrimaryWaterballDraw(9, p, 0, 2048, brightness));
                Ff7BattleBraverPoint v = layer.Step!;
                return age == 19 ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(p, v), Step = v with { Y = (short)(v.Y + 10) } };
            default:
                int duration = layer.Resource switch
                {
                    1 or 5 => 8,
                    3 => 16,
                    4 => 12,
                    _ => throw new InvalidDataException("Unknown FFVII Waterball animation.")
                };
                pass.Emit(new Ff7BattlePrimaryWaterballDraw(layer.Resource, p, age, layer.Scale, 255));
                return age + 1 == duration ? null : layer with { Age = age + 1, Position = layer.Step is { } step ? Ff7BattleEffectMatrix.Add(p, step) : p };
        }
    }

    private static void AdvanceWaterballController(Ff7BattlePrimaryWaterballController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattlePrimaryContext context = pass.Context!;
        if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryWaterballLayer(1, controller.Origin, Scale: 8192) { Owner = owner });
        }
        if (age < 5)
        {
            Ff7BattleBraverPoint p = controller.Origin;
            Ff7BattleBraverPoint step = controller.Step;
            for (int i = 0; i < 8; i++)
            {
                int n = 7 - i;
                Ff7BattleBraverPoint start = new((short)(p.X + step.X * n / 8), (short)(p.Y + step.Y * n / 8), (short)(p.Z + step.Z * n / 8));
                int scale = 4096 + 200 * (8 * (5 - age) - i);
                // The original stores phase, direction and radius for every launch, even though the sprite only uses the scale.
                context.NextCrt();
                context.NextCrt();
                context.NextCrt();
                pass.Allocate(new Ff7BattlePrimaryWaterballLayer(2, start, step, scale, Lead: i == 0) { Owner = owner });
            }
        }
        if (age is >= 10 and <= 17)
        {
            int angle = (age - 10) * 512 - 1024;
            Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
            Ff7BattleBraverPoint point = new((short)(center.X + (WaveCosine(angle) * 600 >> 12)), (short)(center.Y + (Ff7BattleSearchScopeEffect.Sine(angle) * 600 >> 12)), center.Z);
            pass.Allocate(new Ff7BattlePrimaryWaterballLayer(5, point, Scale: 12288) { Owner = owner });
        }
        if (age == 15)
        {
            Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
            pass.Allocate(new Ff7BattlePrimaryWaterballLayer(0, center with { Y = 0 }) { Owner = owner });
            pass.PositionedSounds.Add(new(446, controller.Target, 0));
        }
        if (age == 55)
        {
            pass.Contact(controller.Target);
        }
    }

    private static void SpawnWaterballSpray(Ff7BattlePrimaryWaterballLayer layer, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < 2; i++)
        {
            int angle = layer.Age * 192 + i * 2048;
            Ff7BattleBraverPoint step = new((short)(Ff7BattleSearchScopeEffect.Sine(angle) * 70 >> 12), -180, (short)(WaveCosine(angle) * 70 >> 12));
            pass.Allocate(new Ff7BattlePrimaryWaterballLayer(3, layer.Position, step, 8192) { Owner = layer.Owner });
        }
        int phase = random() & 4095;
        int resource = (random() & 1) == 0 ? 7 : 9;
        pass.Allocate(new Ff7BattlePrimaryWaterballLayer(resource, layer.Position, Phase: phase) { Owner = layer.Owner });
        for (int i = 0; i < 2; i++)
        {
            int angle = random() & 4095;
            Ff7BattleBraverPoint step = new((short)(Ff7BattleSearchScopeEffect.Sine(angle) * 120 >> 12), (short)(-100 - random() % 100), (short)(WaveCosine(angle) * 120 >> 12));
            pass.Allocate(new Ff7BattlePrimaryWaterballLayer(9, layer.Position, step) { Owner = layer.Owner });
        }
    }
}
