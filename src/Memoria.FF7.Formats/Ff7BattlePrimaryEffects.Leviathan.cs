using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleLeviathanDrop(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity);
public sealed record Ff7BattlePrimaryLeviathanController(Ff7BattleSummonSpace Space, ushort Targets, int Source) : Ff7BattlePrimaryCallback
{
    public ImmutableArray<Ff7BattleLeviathanDrop> Drops { get; init; } = [];
}
public sealed record Ff7BattlePrimaryLeviathanParticle(int Resource, Ff7BattleBraverPoint Position, Ff7BattleParticlePoint Velocity = default, int Sign = 1) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLeviathanDraw(int Resource, int Frame, Ff7BattleBraverPoint Position, int Scale = 4096, int SecondaryScale = 4096, int Fade = 0, Ff7BattleSearchScopeBasis? Basis = null, ImmutableArray<Ff7BattleLeviathanDrop>? Drops = null, int SecondShellSign = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleLeviathan(Ff7BattlePrimaryState state, int targetZ, int yaw, ushort targets, int source, int owner = 0)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryLeviathanController(new(targetZ, yaw), targets, source) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteLeviathan(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryLeviathanParticle particle)
        {
            return AdvanceLeviathanParticle(particle, pass);
        }

        Ff7BattlePrimaryLeviathanController controller = (Ff7BattlePrimaryLeviathanController)callback;
        Ff7BattleSummonSpace space = controller.Space;
        int time = controller.Age;
        if (time == 243)
        {
            return null;
        }
        if (time < 45)
        {
            int radius = 3000 + ((1536 + time * 6144 / 45) * 1000 >> 12);
            for (int i = 0; i < 2; i++)
            {
                var offset = LeviathanOffset(time * 2 + i + 1, radius);
                Ff7BattleBraverPoint start = space.World(new Ff7BattleBraverPoint(offset.X, (short)(offset.Y - 2000), offset.Z));
                Ff7BattleParticlePoint velocity = new((short)(-space.Sign * offset.X / 15), (short)(-offset.Y / 15), (short)(-space.Sign * offset.Z / 15));
                pass.Allocate(new Ff7BattlePrimaryLeviathanParticle(7, start, velocity, space.Sign) { Owner = controller.Owner });
            }
        }
        if (time is >= 15 and < 80)
        {
            int frame = time - 15;
            for (int index = 0; index < 2; index++)
            {
                int angle = frame * (index == 0 ? 16 : -16);
                var rotation = Ff7BattleEffectMatrix.RotateYxz(new((short)angle, (short)(angle * 2), (short)(angle * 4)));
                int scale = Math.Min(45, frame) * (index == 0 ? 102 : 136) + (index == 0 ? 1536 : 2048);
                if (frame >= 45)
                {
                    scale = index == 0 ? 6144 : 8192;
                }
                int fade = frame < 45 ? frame * 240 / 45 : 255 - (frame - 45) * 255 / 19;
                pass.Emit(new Ff7BattlePrimaryLeviathanDraw(frame < 45 ? 0 : 8, frame, new(0, -2000, (short)space.TargetZ), scale, Fade: fade, Basis: space.World(rotation), SecondShellSign: index == 0 ? 0 : space.Sign));
            }
        }
        if (time == 60 || !controller.Drops.IsEmpty)
        {
            controller = AdvanceLeviathanBurst(controller, pass);
        }
        if (time is >= 60 and < 228)
        {
            int index = time - 60;
            int scale = 4096 + (Ff7BattleSearchScopeEffect.Sine(index * 64 & 4095) >> 5);
            pass.Emit(new Ff7BattlePrimaryLeviathanDraw(3, index, new(0, -200, (short)space.TargetZ), scale, Fade: 128, Basis: space.World(Ff7BattleEffectMatrix.RotateYxz(default))));
        }
        if (time is >= 150 and < 195)
        {
            int index = time - 150;
            int y = 4096 - index * 93;
            int z = space.TargetZ + (-5000 + index * 80) * space.Sign;
            pass.Emit(new Ff7BattlePrimaryLeviathanDraw(1, index, new(0, (short)y, (short)z), Fade: 128, Basis: space.World(Ff7BattleEffectMatrix.RotateYxz(new((short)(-64 * index), 0, 0)))));
            pass.Emit(new Ff7BattlePrimaryLeviathanDraw(2, index, new(0, (short)(y - index * 100 / 45), (short)z), Basis: space.World(Ff7BattleEffectMatrix.RotateYxz(default))));
        }
        if (time >= 195)
        {
            int index = time - 195;
            int z = space.TargetZ + (-15000 + index * 500) * space.Sign;
            int fade = Math.Max(0, index - 33) * 4096 / 15;
            pass.Emit(new Ff7BattlePrimaryLeviathanDraw(index < 33 ? 4 : 5, Math.Min(7, index / 2 + 1), new(0, -200, (short)z), Fade: fade, Basis: space.World(Ff7BattleEffectMatrix.RotateYxz(new(0, 2048, 0)))));
        }
        if (time is >= 208 and < 228)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            int yaw = context.ActorRotation(controller.Source).Y;
            for (int slot = 0; slot < 10; slot++)
            {
                if ((controller.Targets & (1 << slot)) == 0)
                {
                    continue;
                }
                Vector3 p = context.JointPoint!(slot, 0);
                int angle = (yaw + (context.NextCrt() & 1023) + 1536) & 4095;
                int radius = context.BaseCollisionRadius?.Invoke(slot) ?? context.CollisionRadius(slot);
                int x = (int)p.X + (radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12);
                int z = (int)p.Z - (radius * Ff7BattleSearchScopeEffect.Sine(angle + 1024) >> 12);
                pass.Allocate(new Ff7BattlePrimaryLeviathanParticle(6, new((short)x, -800, (short)z)) { Owner = controller.Owner });
            }
        }
        return controller with { Age = time + 1 };
    }

    private static Ff7BattleParticlePoint LeviathanOffset(int index, int radius)
    {
        (short x, short y, short z) = Ff7BattleEffectMatrix.RotateYxzRight(new((short)(index * 0x456), (short)(index * 0x567), (short)(index * 0x678)));
        return new((short)(x * radius / 4096), (short)(y * radius / 4096), (short)(z * radius / 4096));
    }

    private static Ff7BattlePrimaryCallback? AdvanceLeviathanParticle(Ff7BattlePrimaryLeviathanParticle particle, PrimaryPass pass)
    {
        if (particle.Resource == 6)
        {
            pass.Emit(new Ff7BattlePrimaryLeviathanDraw(6, particle.Age, particle.Position, 8192));
            return particle.Age == 7 ? null : particle with { Age = particle.Age + 1 };
        }
        int frame = particle.Age + 1;
        if (frame == 15)
        {
            return null;
        }
        Ff7BattleParticlePoint v = particle.Velocity;
        Ff7BattleBraverPoint p = particle.Position;
        Ff7BattleBraverPoint next = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z));
        int x = v.Y * 4096;
        int y = -v.X * particle.Sign * 4096;
        while (Math.Abs(x) > 16384 || Math.Abs(y) > 16384)
        {
            x /= 2;
            y /= 2;
        }
        (short nx, short ny, _) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(x, y, 0), out _);
        int wobble = Ff7BattleSearchScopeEffect.Sine(frame * 136);
        Ff7BattleBraverPoint point = new((short)(next.X + particle.Sign * (nx * wobble >> 14)), (short)(next.Y + (ny * wobble >> 14)), next.Z);
        int phase = frame * 500 & 4095;
        int sx = 2048 + Ff7BattleSearchScopeEffect.Sine(phase) / 16;
        int sy = 2048 + Ff7BattleSearchScopeEffect.Sine(phase + 1024) / 16;
        pass.Emit(new Ff7BattlePrimaryLeviathanDraw(7, frame, point, sx, sy, frame < 7 ? frame * 18 : 128));
        return particle with { Age = frame, Position = next };
    }

    private static Ff7BattlePrimaryLeviathanController AdvanceLeviathanBurst(Ff7BattlePrimaryLeviathanController controller, PrimaryPass pass)
    {
        bool initial = controller.Age == 60;
        int count = initial ? 300 : controller.Drops.Length;
        Span<Ff7BattleLeviathanDrop> drops = stackalloc Ff7BattleLeviathanDrop[count];
        int used = 0;
        for (int i = 0; i < count; i++)
        {
            Ff7BattleParticlePoint p;
            Ff7BattleParticlePoint v;
            if (initial)
            {
                Ff7BattleParticlePoint offset = LeviathanOffset(91 + i, 1500);
                p = new(offset.X, (short)(offset.Y - 2000), offset.Z);
                v = new((short)(offset.X >> 2), (short)(offset.Y >> 2), (short)(offset.Z >> 2));
            }
            else
            {
                p = controller.Drops[i].Position;
                v = controller.Drops[i].Velocity;
            }
            p = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z));
            if (p.Y < 0)
            {
                drops[used++] = new(p, new((short)(v.X - (v.X >> 3)), (short)(v.Y + 12), (short)(v.Z - (v.Z >> 3))));
            }
        }
        ImmutableArray<Ff7BattleLeviathanDrop> current = ImmutableArray.Create(drops[..used]);
        if (used > 0)
        {
            pass.Emit(new Ff7BattlePrimaryLeviathanDraw(7, controller.Space.Sign, new(0, 0, (short)controller.Space.TargetZ), 1536, 1792, 128, Drops: current));
        }
        return controller with { Drops = current };
    }
}
