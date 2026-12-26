namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryLuckyGirlController(int Source, ushort Targets, Ff7BattleBraverPoint? Anchor = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLuckyGirlLayer(int Resource, Ff7BattleBraverPoint Anchor, int Scale, int Phase, int Step, int Drift = 0, int Amplitude = 0, int X = 0, int Y = 0, int BaseY = 0, Ff7BattleParticlePoint[]? Trail = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLuckyGirlDraw(int Resource, Ff7BattleBraverPoint Anchor, int Scale, int Brightness, bool Additive, Ff7BattleParticlePoint Offset = default) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleLuckyGirl(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryLuckyGirlController(source, targets) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteLuckyGirl(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryLuckyGirlController controller)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            if (controller.Anchor is not { } anchor)
            {
                anchor = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Source, 0));
                anchor = anchor with { Y = (short)(anchor.Y - 800) };
            }
            if (age == 6)
            {
                pass.Allocate(new Ff7BattlePrimaryLuckyGirlLayer(0, anchor, 3072, 0, 0) { Owner = controller.Owner });
            }
            if (age == 14)
            {
                pass.Allocate(new Ff7BattlePrimaryLuckyGirlLayer(1, anchor, 409, 2048, 500, 60, 200, 230, -270, -270, []) { Owner = controller.Owner });
                pass.PositionedSounds.Add(new(269, -1, 64, Point: anchor));
            }
            if (age == 30)
            {
                for (int target = 0; target < 10; target++)
                {
                    if ((controller.Targets & 1 << target) != 0)
                    {
                        Ff7BattleBraverPoint joint = Ff7BattleBraverPoint.At(context.JointPoint!(target, 0));
                        pass.Allocate(new Ff7BattlePrimaryLuckyGirlLayer(2, joint, 0, 350, 350) { Owner = controller.Owner });
                    }
                }
                pass.PositionedSounds.Add(new(284, -1, 64, Point: Ff7BattleBraverPoint.At(context.TargetMaskCenter!(controller.Targets))));
            }
            if (age == 55)
            {
                pass.ContactMask(controller.Targets);
            }
            return age == 60 ? null : controller with { Age = age + 1, Anchor = anchor };
        }
        Ff7BattlePrimaryLuckyGirlLayer layer = (Ff7BattlePrimaryLuckyGirlLayer)callback;
        if (layer.Resource == 1)
        {
            return MoveLuckyHeart(layer, pass);
        }
        bool emblem = layer.Resource == 0;
        int brightness = emblem ? Math.Min(128, Math.Min(age, 50 - age) * 16) : 128 - Math.Max(0, age - 6) * 21;
        pass.Emit(new Ff7BattlePrimaryLuckyGirlDraw(layer.Resource, layer.Anchor, layer.Scale, brightness, !emblem || age < 8 || age >= 42));
        if (emblem)
        {
            return age == 50 ? null : layer with { Age = age + 1 };
        }
        return age == 12 ? null : layer with
        {
            Age = age + 1,
            Scale = 19200 * Ff7BattleSearchScopeEffect.Sine(layer.Phase) >> 12,
            Phase = layer.Phase + layer.Step,
            Step = layer.Step - layer.Step / 6
        };
    }

    private static Ff7BattlePrimaryCallback? MoveLuckyHeart(Ff7BattlePrimaryLuckyGirlLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        int brightness = age < 6 ? age * 21 : 128 - Math.Max(0, age - 14) * 21;
        bool additive = age < 6 || age >= 14;
        int scale = layer.Scale;
        Ff7BattleParticlePoint head = new((short)layer.X, (short)layer.Y, (short)(-600 - (scale >> 3)));
        pass.Emit(new Ff7BattlePrimaryLuckyGirlDraw(1, layer.Anchor, scale, brightness, additive, head));
        foreach (Ff7BattleParticlePoint point in layer.Trail!)
        {
            scale = scale / 3 * 2;
            brightness = brightness / 3 * 2;
            pass.Emit(new Ff7BattlePrimaryLuckyGirlDraw(1, layer.Anchor, scale, brightness, additive, point));
        }
        if (age == 20)
        {
            return null;
        }
        Ff7BattleParticlePoint[] trail = new Ff7BattleParticlePoint[Math.Min(4, layer.Trail.Length + 1)];
        trail[0] = head with { Z = -600 };
        Array.Copy(layer.Trail, 0, trail, 1, trail.Length - 1);
        int y = layer.BaseY + (layer.Drift * Ff7BattleSearchScopeEffect.Sine(1300 + 1024) >> 12);
        return layer with
        {
            Age = age + 1,
            X = layer.X - (layer.Drift * Ff7BattleSearchScopeEffect.Sine(1300) >> 12),
            Y = y + (layer.Amplitude * Ff7BattleSearchScopeEffect.Sine(layer.Phase) >> 12),
            BaseY = y,
            Drift = layer.Drift + (layer.Drift >> 4),
            Amplitude = layer.Amplitude + (layer.Amplitude >> 4),
            Phase = layer.Phase + layer.Step,
            Step = layer.Step - (layer.Step >> 4),
            Scale = layer.Scale + 409,
            Trail = trail
        };
    }
}
