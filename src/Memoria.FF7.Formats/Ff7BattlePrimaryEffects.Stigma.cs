using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleStigmaPart
{
    Beam,
    Pulse,
    Light,
    Rays,
    Spark,
    Arc,
    Plasma,
    Vortex,
    Smoke,
    SmokeTail,
    Flash,
    Emitter
}

public sealed record Ff7BattlePrimaryStigmaController(ushort Targets, Ff7BattleBraverPoint Origin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStigmaCamera : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStigmaShake : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStigmaParticle(Ff7BattleStigmaPart Part, Ff7BattleBraverPoint Point, Ff7BattleBraverPoint? Velocity = null, int Scale = 0, int Radius = 0, short Angle = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStigmaModel(Ff7BattleStigmaPart Part, Ff7BattleBraverPoint Point, int Start = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStigmaSpriteDraw(Ff7BattleStigmaPart Part, Ff7BattleBraverPoint Position, int Frame, int Scale, short Angle = 0) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryStigmaModelDraw(Ff7BattleStigmaPart Part, Ff7BattleBraverPoint Position, int Scale, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleStigma(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattlePrimaryContext context, int owner = 0)
    {
        ValidateTargets(targets);
        Vector3 joint = context.JointPoint?.Invoke(source, 15) ?? throw new InvalidOperationException("FFVII Stigma requires the source joint.");
        PrimaryPass pass = new(state, context);
        pass.Allocate(new Ff7BattlePrimaryStigmaController(targets, Ff7BattleBraverPoint.At(joint)) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryStigmaCamera { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryStigmaShake { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteStigma(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryStigmaController controller:
                return AdvanceStigma(controller, pass);
            case Ff7BattlePrimaryStigmaCamera camera:
                return age == 209 ? null : camera with { Age = age + 1 };
            case Ff7BattlePrimaryStigmaShake shake:
                return age == 69 ? null : shake with { Age = age + 1 };
            case Ff7BattlePrimaryStigmaParticle particle:
                return AdvanceStigmaParticle(particle, pass);
            case Ff7BattlePrimaryStigmaModel model:
                return AdvanceStigmaModel(model, pass);
            default:
                throw new InvalidDataException("FFVII Stigma has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceStigma(Ff7BattlePrimaryStigmaController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattleBraverPoint origin = controller.Origin;
        Func<int> random = pass.Context!.NextCrt;
        switch (age)
        {
            case 0:
                pass.Allocate(new Ff7BattlePrimaryStigmaModel(Ff7BattleStigmaPart.Light, origin) { Owner = owner });
                pass.PositionedSounds.Add(new(317, -1, 64));
                break;
            case 70:
                pass.Allocate(new Ff7BattlePrimaryStigmaParticle(Ff7BattleStigmaPart.Flash, origin) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimaryStigmaModel(Ff7BattleStigmaPart.Rays, origin) { Owner = owner });
                pass.PositionedSounds.Add(new(386, -1, 64));
                pass.PositionedSounds.Add(new(577, -1, 64, 2));
                break;
            case 110:
                pass.Allocate(new Ff7BattlePrimaryStigmaModel(Ff7BattleStigmaPart.Beam, origin) { Owner = owner });
                break;
            case 130:
                pass.PositionedSounds.Add(new(318, -1, 64, 3));
                break;
            case 199:
                pass.PositionedSounds.Add(new(0, -1, 64));
                return null;
        }
        if (age < 70)
        {
            int count = age < 40 ? 1 : 2;
            for (int i = 0; i < count; i++)
            {
                short angle = (short)(random() % 2048 - 1024);
                int radius = age < 40 ? random() % 1000 + 500 : random() % 3000 + 1000;
                pass.Allocate(new Ff7BattlePrimaryStigmaParticle(Ff7BattleStigmaPart.Vortex, origin with { Y = -400 }, Scale: age < 40 ? 0x3000 : 0x4000, Radius: radius, Angle: angle) { Owner = owner });
            }
        }
        if (age is >= 130 and < 190)
        {
            if (age % 10 == 0)
            {
                pass.Allocate(new Ff7BattlePrimaryStigmaModel(Ff7BattleStigmaPart.Pulse, origin, age) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimaryStigmaModel(Ff7BattleStigmaPart.Pulse, origin with { Z = (short)(origin.Z - 6995) }, age) { Owner = owner });
            }
            if ((random() & 1) == 0)
            {
                Ff7BattleBraverPoint point = new(1000, (short)(origin.Y + random() % 1000 - 500), (short)(random() % 4000 - 2000));
                pass.Allocate(new Ff7BattlePrimaryStigmaParticle(Ff7BattleStigmaPart.Arc, point, Scale: 0x3000, Angle: (short)(random() % 1024 - 1536)) { Owner = owner });
            }
            for (int i = 0; i < 3; i++)
            {
                short x = (short)(random() % 600 + 1600);
                short z = (short)(random() % 4000 - 1000);
                short y = (short)(-random() % 400);
                pass.Allocate(new Ff7BattlePrimaryStigmaParticle(Ff7BattleStigmaPart.Smoke, new(x, y, z), new(0, -200, (short)(random() % 100 + 400))) { Owner = owner });
            }
        }
        if (age == 180)
        {
            pass.ContactMask(controller.Targets);
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceStigmaModel(Ff7BattlePrimaryStigmaModel model, PrimaryPass pass)
    {
        int age = model.Age;
        int owner = model.Owner;
        Ff7BattleBraverPoint point = model.Point;
        int duration;
        switch (model.Part)
        {
            case Ff7BattleStigmaPart.Light:
                int scale = Math.Min(age, 70) * 80 - Math.Max(0, age - 70) * 40;
                pass.Emit(new Ff7BattlePrimaryStigmaModelDraw(model.Part, point, scale));
                if (age < 60)
                {
                    SpawnStigmaSparks(point, scale, owner, pass);
                }
                duration = 110;
                break;
            case Ff7BattleStigmaPart.Rays:
                short angle = (short)(age << 8);
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(angle, angle, 0));
                pass.Emit(new Ff7BattlePrimaryStigmaModelDraw(model.Part, point, 0x6000, Ff7BattleEffectMatrix.Scale(basis, 0x6000, 0x6000, 0x6000)));
                duration = 60;
                break;
            case Ff7BattleStigmaPart.Beam:
            case Ff7BattleStigmaPart.Pulse:
                bool beam = model.Part == Ff7BattleStigmaPart.Beam;
                int width = beam ? 0x1800 : 0x3000 - Math.Max(model.Start + age - 169, 0) * 600;
                int length = beam ? age * 1600 : 0x5000;
                Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new(1024, 2048, 0));
                pass.Emit(new Ff7BattlePrimaryStigmaModelDraw(model.Part, point, width, Ff7BattleEffectMatrix.Scale(rotation, width, length, width)));
                if (beam && age < 15)
                {
                    pass.Allocate(new Ff7BattlePrimaryStigmaParticle(Ff7BattleStigmaPart.Emitter, new(2000, 0, (short)(point.Z + age * 800))) { Owner = owner });
                }
                if (!beam)
                {
                    point = point with { Z = (short)(point.Z + 698) };
                }
                duration = beam ? 20 : 10;
                break;
            default:
                throw new InvalidDataException("FFVII Stigma has an unknown model.");
        }
        return age + 1 == duration ? null : model with { Age = age + 1, Point = point };
    }

    private static void SpawnStigmaSparks(Ff7BattleBraverPoint point, int scale, int owner, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < 2; i++)
        {
            BattleRotationWords rotation = new((short)(random() % 1600 - 800), (short)(random() % 1600 - 800), 0);
            Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.Transform(new(0, 0, -300), Ff7BattleEffectMatrix.RotateZyx(rotation));
            Ff7BattleBraverPoint start = new((short)(point.X - 10 * velocity.X), (short)(point.Y - 10 * velocity.Y), (short)(point.Z - 10 * velocity.Z));
            pass.Allocate(new Ff7BattlePrimaryStigmaParticle(Ff7BattleStigmaPart.Spark, start, velocity, 4096) { Owner = owner });
        }
        if (random() % 4 == 0)
        {
            int angle = random() % 4096;
            int radius = scale / 5 + 200;
            Ff7BattleBraverPoint start = new((short)(point.X + (WaveCosine(angle) * radius >> 12)), (short)(point.Y + (Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12)), point.Z);
            pass.Allocate(new Ff7BattlePrimaryStigmaParticle(Ff7BattleStigmaPart.Arc, start, Scale: 0x3000, Angle: (short)(random() % 800 + 1648)) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryStigmaParticle(Ff7BattleStigmaPart.Plasma, start, Scale: 8192) { Owner = owner });
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceStigmaParticle(Ff7BattlePrimaryStigmaParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        Ff7BattleBraverPoint point = particle.Point;
        Ff7BattleStigmaPart part = particle.Part;
        switch (part)
        {
            case Ff7BattleStigmaPart.Flash:
                pass.Emit(new Ff7BattlePrimaryStigmaSpriteDraw(part, point, age, 0));
                return age == 59 ? null : particle with { Age = age + 1 };
            case Ff7BattleStigmaPart.Spark:
                pass.Emit(new Ff7BattlePrimaryStigmaSpriteDraw(part, point, 0, particle.Scale));
                return age == 9 ? null : particle with { Age = age + 1, Point = Ff7BattleEffectMatrix.Add(point, particle.Velocity!) };
            case Ff7BattleStigmaPart.Arc:
            case Ff7BattleStigmaPart.Plasma:
                pass.Emit(new Ff7BattlePrimaryStigmaSpriteDraw(part, point, age, particle.Scale, particle.Angle));
                return age == (part == Ff7BattleStigmaPart.Arc ? 3 : 7) ? null : particle with { Age = age + 1 };
            case Ff7BattleStigmaPart.Vortex:
                int radius = particle.Radius + 40 * age;
                short angle = (short)(particle.Angle - 64 * age);
                short x = (short)(point.X + (Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12));
                short z = (short)(point.Z + (WaveCosine(angle) * radius >> 12));
                short y = (short)(point.Y - age * (50 + 20 * (age - 1)));
                pass.Emit(new Ff7BattlePrimaryStigmaSpriteDraw(part, new(x, y, z), age, particle.Scale));
                return age == 6 ? null : particle with { Age = age + 1 };
            case Ff7BattleStigmaPart.Emitter:
                if ((age & 1) == 0)
                {
                    Func<int> random = pass.Context!.NextCrt;
                    short offset = (short)(point.Z + random() % 800 - 400);
                    short height = (short)(-random() % 400);
                    pass.Allocate(new Ff7BattlePrimaryStigmaParticle(Ff7BattleStigmaPart.Smoke, new(point.X, height, offset), new(100, -400, (short)(-400 - random() % 200))) { Owner = particle.Owner });
                }
                return age == 9 ? null : particle with { Age = age + 1 };
            case Ff7BattleStigmaPart.Smoke:
                Ff7BattleBraverPoint velocity = particle.Velocity!;
                pass.Emit(new Ff7BattlePrimaryStigmaSpriteDraw(age < 2 ? part : Ff7BattleStigmaPart.SmokeTail, point, age < 2 ? age : age - 2, 8192));
                return age == 5 ? null : particle with { Age = age + 1, Point = Ff7BattleEffectMatrix.Add(point, velocity), Velocity = velocity with { Y = (short)(velocity.Y - 50) } };
            default:
                throw new InvalidDataException("FFVII Stigma has an unknown particle.");
        }
    }
}
