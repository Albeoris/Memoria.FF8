using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryGrenadeBombController(ushort Targets, Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGrenadeBombLayer(int Resource, Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGrenadeBombParticle(int Resource, Ff7BattleBraverPoint Position, Ff7BattleParticlePoint Velocity, int Scale, int Frame, BattleRotationWords Spin = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBarretDraw(byte Attack, int Resource, Ff7BattleBraverPoint Position, int Scale, byte Weight = 255, int Frame = 0, BattleRotationWords Rotation = default, Ff7BattleSearchScopeBasis? Basis = null, int DepthOffset = 0, byte Green = 0) : Ff7BattlePrimaryDraw
{
    public Ff7BattleSearchScopeBasis RotatedAxes() => Ff7BattleEffectMatrix.RotateYxz(Rotation);
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleGrenadeBomb(Ff7BattlePrimaryState state, ushort targets, Vector3 center)
    {
        ValidateTargets(targets);
        Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(center);
        return Schedule(state, new Ff7BattlePrimaryGrenadeBombController(targets, point with { Y = (short)(point.Y - 10) }));
    }

    private static Ff7BattlePrimaryCallback? ExecuteGrenadeBomb(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryGrenadeBombController controller:
                if (age == 40)
                {
                    pass.Allocate(new Ff7BattlePrimaryIce3Flash { Owner = controller.Owner });
                    pass.PositionedSounds.Add(new(250, -1, 64, Point: controller.Position));
                    pass.Allocate(new Ff7BattlePrimaryGrenadeBombLayer(5, controller.Position) { Owner = controller.Owner });
                }
                if (age == 43)
                {
                    pass.Allocate(new Ff7BattlePrimaryGrenadeBombLayer(0, controller.Position) { Owner = controller.Owner });
                    pass.Allocate(new Ff7BattlePrimaryGrenadeBombLayer(2, controller.Position) { Owner = controller.Owner });
                    pass.Allocate(new Ff7BattlePrimaryGrenadeBombLayer(3, controller.Position) { Owner = controller.Owner });
                    pass.Allocate(new Ff7BattlePrimaryGrenadeBombLayer(4, controller.Position) { Owner = controller.Owner });
                }
                if (age == 65)
                {
                    pass.ContactMask(controller.Targets);
                    return null;
                }
                return controller with { Age = age + 1 };
            case Ff7BattlePrimaryGrenadeBombLayer layer:
                return AdvanceGrenadeBombLayer(layer, pass);
            case Ff7BattlePrimaryGrenadeBombParticle particle:
                return AdvanceGrenadeBombParticle(particle, pass);
            default:
                throw new InvalidDataException("FFVII Grenade Bomb has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceGrenadeBombLayer(Ff7BattlePrimaryGrenadeBombLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        if (layer.Resource is 3 or 4)
        {
            Func<int> random = pass.Context!.NextCrt;
            if (layer.Resource == 3)
            {
                for (int i = 0; i < 7; i++)
                {
                    BattleRotationWords direction = new(0, (short)(random() & 4095), (short)(random() % 1536 - 768));
                    Ff7BattleBraverPoint speed = Ff7BattleEffectMatrix.Transform(new(0, (short)(-500 - random() % 500), 0), Ff7BattleEffectMatrix.RotateXyz(direction));
                    BattleRotationWords spin = new((short)((random() & 255) - 128), (short)((random() & 255) - 128), (short)((random() & 255) - 128));
                    pass.Allocate(new Ff7BattlePrimaryGrenadeBombParticle(3, layer.Position, new(speed.X, speed.Y, speed.Z), 4096 + random() % 4096, random() % 3, spin) { Owner = layer.Owner });
                }
                return age == 5 ? null : layer with { Age = age + 1 };
            }

            for (int i = 0; i < 4; i++)
            {
                int angle = random() & 4095;
                Ff7BattleParticlePoint direction = new((short)(SilkSine(angle) * 18000 >> 12), 0, (short)(SilkCosine(angle) * 18000 >> 12));
                pass.Allocate(new Ff7BattlePrimaryGrenadeBombParticle(4, layer.Position, direction, 4096 + random() % 2048, age) { Owner = layer.Owner });
            }
            return age == 14 ? null : layer with { Age = age + 1 };
        }

        if (age == 20)
        {
            return null;
        }
        if (layer.Resource == 5)
        {
            pass.Emit(new Ff7BattlePrimaryBarretDraw(0x88, 5, layer.Position, age * 8192 / 10, GrenadeBombWeight(age * 4096 / 10)));
            return age == 9 ? null : layer with { Age = age + 1 };
        }
        int fade = Math.Max(0, age - 10);
        if (layer.Resource == 2)
        {
            pass.Emit(new Ff7BattlePrimaryBarretDraw(0x88, 2, layer.Position, age * 1024 / 20, GrenadeBombWeight(2048 + fade * 2048 / 10)));
        }
        else
        {
            int scale = age * 512 / 20;
            byte weight = GrenadeBombWeight(fade * 4096 / 10);
            BattleRotationWords rotation = new(0, (short)(-64 * age), 0);
            pass.Emit(new Ff7BattlePrimaryBarretDraw(0x88, 0, layer.Position, scale, weight, Rotation: rotation));
            pass.Emit(new Ff7BattlePrimaryBarretDraw(0x88, 1, layer.Position, scale, weight, Rotation: rotation));
            pass.Emit(new Ff7BattlePrimaryBarretDraw(0x88, 6, layer.Position, scale * 4, weight, Rotation: rotation));
        }
        return layer with { Age = age + 1 };
    }

    private static byte GrenadeBombWeight(int fade) => Ff7BattleElectromagEffect.Weight((short)fade, inverseFixedPoint: true);

    private static Ff7BattlePrimaryCallback? AdvanceGrenadeBombParticle(Ff7BattlePrimaryGrenadeBombParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        Ff7BattleBraverPoint position = particle.Position;
        Ff7BattleParticlePoint velocity = particle.Velocity;
        if (particle.Resource == 4)
        {
            // Smoke samples the growing shell radius, which stops changing when the shell retires.
            int radius = Math.Min(19, particle.Frame + age) * 512 / 20;
            Ff7BattleBraverPoint point = new((short)(position.X + (velocity.X * radius >> 12)), position.Y, (short)(position.Z + (velocity.Z * radius >> 12)));
            pass.Emit(new Ff7BattlePrimaryBarretDraw(0x88, 4, point, particle.Scale, Frame: age));
            return age == 7 ? null : particle with { Age = age + 1 };
        }
        if (age == 15)
        {
            return null;
        }
        byte weight = ExpandEffectBrightness(128 - Math.Max(0, age - 10) * 128 / 5);
        BattleRotationWords spin = particle.Spin;
        BattleRotationWords angle = new((short)((byte)(spin.X * age) << 4), (short)((byte)(spin.Y * age) << 4), (short)((byte)(spin.Z * age) << 4));
        pass.Emit(new Ff7BattlePrimaryBarretDraw(0x88, 3, position, particle.Scale, weight, particle.Frame, angle));
        return particle with
        {
            Age = age + 1,
            Position = new((short)(position.X + velocity.X), (short)(position.Y + velocity.Y), (short)(position.Z + velocity.Z)),
            Velocity = new((short)(velocity.X * 15 >> 4), (short)((velocity.Y * 15 >> 4) + 50), (short)(velocity.Z * 15 >> 4))
        };
    }
}
