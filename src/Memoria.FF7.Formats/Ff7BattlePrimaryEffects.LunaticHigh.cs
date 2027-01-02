using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryLunaticHighController(ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLunaticHighLayer(Ff7BattleParticlePoint Center, int Radius, ImmutableArray<Ff7BattleLunaticSmoke> Smoke) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleLunaticSmoke(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, short Scale, byte Frame = 0);
public sealed record Ff7BattlePrimaryLunaticHighDraw(int Resource, Ff7BattleParticlePoint Position, int Scale, int Frame, byte Weight = 255) : Ff7BattlePrimaryDraw
{
    public ImmutableArray<Ff7BattleLunaticSmoke> Smoke { get; init; } = [];
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleLunaticHigh(Ff7BattlePrimaryState state, ushort targets)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryLunaticHighController(targets));
    }

    private static Ff7BattlePrimaryCallback? ExecuteLunaticHigh(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        if (callback is Ff7BattlePrimaryLunaticHighController controller)
        {
            if (age == 0)
            {
                pass.StageRed = 72;
                pass.StageGreen = 64;
                pass.StageBlue = 0;
                for (int target = 0; target < 10; target++)
                {
                    if ((controller.Targets & 1 << target) != 0)
                    {
                        Vector3 point = context.JointPoint!(target, 0);
                        pass.Allocate(new Ff7BattlePrimaryLunaticHighLayer(new((short)point.X, 0, (short)point.Z), context.UnscaledRadius(target) + 300, []) { Owner = controller.Owner });
                    }
                }
            }
            if (age == 35)
            {
                pass.ContactMask(controller.Targets);
            }
            pass.StageTransparency = (short)(256 * Math.Min(8, Math.Min(age, 40 - age)));
            if (age == 40)
            {
                pass.StageRed = pass.StageGreen = 0;
                pass.PositionedSounds.Add(new(0, -1, 64, Point: Ff7BattleBraverPoint.At(context.TargetMaskCenter!(controller.Targets))));
                return null;
            }
            return controller with { Age = age + 1 };
        }
        Ff7BattlePrimaryLunaticHighLayer layer = (Ff7BattlePrimaryLunaticHighLayer)callback;
        int time = age - 1;
        if (time is >= 0 and <= 30)
        {
            byte weight = ExpandEffectBrightness(16 * Math.Min(8, Math.Min(time, 30 - time)));
            pass.Emit(new Ff7BattlePrimaryLunaticHighDraw(1, layer.Center, layer.Radius * 8192 / 750, time, weight));
            pass.Emit(new Ff7BattlePrimaryLunaticHighDraw(2, layer.Center, layer.Radius * 8192 / 350, time, weight));
        }
        if (time is >= 0 and <= 35)
        {
            if (!layer.Smoke.IsEmpty)
            {
                pass.Emit(new Ff7BattlePrimaryLunaticHighDraw(0, layer.Center, 4096, time) { Smoke = layer.Smoke });
            }
            ImmutableArray<Ff7BattleLunaticSmoke> smoke = AdvanceLunaticSmoke(layer, time, context.NextCrt);
            return layer with { Age = age + 1, Smoke = smoke };
        }
        return age == 40 ? null : layer with { Age = age + 1 };
    }

    private static ImmutableArray<Ff7BattleLunaticSmoke> AdvanceLunaticSmoke(Ff7BattlePrimaryLunaticHighLayer layer, int time, Func<int> random)
    {
        if (time >= 34)
        {
            return [];
        }
        int first = time % 16 * 5;
        int spawn = time < 19 ? 5 : 0;
        int count = Math.Min(80, layer.Smoke.Length + spawn);
        ImmutableArray<Ff7BattleLunaticSmoke>.Builder smoke = ImmutableArray.CreateBuilder<Ff7BattleLunaticSmoke>(count);
        for (int slot = 0; slot < count; slot++)
        {
            if (slot >= first && slot < first + spawn)
            {
                int angle = random() % 4096;
                int radius = layer.Radius / 3 * 2 + random() % 100;
                int speed = 90 + random() % 90;
                int y = -20 - random() % 10;
                int scale = 3520 * (3584 + random() % 2816) >> 12;
                int cosine = SilkCosine(angle);
                int sine = SilkSine(angle);
                Ff7BattleParticlePoint point = new((short)(layer.Center.X + (radius * cosine >> 12)), 0, (short)(layer.Center.Z + (radius * sine >> 12)));
                Ff7BattleParticlePoint velocity = new((short)(speed * cosine >> 12), (short)y, (short)(speed * sine >> 12));
                smoke.Add(new(point, velocity, (short)scale));
                continue;
            }
            Ff7BattleLunaticSmoke particle = layer.Smoke[slot];
            if (particle.Frame == 15 || particle.Scale == 0)
            {
                smoke.Add(default);
                continue;
            }
            Ff7BattleParticlePoint p = particle.Position;
            Ff7BattleParticlePoint v = particle.Velocity;
            Ff7BattleParticlePoint moved = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z));
            smoke.Add(new(moved, new((short)(v.X - (v.X >> 3)), v.Y, (short)(v.Z - (v.Z >> 3))), particle.Scale, (byte)(particle.Frame + 1)));
        }
        return smoke.MoveToImmutable();
    }
}
