using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBombBlastFade : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBombBlastController(int Source, int Target, Ff7BattleBraverPoint Origin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBombBlastLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Velocity = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBombBlastDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Weight, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBombBlast(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.BombBlast, targets, 4, Source: source) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryBombBlastFade { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeBombBlastTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Vector3 origin = context.JointPoint?.Invoke(group.Source, 0) ?? throw new InvalidOperationException("FFVII Bomb Blast requires the source joint.");
        pass.Allocate(new Ff7BattlePrimaryBombBlastController(group.Source, target, Ff7BattleBraverPoint.At(origin)) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteBombBlast(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryBombBlastFade fade)
        {
            if (age == 0)
            {
                pass.StageRed = 0;
                pass.StageGreen = 0;
                pass.StageBlue = 0;
                pass.FadeTo(4096, 20);
            }
            if (age == 39)
            {
                pass.FadeTo(0, 20);
                return null;
            }
            return fade with { Age = age + 1 };
        }
        if (callback is Ff7BattlePrimaryBombBlastController controller)
        {
            AdvanceBombBlast(controller, pass);
            return age == 49 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryBombBlastLayer layer = (Ff7BattlePrimaryBombBlastLayer)callback;
        int resource = layer.Resource;
        int duration;
        if (resource == 0)
        {
            int width = 12288 + age * 256;
            Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 64), 0));
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(rotation, width, 8192 + age * 256, width);
            pass.Emit(new Ff7BattlePrimaryBombBlastDraw(0, layer.Position, age, width, ExpandEffectBrightness(128 - 4 * age), basis));
            duration = 30;
        }
        else if (resource == 10)
        {
            pass.Emit(new Ff7BattlePrimaryBombBlastDraw(10, layer.Position, Math.Min(7, age), 8192 + age * 192, ExpandEffectBrightness(96 - age * 4)));
            duration = 24;
        }
        else
        {
            pass.Emit(new Ff7BattlePrimaryBombBlastDraw(resource, layer.Position, age, resource == 6 ? 12288 : 8192, 255));
            duration = resource switch
            {
                >= 1 and <= 4 => 12,
                5 or 7 => 8,
                6 => 16,
                _ => throw new InvalidDataException("Unknown FFVII Bomb Blast sprite.")
            };
        }
        if (age + 1 == duration)
        {
            return null;
        }
        Ff7BattleBraverPoint next = layer.Velocity is { } velocity ? Ff7BattleEffectMatrix.Add(layer.Position, velocity) : layer.Position;
        return layer with { Age = age + 1, Position = next };
    }

    private static void AdvanceBombBlast(Ff7BattlePrimaryBombBlastController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattleBraverPoint p = controller.Origin;
        Func<int> random = WaveRandom(pass);
        if (age < 15)
        {
            Ff7BattleBraverPoint point = ScatterPoint(p, 600, random);
            pass.Allocate(new Ff7BattlePrimaryBombBlastLayer(1 + (random() & 3), point) { Owner = owner });
        }
        if (age == 15)
        {
            SpawnBombBlastDebris(p, pass, random);
            pass.PositionedSounds.Add(new(152, controller.Source, 0));
        }
        if (age is 16 or 20 or 24)
        {
            int angle = ((age - 15) >> 2) * 1365;
            Ff7BattleBraverPoint point = new((short)(p.X + (Ff7BattleSearchScopeEffect.Sine(angle) * 1200 >> 12)), 0, (short)(p.Z + (WaveCosine(angle) * 1200 >> 12)));
            pass.Allocate(new Ff7BattlePrimaryBombBlastLayer(0, point) { Owner = owner });
        }
        if (age is >= 16 and <= 20)
        {
            for (int i = 0; i < 4; i++)
            {
                Ff7BattleBraverPoint point = new((short)(p.X + random() % 1600 - 800), (short)(-random() % 1200), (short)(p.Z + random() % 1600 - 800));
                pass.Allocate(new Ff7BattlePrimaryBombBlastLayer(10, point) { Owner = owner });
            }
            for (int i = 0; i < 8; i++)
            {
                int angle = random() & 4095;
                Ff7BattleBraverPoint step = new((short)(Ff7BattleSearchScopeEffect.Sine(angle) * 60 >> 12), (short)(-120 - random() % 40), (short)(WaveCosine(angle) * 60 >> 12));
                pass.Allocate(new Ff7BattlePrimaryBombBlastLayer(6, p with { Y = -200 }, step) { Owner = owner });
            }
        }
        if (age is >= 33 and <= 43)
        {
            pass.Allocate(new Ff7BattlePrimaryBombBlastLayer(5, ScatterPoint(p, 600, random)) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryBombBlastLayer(7, ScatterPoint(p, 600, random)) { Owner = owner });
        }
        if (age == 40)
        {
            pass.Contact(controller.Target);
        }
    }

    private static void SpawnBombBlastDebris(Ff7BattleBraverPoint center, PrimaryPass pass, Func<int> random)
    {
        for (int i = 0; i < 12; i++)
        {
            Ff7BattleBraverPoint point = new((short)(center.X + random() % 400 - 200), 0, (short)(center.Z + random() % 400 - 200));
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.BombBlast, point, 8) { Velocity = BlastVelocity(random, 300), FixedFrame = random() % 20 });
        }
        for (int i = 0; i < 12; i++)
        {
            short pitch = (short)(-random() % 1024);
            short yaw = (short)(i * 256);
            Ff7BattleBraverPoint local = new((short)(WaveCosine(pitch) * 200 >> 12), (short)(Ff7BattleSearchScopeEffect.Sine(pitch) * 200 >> 12), 0);
            Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.Transform(local, Ff7BattleEffectMatrix.RotateYxz(new(0, yaw, 0)));
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, yaw, (short)(pitch + 1024)));
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.BombBlast, center with { Y = 0 }, 9) { Velocity = velocity, Basis = basis });
        }
    }
}
