namespace Memoria.FF7.Formats;

public enum Ff7BattleKjataPhase
{
    Shine,
    Shatter,
    Tint,
    Collapse,
    Fire,
    Flames,
    Sparks,
    Launch,
    Bounce,
    Trail
}

public readonly record struct Ff7BattleKjataEmber(Ff7BattleParticlePoint Position, byte Life);
public readonly record struct Ff7BattleKjataActor(int Slot, short Y, bool ShadowSuppressed);
public sealed record Ff7BattlePrimaryKjataBall(int Controller, Ff7BattleKjataPhase Phase, Ff7BattleParticlePoint Position = default, int X = 0, int Z = 0, int Speed = 0, int Height = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryKjataTrailDraw(Ff7BattleSummonSpace Space, Ff7BattleKjataEmber[] Embers) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryKjataGroundDraw(Ff7BattleSummonSpace Space, int Age) : Ff7BattlePrimaryDraw
{
    public int RingHeight(int ring)
    {
        int time = Age - 13 - ring;
        if ((uint)time >= 30)
        {
            return 0;
        }
        int phase = time * 4096 / 30;
        int magnitude = 1000 + (-1000 * phase >> 12);
        return (-(4096 + Ff7BattleSearchScopeEffect.Sine(5 * phase)) / 2 * magnitude) >> 12;
    }

    public int Height(int distance)
    {
        int ring = distance / 384;
        int blend = (distance % 384) * 4096 / 384;
        return (RingHeight(ring) * (4096 - blend) + RingHeight(ring + 1) * blend) >> 12;
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryKjata AdvanceKjataPhases(Ff7BattlePrimaryKjata main, PrimaryPass pass)
    {
        void Start(Ff7BattleKjataPhase phase) => pass.Allocate(new Ff7BattlePrimaryKjataBall(pass.Cursor, phase) { Owner = main.Owner });
        int age = main.Age;
        if (age == 95)
        {
            Start(Ff7BattleKjataPhase.Shine);
        }
        if (age == 100)
        {
            Start(Ff7BattleKjataPhase.Shatter);
        }
        if (age == 120)
        {
            Start(Ff7BattleKjataPhase.Tint);
            Start(Ff7BattleKjataPhase.Collapse);
        }
        if (age == 135)
        {
            Start(Ff7BattleKjataPhase.Fire);
            Start(Ff7BattleKjataPhase.Flames);
            Start(Ff7BattleKjataPhase.Sparks);
        }
        if (age == 165)
        {
            Start(Ff7BattleKjataPhase.Tint);
            Start(Ff7BattleKjataPhase.Launch);
            main = main with { Trail = new Ff7BattleKjataEmber[160] };
        }
        if (age == 166)
        {
            Start(Ff7BattleKjataPhase.Trail);
        }
        if (age > 165 && main.Trail is { } trail)
        {
            main = main with { Trail = (Ff7BattleKjataEmber[])trail.Clone() };
        }
        if (age is >= 215 and < 245)
        {
            int frame = age - 215;
            int scale = KjataBlastScale(frame);
            int fade = Math.Max(0, frame - 20) * 4096 / 10;
            var center = main.Space.World(0, 0, -5000);
            pass.Emit(new Ff7BattlePrimaryKjataDraw(0, center, scale, fade, Basis: KjataRotation(main.Space, frame * 64)));
            pass.Emit(new Ff7BattlePrimaryKjataDraw(0, center, scale, 2048 + fade / 2, Basis: KjataRotation(main.Space, -frame * 64)));
            pass.Emit(new Ff7BattlePrimaryKjataDraw(6, center, scale, fade, Basis: KjataRotation(main.Space, 0)));
            if (frame < 20)
            {
                int angle = pass.Context!.NextCrt() & 4095;
                pass.Allocate(new Ff7BattlePrimaryKjataParticle(5, KjataRadial(angle, 4380), frame, new(-256, (short)angle, 0), main.Space) { Owner = main.Owner });
            }
        }
        if (age is >= 260 and < 335)
        {
            main = KjataGround(main, pass);
        }
        return main;
    }

    private static Ff7BattleSearchScopeBasis KjataRotation(Ff7BattleSummonSpace space, int angle)
    {
        return Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(angle + space.Yaw), 0));
    }

    private static int KjataBlastScale(int frame) => SummonEase(frame * 4096 / 30, 0x2FF) * 5120 >> 12;

    private static Ff7BattleParticlePoint KjataRadial(int angle, int radius)
    {
        int x = Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12;
        int z = Ff7BattleSearchScopeEffect.Sine(angle + 1024) * radius >> 12;
        return new((short)x, 0, (short)z);
    }

    private static Ff7BattlePrimaryKjataBall? AdvanceKjataBall(Ff7BattlePrimaryKjataBall ball, PrimaryPass pass)
    {
        var main = (Ff7BattlePrimaryKjata)pass.Slots[ball.Controller]!;
        var space = main.Space;
        Func<int> random = pass.Context!.NextCrt;
        int age = ball.Age;
        switch (ball.Phase)
        {
            case Ff7BattleKjataPhase.Shine:
                if (age == 10)
                {
                    return null;
                }
                int scale = 2048 + ((Math.Min(5, age) * 4096 / 5 * 22528) >> 12);
                pass.Emit(new Ff7BattlePrimaryKjataDraw(3, space.World(0, -1000, 0), scale, Math.Max(0, age - 5) * 4096 / 5));
                break;
            case Ff7BattleKjataPhase.Shatter:
                if (age == 20)
                {
                    return null;
                }
                pass.Emit(KjataField(space, 100 + age, []));
                break;
            case Ff7BattleKjataPhase.Tint:
                if (main.Age < 165)
                {
                    KjataTint(pass, age, (0, 48, 128), (128, 0, 0));
                }
                else
                {
                    KjataTint(pass, age, (128, 0, 0), (0, 0, 0));
                }
                if (age == 5)
                {
                    return null;
                }
                break;
            case Ff7BattleKjataPhase.Collapse:
                if (age == 25)
                {
                    return null;
                }
                pass.Emit(KjataField(space, 120 + age, []));
                break;
            case Ff7BattleKjataPhase.Fire:
                if (age == 40)
                {
                    return null;
                }
                int fade = age < 10 ? 4096 - age * 4096 / 10 : Math.Max(0, age - 30) * 4096 / 10;
                pass.Emit(new Ff7BattlePrimaryKjataDraw(1, space.World(0, 0, 0), Math.Min(age, 10) * 4096 / 10 * 4608 >> 12, fade, Basis: KjataRotation(space, age * 80)));
                break;
            case Ff7BattleKjataPhase.Flames:
            case Ff7BattleKjataPhase.Sparks:
                if ((age & 1) == 0)
                {
                    bool fire = ball.Phase == Ff7BattleKjataPhase.Flames;
                    var point = KjataRadial(random() & 4095, fire ? random() % 500 + 1000 : random() % 1000 + 500);
                    if (!fire)
                    {
                        point = point with { Y = (short)(random() % 1000 - 1000) };
                    }
                    pass.Allocate(new Ff7BattlePrimaryKjataParticle(fire ? 2 : 3, space.World(point), fire ? 0 : random() % 3584 + 512, Space: space) { Owner = ball.Owner });
                }
                if (age == 29)
                {
                    return null;
                }
                break;
            case Ff7BattleKjataPhase.Launch:
                var direction = KjataRadial(random() & 4095, 4096);
                pass.Allocate(new Ff7BattlePrimaryKjataBall(ball.Controller, Ff7BattleKjataPhase.Bounce, X: direction.X, Z: direction.Z) { Owner = ball.Owner });
                if (age == 9)
                {
                    return null;
                }
                break;
            case Ff7BattleKjataPhase.Bounce:
                if (age == 36)
                {
                    return null;
                }
                ball = BounceKjata(ball, main, pass);
                break;
            case Ff7BattleKjataPhase.Trail:
                var trail = main.Trail!;
                int count = 0;
                foreach (var ember in trail)
                {
                    if (ember.Life != 0)
                    {
                        count++;
                    }
                }
                if (count == 0)
                {
                    pass.Slots[ball.Controller] = main with { Trail = null, Next = 0 };
                    return null;
                }
                var visible = new Ff7BattleKjataEmber[count];
                int index = 0;
                for (int i = 0; i < trail.Length; i++)
                {
                    var ember = trail[i];
                    if (ember.Life != 0)
                    {
                        visible[index++] = ember;
                        trail[i] = new(ember.Position with { Y = (short)(ember.Position.Y - 50) }, (byte)(ember.Life - 1));
                    }
                }
                pass.Emit(new Ff7BattlePrimaryKjataTrailDraw(space, visible));
                break;
            default:
                throw new InvalidDataException("Unknown Kjata phase.");
        }
        return ball with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryKjataBall BounceKjata(Ff7BattlePrimaryKjataBall ball, Ff7BattlePrimaryKjata main, PrimaryPass pass)
    {
        int frame = ball.Age % 12;
        var origin = ball.Position;
        if (frame == 0)
        {
            int number = ball.Age / 12;
            int x = -origin.X;
            int z = -5000 - origin.Z;
            int distanceSquared = x * x + z * z;
            float unit = distanceSquared == 0 ? 0 : 4096f / MathF.Sqrt(distanceSquared);
            int distance = (int)Math.Sqrt(distanceSquared) * (4 - number) / 2;
            int speed = (distance * (4096 / (3 - number)) / 10) >> 12;
            int Mix(int previous, int delta) => (previous * (2 - number) + (int)(delta * (double)unit) * number) >> 1;
            ball = ball with { X = Mix(ball.X, x), Z = Mix(ball.Z, z), Speed = speed, Height = pass.Context!.NextCrt() % 1000 + 2000 };
        }
        var position = frame < 10
            ? new Ff7BattleParticlePoint((short)(origin.X + (ball.X * ball.Speed >> 12)), (short)(-ball.Height * Ff7BattleSearchScopeEffect.Sine(frame * 4096 / 10 / 2) >> 12), (short)(origin.Z + (ball.Z * ball.Speed >> 12)))
            : origin with { Y = 0 };
        main.Trail![main.Next] = new(position, 16);
        pass.Slots[ball.Controller] = main with { Next = (main.Next + 1) % main.Trail.Length };
        pass.Emit(new Ff7BattlePrimaryKjataDraw(7, main.Space.World(position), 10240));
        return ball with { Position = position };
    }

    private static Ff7BattlePrimaryKjata KjataGround(Ff7BattlePrimaryKjata main, PrimaryPass pass)
    {
        var draw = new Ff7BattlePrimaryKjataGroundDraw(main.Space, main.Age - 260);
        pass.Emit(draw);
        Ff7BattlePrimaryContext context = pass.Context!;
        if (main.Actors is null)
        {
            int mask = (context.ModelMask ?? 0) & 0x3F0;
            var actors = new Ff7BattleKjataActor[System.Numerics.BitOperations.PopCount((uint)mask)];
            int index = 0;
            for (int slot = 4; slot <= 9; slot++)
            {
                if ((mask & (1 << slot)) != 0)
                {
                    actors[index++] = new(slot, (short)context.ActorRoot!(slot).Y, pass.ReadActorModel(slot).ShadowSuppressed);
                }
            }
            main = main with { Actors = actors };
        }
        var center = main.Space.World(0, 0, -5000);
        foreach (var actor in main.Actors)
        {
            var position = context.ActorRoot!(actor.Slot);
            int dx = (int)position.X - center.X;
            int dz = (int)position.Z - center.Z;
            int distance = (int)Math.Sqrt(dx * dx + dz * dz);
            short y = draw.Age == 74 ? actor.Y : (short)draw.Height(distance);
            bool suppressed = draw.Age == 74 ? actor.ShadowSuppressed : y != actor.Y || pass.ReadActorModel(actor.Slot).ShadowSuppressed;
            pass.WriteActorModel(new(actor.Slot, pass.ReadActorModel(actor.Slot) with { ShadowSuppressed = suppressed }, WorldY: y));
        }
        return main;
    }
}
