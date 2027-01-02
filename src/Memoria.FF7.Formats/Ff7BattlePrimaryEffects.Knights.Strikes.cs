using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleKnightWeapon(Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Tip, Ff7BattleBraverPoint? Tail);
public sealed partial record Ff7BattlePrimaryKnightsController
{
    public Ff7BattleKnightWeapon? EvenWeapon { get; init; }
    public Ff7BattleKnightWeapon? OddWeapon { get; init; }
}
public sealed record Ff7BattlePrimaryKnightParticle(int Resource, Ff7BattleSummonSpace Space, Ff7BattleBraverPoint Position, Ff7BattleParticlePoint Velocity = default, int Spin = 0, int Scale = 4096, int Duration = 10, int ScaleEase = 767, int FadeEase = 928, short Roll = 0, BattleRotationWords Rotation = default, BattleRotationWords Turn = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryKnightDraw(int Resource, int Frame, Ff7BattleBraverPoint Position, int Scale = 4096, int Fade = 0, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleBraverTrail? Blade = null, Ff7BattleBraverTrail? Previous = null, Ff7BattleParticlePoint? CameraScale = null, int DepthOffset = 0, int Radius = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryKnightsController TickKnightWeapons(Ff7BattlePrimaryKnightsController controller, PrimaryPass pass)
    {
        ReadOnlySpan<int> bones = [33, 47, 30, 43, 33, 43, 30, 47, 30, 47, 43, 33, 48];
        ReadOnlySpan<int> tips = [2000, 2554, 1476, 2129, 2709, 2007, 591, 2376, 1401, 2270, 1952, 1818, 6160];
        ReadOnlySpan<int> tails = [0, 2180, 1517, 0, 0, 0, 567, 2296, 1426, 2364, 0, 0, 0];
        int time = controller.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleSummonSpace space = controller.Space;
        Ff7BattleKnightWeapon? even = controller.EvenWeapon;
        Ff7BattleKnightWeapon? odd = controller.OddWeapon;
        for (int bank = 0; bank < bones.Length; bank++)
        {
            int age = time - Ff7BattleKnightMotion.Entries[bank];
            int duration = Ff7BattleKnightMotion.Durations[bank];
            if (age <= 0 || age > duration)
            {
                continue;
            }

            ref Ff7BattleKnightWeapon? weapon = ref ((bank & 1) == 0 ? ref even : ref odd);
            if (context.KnightPose!(bank, time) is not { } pose)
            {
                weapon = null;
                continue;
            }
            if (pose.Transparency != 0)
            {
                Ff7BattleBraverPoint origin = KnightLocal(space, pose.Position);
                for (int i = 0; i < 2; i++)
                {
                    short Offset(short value) => (short)(value + context.NextCrt() % 400 - 200);
                    Ff7BattleBraverPoint point = new(Offset(origin.X), Offset(origin.Y), Offset(origin.Z));
                    pass.Allocate(new Ff7BattlePrimaryKnightParticle(20, space, point, Spin: context.NextCrt()) { Owner = controller.Owner });
                }
            }

            int bone = bones[bank];
            int start = bank == 7 ? 5 : 0;
            if (age > start && age < duration - 1)
            {
                Ff7BattleBraverPoint Point(int z) => Ff7BattleBraverPoint.At(context.KnightPoint!(bank, time, bone, new(0, 0, z)));
                Ff7BattleKnightWeapon current = new(Point(0), Point(-tips[bank]), tails[bank] == 0 ? null : Point(tails[bank]));
                if (weapon is { } previous && age > start + 1)
                {
                    Trail(previous.Tip, current.Tip, tips[bank]);
                    if (current.Tail is not null)
                    {
                        Trail(previous.Tail!, current.Tail, tails[bank]);
                    }

                    void Trail(Ff7BattleBraverPoint from, Ff7BattleBraverPoint to, int length)
                    {
                        pass.Emit(new Ff7BattlePrimaryKnightDraw(19, age, current.Origin, length * pose.Scale >> 12, Blade: new(current.Origin, to), Previous: new(previous.Origin, from)));
                    }
                }
                weapon = current;
            }
            else
            {
                weapon = null;
            }

            if (time == Ff7BattleKnightMotion.Strikes[bank] && bank is not (2 or 6 or 8))
            {
                Ff7BattleBraverPoint source = KnightLocal(space, context.KnightPoint!(bank, time, bone, Vector3.Zero));
                StartKnightStrike(controller, pass, bank, source);
            }
        }
        if (even == controller.EvenWeapon && odd == controller.OddWeapon)
        {
            return controller;
        }
        return controller with { EvenWeapon = even, OddWeapon = odd };
    }

    private static Ff7BattleBraverPoint KnightLocal(Ff7BattleSummonSpace space, Vector3 point) => new((short)(point.X * space.Sign), (short)point.Y, (short)((point.Z - space.TargetZ) * space.Sign));

    private static void StartKnightStrike(Ff7BattlePrimaryKnightsController controller, PrimaryPass pass, int bank, Ff7BattleBraverPoint source)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleSummonSpace space = controller.Space;
        if (bank == 10)
        {
            pass.Allocate(new Ff7BattlePrimaryKnightParticle(10, space, new(0, -500, 0), Spin: 4096, Scale: 8192) { Owner = controller.Owner });
        }
        for (int slot = 0; slot < 10; slot++)
        {
            if ((controller.Targets & 1 << slot) == 0)
            {
                continue;
            }
            Ff7BattleBraverPoint target = KnightLocal(space, context.JointPoint!(slot, 0));
            Ff7BattleBraverPoint direction = Ff7BattleSearchScopeEffect.Normalize(target.Position - source.Position);
            Ff7BattleBraverPoint step = new((short)(direction.X >> 4), (short)(direction.Y >> 4), (short)(direction.Z >> 4));
            for (int i = 0; i < 3; i++)
            {
                short Angle() => (short)((context.NextCrt() & 511) - 256);
                Ff7BattleBraverPoint delta = Ff7BattleKnightMotion.Transform(new(Angle(), Angle(), Angle()), step);
                pass.Allocate(new Ff7BattlePrimaryKnightParticle(17, space, target, new(delta.X, delta.Y, delta.Z)) { Owner = controller.Owner });
            }
            switch (bank + 1)
            {
                case 1 or 2:
                    Mesh(4, duration: bank == 0 ? 10 : 20, ease: 672, spin: 8192);
                    break;
                case 4 or 13:
                    Mesh(10, 1024, 12, 672, scale: bank == 3 ? 4096 : 8192);
                    break;
                case 5:
                    Mesh(5, 512, ease: 672, spin: 8192);
                    break;
                case 6:
                    Mesh(10, 512);
                    Mesh(10, 1536);
                    break;
                case 8:
                    Mesh(4, ease: 0, spin: 8192);
                    break;
                case 10:
                    Mesh(5, fade: 416);
                    break;
                case 11:
                    Mesh(5, 0, spin: 4096, fade: 0);
                    Mesh(5, 1024, spin: 4096, fade: 0);
                    break;
                case 12:
                    Mesh(5, 512, spin: 4096);
                    Mesh(5, 1536, spin: 4096);
                    break;
            }

            void Mesh(int resource, short roll = 0, int duration = 10, int ease = 767, int spin = 0, int scale = 4096, int fade = 928)
            {
                pass.Allocate(new Ff7BattlePrimaryKnightParticle(resource, space, target, Spin: spin, Scale: scale, Duration: duration, ScaleEase: ease, FadeEase: fade, Roll: roll) { Owner = controller.Owner });
            }
        }
        if (bank != 12)
        {
            pass.Allocate(new Ff7BattlePrimaryGoblinPunchFlash(7) { Owner = controller.Owner });
        }
    }

    private static Ff7BattlePrimaryCallback? ExecuteKnightParticle(Ff7BattlePrimaryKnightParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        Ff7BattleBraverPoint point = particle.Position;
        Ff7BattleBraverPoint position = particle.Space.World(point);
        switch (particle.Resource)
        {
            case 1 or 3 or 9 or 16:
                return ExecuteKnightSpell(particle, pass);
            case 20:
                int radius = 100 * Ff7BattleSearchScopeEffect.Sine(age * 512) >> 12;
                pass.Emit(new Ff7BattlePrimaryKnightDraw(20, age, position, radius, particle.Spin));
                return age == 7 ? null : particle with { Age = age + 1, Spin = (short)(particle.Spin + (pass.Context!.NextCrt() & 1023) + 512) };
            case 17:
                pass.Emit(new Ff7BattlePrimaryKnightDraw(17, age, position, 24576));
                Ff7BattleParticlePoint v = particle.Velocity;
                return age == 7 ? null : particle with
                {
                    Age = age + 1,
                    Position = new((short)(point.X + v.X), (short)(point.Y + v.Y), (short)(point.Z + v.Z)),
                    Velocity = new((short)(v.X * 3840 >> 12), (short)(v.Y * 3840 >> 12), (short)(v.Z * 3840 >> 12))
                };
            default:
                int phase = age * 4096 / particle.Duration;
                int scale = particle.Scale * SummonEase(phase, particle.ScaleEase) >> 12;
                int fade = SummonEase(phase, particle.FadeEase);
                short yaw = (short)(particle.Spin * SummonEase(phase, 767) >> 12);
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, yaw, 0));
                if (particle.Roll != 0)
                {
                    basis = Ff7BattleEffectMatrix.Compose(basis, Ff7BattleEffectMatrix.RotateYxz(new(0, 0, particle.Roll)));
                }
                pass.Emit(new Ff7BattlePrimaryKnightDraw(particle.Resource, age, position, scale, fade, particle.Space.World(basis)));
                return age + 1 == particle.Duration ? null : particle with { Age = age + 1 };
        }
    }
}
