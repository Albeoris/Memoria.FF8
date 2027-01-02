namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryMagicBreathInitializer(int Source, ushort Targets, bool Heat = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryMagicBreathController(ushort Targets, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Center, bool Heat = false) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleParticlePoint(short X, short Y, short Z);
public sealed record Ff7BattlePrimaryMagicBreathBurst(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Step, int Scale, int Growth, bool Heat = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryMagicBreathDraw(Ff7BattleParticlePoint Position, int Scale, byte Brightness, bool Heat = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleMagicBreath(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryMagicBreathInitializer(source, targets) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleTropicWind(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryMagicBreathInitializer(source, targets, Heat: true) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteMagicBreath(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryMagicBreathInitializer initializer:
                Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(pass.Context?.JointPoint?.Invoke(initializer.Source, 8) ?? throw new InvalidOperationException("FFVII Magic Breath requires the source joints."));
                Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(pass.Context.TargetMaskCenter?.Invoke(initializer.Targets) ?? throw new InvalidOperationException("FFVII Magic Breath requires the selected actor roots."));
                pass.Allocate(new Ff7BattlePrimaryMagicBreathController(initializer.Targets, origin, center with { Y = -1536 }, initializer.Heat) { Owner = initializer.Owner });
                return null;
            case Ff7BattlePrimaryMagicBreathController controller:
                if (age is >= 2 and <= 32)
                {
                    Func<int> next = pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII Magic Breath requires the presentation random stream.");
                    int dx = (controller.Center.X + next() % 4096 - 2048 - controller.Origin.X) / 17;
                    int dy = (controller.Center.Y - next() % 2304 + 1536 - controller.Origin.Y) / 9;
                    int dz = (controller.Center.Z + next() % 4096 - 2048 - controller.Origin.Z) / 17;
                    int growth = (2621 * (next() % 4096 + 2048) >> 12) / 11;
                    Ff7BattleParticlePoint step = new((short)dx, (short)-Math.Abs(dy), (short)dz);
                    Ff7BattleParticlePoint start = new(controller.Origin.X, controller.Origin.Y, controller.Origin.Z);
                    pass.Allocate(new Ff7BattlePrimaryMagicBreathBurst(start, step, 0, growth, controller.Heat) { Owner = controller.Owner });
                }
                if (age < 8)
                {
                    pass.StageRed = controller.Heat ? (byte)32 : (byte)0;
                    pass.StageGreen = 0;
                    pass.StageBlue = 0;
                }
                pass.StageTransparency = (short)((controller.Heat ? 320 : 256) * Math.Min(8, Math.Min(age, 55 - age)));
                if (age == 45)
                {
                    pass.ContactMask(controller.Targets);
                }
                if (controller.Heat && age == 55)
                {
                    Ff7BattleBraverPoint stopPoint = Ff7BattleBraverPoint.At(pass.Context?.TargetMaskCenter?.Invoke(controller.Targets) ?? throw new InvalidOperationException("FFVII Tropic Wind requires the selected actor roots."));
                    pass.PositionedSounds.Add(new(0, -1, 64, Point: stopPoint));
                    pass.StageRed = 0;
                }
                return age == 55 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryMagicBreathBurst burst:
                pass.Emit(new Ff7BattlePrimaryMagicBreathDraw(burst.Position, burst.Scale, (byte)Math.Min(128, (18 - age) * 16), burst.Heat));
                if (age == 18)
                {
                    return null;
                }
                Ff7BattleParticlePoint position = burst.Position;
                Ff7BattleParticlePoint velocity = burst.Step;
                if (age < 17)
                {
                    position = position with { X = (short)(position.X + velocity.X), Z = (short)(position.Z + velocity.Z) };
                }
                if (age >= 7)
                {
                    position = position with { Y = (short)(position.Y + velocity.Y) };
                    if (age >= 16)
                    {
                        velocity = velocity with { Y = (short)(velocity.Y >> 1) };
                    }
                }
                return burst with { Age = age + 1, Position = position, Step = velocity, Scale = age < 11 ? burst.Scale + burst.Growth : burst.Scale };
            default:
                throw new InvalidDataException("Unknown FFVII Magic Breath callback.");
        }
    }
}
