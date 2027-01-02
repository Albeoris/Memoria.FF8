namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private static void TickKnightMagic(Ff7BattlePrimaryKnightsController controller, PrimaryPass pass)
    {
        int time = controller.Age;
        Ff7BattleSummonSpace space = controller.Space;
        Ff7BattlePrimaryContext context = pass.Context!;
        switch (time)
        {
            case >= 254 and <= 258:
            {
                Ff7BattleBraverPoint source = KnightLocal(space, context.KnightPoint!(2, time, 30, default));
                Ff7BattleBraverPoint step = new((short)(-source.X / 16), (short)(-source.Y / 16), (short)(-source.Z / 16));
                for (int i = 0; i < 5; i++)
                {
                    short Spread() => (short)((context.NextCrt() & 63) - 32);
                    Ff7BattleBraverPoint delta = Ff7BattleKnightMotion.Transform(new(Spread(), Spread(), Spread()), step);
                    pass.Allocate(new Ff7BattlePrimaryKnightParticle(16, space, source, new(delta.X, delta.Y, delta.Z)) { Owner = controller.Owner });
                }
                break;
            }
            case >= 269 and <= 279:
                if ((time - 269) % 3 == 0)
                {
                    Ff7BattleBraverPoint origin = time switch
                    {
                        269 => new(0, 0, 0),
                        272 => new(1000, 2000, 0),
                        275 => new(0, 2000, -500),
                        _ => new(0, -1000, 1000)
                    };
                    short Rotation() => (short)(context.NextCrt() & 4095);
                    pass.Allocate(new Ff7BattlePrimaryKnightParticle(3, space, origin, Rotation: new(Rotation(), Rotation(), Rotation())) { Owner = controller.Owner });
                }
                if ((time - 269) % 5 == 0)
                {
                    short roll = (short)((context.NextCrt() & 511) - 256);
                    pass.Allocate(new Ff7BattlePrimaryKnightParticle(16, space, new(0, 0, 0), Scale: 8192, Rotation: new(512, 1024, roll)) { Owner = controller.Owner });
                }
                break;
            case >= 459 and < 489:
                DrawKnightIce(pass, space, time - 459);
                break;
            case >= 607 and < 617:
            {
                short Scatter() => (short)(context.NextCrt() % 8000 - 4000);
                Ff7BattleBraverPoint point = new(Scatter(), -3000, (short)(2000 + Scatter()));
                int distance = 5120 + (context.NextCrt() & 1023);
                Ff7BattleParticlePoint travel = new(0, (short)(3000 * distance >> 12), (short)(-2000 * distance >> 12));
                int seed = context.NextCrt();
                BattleRotationWords orientation = new((byte)seed, (byte)(seed >> 8), (byte)(seed >> 16));
                short Spin() => (short)((context.NextCrt() & 3) - 2);
                BattleRotationWords turn = new(Spin(), Spin(), Spin());
                int scale = 8192 + (context.NextCrt() & 4095);
                pass.Allocate(new Ff7BattlePrimaryKnightParticle(9, space, point, travel, Scale: scale, Rotation: orientation, Turn: turn) { Owner = controller.Owner });
                break;
            }
            case 638 or 640 or 642:
            {
                short Offset() => (short)(context.NextCrt() % 6000 - 3000);
                Ff7BattleBraverPoint point = new(Offset(), 0, Offset());
                pass.Allocate(new Ff7BattlePrimaryKnightParticle(1, space, point, Scale: 2048 + (context.NextCrt() & 2047)) { Owner = controller.Owner });
                break;
            }
            case >= 948 and < 973:
            {
                int age = time - 948;
                int phase = (age - 5) * 4096 / 20;
                short z = (short)(1024 * SummonEase(Math.Min(age, 4) * 4096 / 5, 496) >> 12);
                short x = age < 5 ? z : (short)(1024 + (31744 * SummonEase(phase, -496) >> 12));
                short y = age < 5 ? z : (short)(1024 + (-1024 * SummonEase(phase, 1279) >> 12));
                Ff7BattleParticlePoint stretch = new(x, y, z);
                pass.Emit(new Ff7BattlePrimaryKnightDraw(1, age, space.World(new Ff7BattleBraverPoint(-150, -4300, -5000)), CameraScale: stretch));
                pass.Emit(new Ff7BattlePrimaryKnightDraw(1, age, space.World(new Ff7BattleBraverPoint(150, -4300, -5000)), CameraScale: stretch));
                break;
            }
            case >= 1005 and < 1028:
            {
                int age = time - 1005;
                short size = (short)Math.Min(age * 128, 512);
                short width = age < 8 ? size : (short)(512 + (5632 * SummonEase((age - 8) * 4096 / 15, 1023) >> 12));
                pass.Emit(new Ff7BattlePrimaryKnightDraw(6, age, new(0, -120, 512), CameraScale: new(width, size, size)));
                if (age >= 19)
                {
                    pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)Math.Min(255, (age - 18) * 64)));
                }
                break;
            }
            case >= 1028 and < 1032:
                pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)((65535 - (time - 1027) * (65535 / 5)) >> 8)));
                break;
        }
    }

    private static void DrawKnightIce(PrimaryPass pass, Ff7BattleSummonSpace space, int age)
    {
        Ff7BattleBraverPoint origin = space.World(new Ff7BattleBraverPoint(0, 0, 0));
        if (age < 20)
        {
            int scale = age < 10 ? 12288 + (-12032 * SummonEase(age * 4096 / 10, 511) >> 12) : 256 + (-256 * ((age - 10) * 4096 / 10) >> 12);
            pass.Emit(new Ff7BattlePrimaryKnightDraw(1, age, origin, scale, DepthOffset: 1000));
        }
        if (age >= 10)
        {
            int frame = age - 10;
            int scale = 5120 * SummonEase(frame * 4096 / 20, 752) >> 12;
            int fade = Math.Max(0, frame - 10) * 4096 / 10;
            pass.Emit(new Ff7BattlePrimaryKnightDraw(frame < 10 ? 7 : 8, frame, origin, scale, fade, space.World(Ff7BattleEffectMatrix.RotateYxz(default))));
        }
    }

    private static Ff7BattlePrimaryCallback? ExecuteKnightSpell(Ff7BattlePrimaryKnightParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        Ff7BattleBraverPoint point = particle.Position;
        Ff7BattleSummonSpace space = particle.Space;
        Ff7BattleParticlePoint step = particle.Velocity;
        switch (particle.Resource)
        {
            case 1:
            {
                int factor = age < 5 ? SummonEase(age * 4096 / 5, 511) : 4096 - SummonEase((age - 5) * 4096 / 5, -511);
                pass.Emit(new Ff7BattlePrimaryKnightDraw(1, age, space.World(point), particle.Scale * factor >> 12, DepthOffset: 500));
                return age == 9 ? null : particle with { Age = age + 1 };
            }
            case 3:
            {
                int scale = 2 * SummonEase(age * 4096 / 20, 1023);
                int fade = Math.Max(age - 10, 0) * 4096 / 10;
                Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 32), 0));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(spin, Ff7BattleEffectMatrix.RotateYxz(particle.Rotation));
                pass.Emit(new Ff7BattlePrimaryKnightDraw(3, age, space.World(point), scale, fade, space.World(basis)));
                return age == 19 ? null : particle with { Age = age + 1 };
            }
            case 9:
            {
                int phase = age * 4096 / 30;
                int move = SummonEase(phase, 480);
                int scale = particle.Scale * (4096 - SummonEase(phase, -480)) >> 12;
                Ff7BattleBraverPoint position = new((short)(point.X + (step.X * move >> 12)), (short)(point.Y + (step.Y * move >> 12)), (short)(point.Z + (step.Z * move >> 12)));
                static short Angle(int start, int turn, int age) => (short)(((start + turn * age) & 255) << 4);
                BattleRotationWords start = particle.Rotation;
                BattleRotationWords turn = particle.Turn;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(Angle(start.X, turn.X, age), Angle(start.Y, turn.Y, age), Angle(start.Z, turn.Z, age)));
                pass.Emit(new Ff7BattlePrimaryKnightDraw(9, age, space.World(position), scale, Basis: space.World(basis)));
                return age == 29 ? null : particle with { Age = age + 1 };
            }
            case 16:
                if (particle.Rotation != default)
                {
                    int radius = SummonEase(age * 4096 / 15, 1023) * 5000 >> 12;
                    pass.Emit(new Ff7BattlePrimaryKnightDraw(16, age, space.World(point), particle.Scale, Basis: space.World(Ff7BattleEffectMatrix.RotateYxz(particle.Rotation)), Radius: radius));
                }
                else
                {
                    Ff7BattleBraverPoint position = new((short)(point.X + age * step.X), (short)(point.Y + age * step.Y), (short)(point.Z + age * step.Z));
                    pass.Emit(new Ff7BattlePrimaryKnightDraw(16, age, space.World(position)));
                }
                return age == 15 ? null : particle with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Knight magic particle.");
        }
    }
}
