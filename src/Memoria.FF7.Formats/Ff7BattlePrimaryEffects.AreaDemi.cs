using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleAreaDemiLayer
{
    Inward,
    Ring,
    Burst,
    Core,
    Lightning,
    Sphere,
    Wave
}

public enum Ff7BattleAreaDemiPhase
{
    Completion,
    Strike,
    Swarm,
    Waves
}

public sealed record Ff7BattlePrimaryAreaDemiController(Ff7BattleAreaDemiPhase Phase, ushort Targets, Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAreaDemiParticle(Ff7BattleAreaDemiLayer Layer, Ff7BattleBraverPoint Position, short X = 0, short Y = 0, short Z = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAreaDemiDraw(Ff7BattleAreaDemiLayer Layer, Ff7BattleBraverPoint Position, int Frame, int Scale, int Radius, int Fade, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw
{
    public Ff7BattleSearchScopeBasis CameraBasis(int x, int y, int z)
    {
        Ff7BattleBraverPoint forward = Unit((short)x, (short)y, (short)z);
        Ff7BattleBraverPoint right = Unit(forward.Z, 0, -forward.X);
        Ff7BattleBraverPoint up = Unit(forward.Y * right.Z / 4096, (forward.Z * right.X - forward.X * right.Z) / 4096, -forward.Y * right.X / 4096);
        Ff7BattleSearchScopeBasis camera = Ff7BattleEffectMatrix.Scale(new(right, up, forward), 2500, 2500, 16384);
        Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateXyz(new(1024, (short)(Frame * 24), 0));
        return Ff7BattleEffectMatrix.Compose(spin, camera);

        static Ff7BattleBraverPoint Unit(int x, int y, int z)
        {
            float length = MathF.Sqrt((float)((double)x * x + (double)y * y + (double)z * z));
            float scale = length == 0 ? 0 : 4096f / length;
            return new((short)((double)x * scale), (short)((double)y * scale), (short)((double)z * scale));
        }
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleAreaDemi(Ff7BattlePrimaryState state, ushort targets, Func<ushort, Vector3> center, int owner = 0)
    {
        ValidateTargets(targets);
        Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(center(targets) - new Vector3(0, 1000, 0));
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryAreaDemiController(Ff7BattleAreaDemiPhase.Completion, targets, position) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryAreaDemiController(Ff7BattleAreaDemiPhase.Strike, targets, position) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteAreaDemi(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryAreaDemiParticle particle)
        {
            return AdvanceAreaDemiParticle(particle, pass);
        }

        Ff7BattlePrimaryAreaDemiController controller = (Ff7BattlePrimaryAreaDemiController)callback;
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattleBraverPoint origin = controller.Position;
        switch (controller.Phase)
        {
            case Ff7BattleAreaDemiPhase.Completion:
                if (pass.Slots.Count(slot => slot is not null) > 1)
                {
                    return controller;
                }
                pass.FadeTo(0, 4);
                return null;
            case Ff7BattleAreaDemiPhase.Strike:
                switch (age)
                {
                    case 0:
                        pass.FadeTo(2048, 4);
                        pass.StageRed = 128;
                        pass.StageGreen = 128;
                        pass.StageBlue = 128;
                        break;
                    case 4:
                        pass.Allocate(controller with { Phase = Ff7BattleAreaDemiPhase.Swarm, Age = 0 });
                        pass.Allocate(new Ff7BattlePrimaryAreaDemiParticle(Ff7BattleAreaDemiLayer.Sphere, origin) { Owner = owner });
                        break;
                    case 10:
                        pass.Allocate(new Ff7BattlePrimaryAreaDemiParticle(Ff7BattleAreaDemiLayer.Core, origin) { Owner = owner });
                        break;
                    case 54:
                        pass.Allocate(controller with { Phase = Ff7BattleAreaDemiPhase.Waves, Age = 0 });
                        break;
                    case 69:
                        pass.ContactMask(controller.Targets);
                        return null;
                }
                break;
            case Ff7BattleAreaDemiPhase.Swarm:
                if (age < 15)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        Func<int> random = pass.Context!.NextCrt;
                        short distance = (short)(random() % 3000 + 3000);
                        BattleRotationWords rotation = new(0, (short)(random() & 4095), (short)(random() % 2560 - 256));
                        Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(distance, 0, 0), Ff7BattleEffectMatrix.RotateYxz(rotation));
                        pass.Allocate(new Ff7BattlePrimaryAreaDemiParticle(Ff7BattleAreaDemiLayer.Inward, Ff7BattleEffectMatrix.Add(origin, offset), (short)(-offset.X / 10), (short)(-offset.Y / 10), (short)(-offset.Z / 10)) { Owner = owner });
                    }
                }
                if (age == 25)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        pass.Allocate(new Ff7BattlePrimaryAreaDemiParticle(Ff7BattleAreaDemiLayer.Ring, origin, (short)(512 * i / 3), 0, (short)(2048 * i / 3)) { Owner = owner });
                    }
                    return null;
                }
                break;
            case Ff7BattleAreaDemiPhase.Waves:
                if (age % 4 == 0)
                {
                    Func<int> random = pass.Context!.NextCrt;
                    pass.Allocate(new Ff7BattlePrimaryAreaDemiParticle(Ff7BattleAreaDemiLayer.Wave, origin, (short)((random() & 1023) - 512), 0, (short)((random() & 1023) - 512)) { Owner = owner });
                }
                if (age == 15)
                {
                    return null;
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII area Demi3 phase.");
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceAreaDemiParticle(Ff7BattlePrimaryAreaDemiParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        Ff7BattleBraverPoint position = particle.Position;
        switch (particle.Layer)
        {
            case Ff7BattleAreaDemiLayer.Sphere:
                if (age >= 65)
                {
                    return null;
                }
                int scale = age > 50 ? 12288 - (age - 50) * 12288 / 15 : Math.Min(15, age) * 12288 / 15;
                int radius = -(-500 * scale >> 12);
                pass.Emit(new Ff7BattlePrimaryAreaDemiDraw(Ff7BattleAreaDemiLayer.Lightning, position, age, scale * 3328 / 4096, radius, 0));
                pass.Emit(new Ff7BattlePrimaryAreaDemiDraw(Ff7BattleAreaDemiLayer.Sphere, position, age, scale, radius, 0));
                break;
            case Ff7BattleAreaDemiLayer.Core:
                if (age >= 55)
                {
                    return null;
                }
                int fade = age < 15 ? 4096 - age * 4096 / 15 : Math.Max(0, age - 45) * 4096 / 10;
                pass.Emit(new Ff7BattlePrimaryAreaDemiDraw(particle.Layer, position, age, 4096, 0, fade));
                break;
            case Ff7BattleAreaDemiLayer.Inward:
            case Ff7BattleAreaDemiLayer.Burst:
                bool inward = particle.Layer == Ff7BattleAreaDemiLayer.Inward;
                if (age >= (inward ? 10 : 15))
                {
                    return null;
                }
                int shade = inward ? Math.Min(128, age * 128 / 5) : 128 - Math.Max(0, age - 10) * 128 / 5;
                position = new((short)(position.X + particle.X), (short)(position.Y + particle.Y), (short)(position.Z + particle.Z));
                pass.Emit(new Ff7BattlePrimaryAreaDemiDraw(particle.Layer, position, age, 2304, 14, (128 - shade) * 32));
                break;
            case Ff7BattleAreaDemiLayer.Ring:
                BattleRotationWords rotation = new((short)(particle.X + 8 * age), (short)(particle.Y + 128 * age), (short)(particle.Z + 32 * age));
                Ff7BattleSearchScopeBasis ring = Ff7BattleEffectMatrix.RotateYxz(rotation);
                for (int i = 0; i < 12; i++)
                {
                    int angle = i * 4096 / 12;
                    int distance = Math.Min(5, age) * 200;
                    Ff7BattleBraverPoint local = new((short)(SilkSine(angle) * distance >> 12), 0, (short)(SilkCosine(angle) * distance >> 12));
                    Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(local, ring);
                    Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Add(position, offset);
                    if (age < 25)
                    {
                        // The concurrent sphere is at full scale during the complete orbit.
                        pass.Emit(new Ff7BattlePrimaryAreaDemiDraw(particle.Layer, point, age, 2304, 1514, 0));
                    }
                    else
                    {
                        int speed = pass.Context!.NextCrt() % 1792 + 1280;
                        pass.Allocate(new Ff7BattlePrimaryAreaDemiParticle(Ff7BattleAreaDemiLayer.Burst, point, (short)(offset.X * speed >> 12), (short)(offset.Y * speed >> 12), (short)(offset.Z * speed >> 12)) { Owner = particle.Owner });
                    }
                }
                if (age == 25)
                {
                    return null;
                }
                break;
            case Ff7BattleAreaDemiLayer.Wave:
                if (age >= 16)
                {
                    return null;
                }
                int size = age * 1536;
                Ff7BattleSearchScopeBasis wave = Ff7BattleEffectMatrix.RotateYxz(new(particle.X, particle.Y, particle.Z));
                pass.Emit(new Ff7BattlePrimaryAreaDemiDraw(particle.Layer, position, age, size, 0, Math.Max(0, age - 1) * 4096 / 15, Ff7BattleEffectMatrix.Scale(wave, size, size, size)));
                break;
            default:
                throw new InvalidDataException("Unknown FFVII area Demi3 particle.");
        }
        return particle with { Age = age + 1, Position = position };
    }
}
