using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryCidDragonController(int Source, int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint End, int Arrival = 300) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCidDragonFlight(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Step, int Duration, ImmutableArray<Ff7BattleParticlePoint> Trail) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCidDragonAura(Ff7BattleParticlePoint Origin, int Resource, ImmutableArray<byte> Rays) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCidDragonSprite(int Resource, Ff7BattleParticlePoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCidDragonLightDraw(Ff7BattleParticlePoint Position, int Scale) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryCidDragonSpriteDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, byte Brightness) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryCidDragonBodyDraw(ImmutableArray<Ff7BattleParticlePoint> Trail, int Tongue, byte Weight) : Ff7BattlePrimaryDraw
{
    public Matrix4x4 Transform(int segment)
    {
        Ff7BattleParticlePoint p = Trail[segment];
        Ff7BattleParticlePoint q = Trail[segment + 1];
        var basis = Ff7BattleSearchScopeEffect.AimFromDirection(new((short)(q.X - p.X), (short)(q.Y - p.Y), (short)(q.Z - p.Z)));
        Matrix4x4 transform = Ff7BattleEffectMatrix.ScaledYxzMatrix(default, segment < 2 ? 10240 : 12288, basis: basis);
        transform.Translation = new(p.X, p.Y, p.Z);
        return transform;
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleCidDragon(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.CidDragon, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeCidDragonTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Vector3 origin = context.JointPoint?.Invoke(group.Source, 0) ?? throw new InvalidOperationException("FFVII Dragon requires the source joint.");
        Vector3 end = context.ActorRoot?.Invoke(target) ?? throw new InvalidOperationException("FFVII Dragon requires the target root.");
        pass.Allocate(new Ff7BattlePrimaryCidDragonController(group.Source, target, Ff7BattleBraverPoint.At(origin), Ff7BattleBraverPoint.At(end)) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteCidDragon(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryCidDragonController controller:
                return AdvanceCidDragonController(controller, pass);
            case Ff7BattlePrimaryCidDragonFlight flight:
                return AdvanceCidDragonFlight(flight, pass);
            case Ff7BattlePrimaryCidDragonAura aura:
                return AdvanceCidDragonAura(aura, pass);
            case Ff7BattlePrimaryCidDragonSprite sprite:
                pass.Emit(new Ff7BattlePrimaryCidDragonSpriteDraw(sprite.Resource, sprite.Position, age, 128));
                Ff7BattleParticlePoint next = sprite.Resource == 25 ? sprite.Position with { Y = (short)(sprite.Position.Y - 100) } : sprite.Position;
                return age == 7 ? null : sprite with { Position = next, Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Dragon callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceCidDragonController(Ff7BattlePrimaryCidDragonController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int arrival = controller.Arrival;
        Ff7BattlePrimaryContext context = pass.Context!;
        if (age == 10)
        {
            int angle = Ff7BattleEffectMatrix.ProjectileYaw(controller.Origin, controller.End);
            Ff7BattleParticlePoint offset = CidParticleStep(angle, 4800);
            Ff7BattleParticlePoint start = new((short)(controller.Origin.X - offset.X), -1200, (short)(controller.Origin.Z - offset.Z));
            int dx = (short)(controller.End.X - start.X);
            int dz = (short)(controller.End.Z - start.Z);
            int duration = (short)Math.Sqrt(dx * dx + dz * dz) / 200;
            var trail = ImmutableArray.CreateBuilder<Ff7BattleParticlePoint>(15);
            for (int i = 0; i < trail.Capacity; i++)
            {
                trail.Add(start);
            }
            pass.Allocate(new Ff7BattlePrimaryCidDragonFlight(start, CidParticleStep(angle, 200), duration, trail.MoveToImmutable()) { Owner = controller.Owner });
            arrival = age + duration;
        }
        if (age == 34)
        {
            pass.PositionedSounds.Add(new(105, -1, 64, Point: controller.Origin, Routing: Ff7BattleSoundRouting.PreloadedChannel));
        }
        if (age == arrival)
        {
            var rays = ImmutableArray.CreateBuilder<byte>(32);
            for (int i = 0; i < rays.Capacity; i++)
            {
                rays.Add((byte)(((context.NextCrt() & 1) << 2) | (context.NextCrt() & 3)));
            }
            pass.Allocate(new Ff7BattlePrimaryCidDragonAura(new(controller.End.X, controller.End.Y, controller.End.Z), 20, rays.MoveToImmutable()) { Owner = controller.Owner });
            pass.StageRed = 16;
            pass.StageGreen = 16;
            pass.StageBlue = 16;
            pass.FadeTo(4096, 10);
            pass.PositionedSounds.Add(new(577, -1, 64, 2, Point: controller.End, Routing: Ff7BattleSoundRouting.PreloadedChannel));
        }
        if (age == arrival + 20)
        {
            pass.Contact(controller.Target);
        }
        if (age == arrival + 40 || age == arrival + 60)
        {
            bool second = age == arrival + 60;
            Vector3 p = context.JointPoint!(controller.Source, 0);
            pass.Allocate(new Ff7BattlePrimaryCidDragonAura(new((short)p.X, (short)p.Y, (short)p.Z), second ? 24 : 23, []) { Owner = controller.Owner });
            pass.PositionedSounds.Add(new((ushort)(second ? 8 : 31), -1, 64, Point: controller.Origin, Routing: Ff7BattleSoundRouting.PreloadedChannel));
        }
        if (age == arrival + 89)
        {
            pass.FadeTo(0, 10);
            pass.ReleaseSound(105, 15);
            pass.ReleaseSound(577, 15);
            pass.ReleaseSound(31, 15);
            pass.ReleaseSound(8, 15);
            return null;
        }
        return controller with { Arrival = arrival, Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceCidDragonFlight(Ff7BattlePrimaryCidDragonFlight flight, PrimaryPass pass)
    {
        int age = flight.Age;
        int elapsed = age - flight.Duration;
        if (flight.Trail.Length != 15)
        {
            throw new InvalidDataException("FFVII Dragon lost its body trail.");
        }
        if (age >= 15)
        {
            int strength = Math.Clamp(age - 24, 0, 16) - Math.Max(0, elapsed - 51);
            byte weight = Ff7BattleStageFade.Alpha((short)(4096 - strength * 256));
            pass.Emit(new Ff7BattlePrimaryCidDragonBodyDraw(flight.Trail, 17 + age % 3, weight));
        }
        Ff7BattleParticlePoint position = flight.Position;
        if (elapsed < 0)
        {
            int lift = Ff7BattleSearchScopeEffect.Sine(age * 400) * 120 >> 12;
            position = AddCidParticleStep(position, flight.Step with { Y = (short)lift });
        }
        else
        {
            int lift = (Ff7BattleSearchScopeEffect.Sine(age * 512) * 50 >> 12) - 100;
            position = position with { Y = (short)(position.Y + lift) };
        }
        if (elapsed > 5)
        {
            Func<int> random = pass.Context!.NextCrt;
            Ff7BattleParticlePoint center = flight.Trail[random() % 14];
            Ff7BattleParticlePoint offset = new((short)(random() % 1000 - 500), (short)(random() % 1000 - 500), (short)(random() % 1000 - 500));
            pass.Allocate(new Ff7BattlePrimaryCidDragonSprite(25, AddCidParticleStep(center, offset)) { Owner = flight.Owner });
        }
        if (elapsed == 66)
        {
            return null;
        }
        int radius = Math.Clamp(elapsed + 1, 0, 10) * 80;
        var trail = ImmutableArray.CreateBuilder<Ff7BattleParticlePoint>(15);
        trail.Add(AddCidParticleStep(position, CidParticleStep(age * 256, radius)));
        trail.AddRange(flight.Trail.AsSpan(0, 14));
        return flight with { Age = age + 1, Position = position, Trail = trail.MoveToImmutable() };
    }

    private static Ff7BattlePrimaryCallback? AdvanceCidDragonAura(Ff7BattlePrimaryCidDragonAura aura, PrimaryPass pass)
    {
        int age = aura.Age;
        if (aura.Resource == 20)
        {
            int level = (Math.Min(age, 16) - Math.Max(0, age - 45)) * 8;
            pass.Emit(new Ff7BattlePrimaryCidDragonLightDraw(aura.Origin, level * 80));
            for (int i = 0; i < aura.Rays.Length; i++)
            {
                int ray = aura.Rays[i];
                var position = AddCidParticleStep(aura.Origin with { Y = 0 }, CidParticleStep(i * 128, level * 8));
                pass.Emit(new Ff7BattlePrimaryCidDragonSpriteDraw(21 + (ray >> 2), position, (ray + age) & 3, (byte)level));
            }
            return age == 59 ? null : aura with { Age = age + 1 };
        }
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < 2; i++)
        {
            int angle = random() & 4095;
            var position = AddCidParticleStep(aura.Origin, CidParticleStep(angle, 400, age * 30 + random() % 600 - 800));
            pass.Allocate(new Ff7BattlePrimaryCidDragonSprite(aura.Resource, position) { Owner = aura.Owner });
        }
        return age == 29 ? null : aura with { Age = age + 1 };
    }
}
