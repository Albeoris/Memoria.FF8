using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryEmeraldBeamInitializer(int Source, ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEmeraldBeamController(int Source, ushort Targets, Ff7BattleBraverPoint Center, Ff7BattleBraverPoint? Origin = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEmeraldBeamLayer(int Model, Ff7BattleBraverPoint Position, int Scale, int Speed, int Delay = 0, int Duration = 0, int Pitch = 0, int PitchStep = 0, int Roll = 0, int RollStep = 0, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEmeraldBeamShot(int Controller, Ff7BattleBraverPoint Start, Ff7BattleBraverPoint End, bool Ring, bool Trail = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEmeraldBeamLine(int Controller, Ff7BattleSearchScopeBasis? Basis = null, int Width = 0, int Length = 0, int WidthStep = 0, int LengthStep = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEmeraldBeamSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Brightness, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryEmeraldBeamModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight, int DepthOffset = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleEmeraldBeam(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryEmeraldBeamInitializer(source, targets) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteEmeraldBeam(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryEmeraldBeamInitializer start:
                Vector3 center = context.TargetMaskCenter?.Invoke(start.Targets) ?? throw new InvalidOperationException("FFVII Emerald Beam requires a target center.");
                pass.Allocate(new Ff7BattlePrimaryEmeraldBeamController(start.Source, start.Targets, Ff7BattleBraverPoint.At(center)) { Owner = start.Owner });
                return null;
            case Ff7BattlePrimaryEmeraldBeamController controller:
                return AdvanceEmeraldBeam(controller, pass, context);
            case Ff7BattlePrimaryEmeraldBeamLayer layer:
                return AdvanceEmeraldBeamLayer(layer, pass);
            case Ff7BattlePrimaryEmeraldBeamLine line:
                return AdvanceEmeraldBeamLine(line, pass, context.NextCrt);
            case Ff7BattlePrimaryEmeraldBeamShot shot:
                return AdvanceEmeraldBeamShot(shot, pass, context.NextCrt);
            default:
                throw new InvalidDataException("Unknown FFVII Emerald Beam callback.");
        }
    }

    private static Ff7BattlePrimaryEmeraldBeamController? AdvanceEmeraldBeam(Ff7BattlePrimaryEmeraldBeamController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Func<int> random = context.NextCrt;
        Ff7BattleBraverPoint center = controller.Center;
        Ff7BattleBraverPoint source = age < 64 ? Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(controller.Source, 9) ?? throw new InvalidOperationException("FFVII Emerald Beam requires the source joint.")) : controller.Origin!;
        if (age is >= 6 and <= 40)
        {
            int radius = context.UnscaledRadius(controller.Source) + 256;
            int count = age < 20 ? 3 : age < 30 ? 2 : 1;
            for (int i = 0; i < count; i++)
            {
                int angle = random() & 4095;
                int distance = radius / 3 * 2 + random() % 100;
                short x = (short)(source.X + (WaveCosine(angle) * distance >> 12));
                short y = (short)(source.Y + 200 - random() % 400);
                short z = (short)(source.Z + (Ff7BattleSearchScopeEffect.Sine(angle) * distance >> 12));
                int speed = random() % 90 + 90;
                Ff7BattleBraverPoint velocity = new((short)(WaveCosine(angle) * speed >> 12), (short)(-26 - random() % 20), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * speed >> 12));
                int scale = 1228 * (random() % 1536 + 3328) >> 12;
                pass.Allocate(new Ff7BattlePrimaryEmeraldLaserParticle(new(x, y, z), scale, Velocity: velocity, Beam: true) { Owner = owner });
            }
        }
        if (age == 14)
        {
            Ff7BattleHomingVector direction = Ff7BattleHomingVector.Direction(center.X - source.X, center.Y - source.Y, center.Z - source.Z, out _);
            Ff7BattleHomingVector origin = new Ff7BattleHomingVector(source.X, source.Y, source.Z).Move(direction, 240);
            for (int i = 0; i < 3; i++)
            {
                int angle = ((random() & 1023) + 512) * i;
                int distance = 280 - random() % 560 + 70 * i;
                short x = (short)(origin.X + (WaveCosine(angle) * distance >> 12));
                short y = (short)(origin.Y - 80 - random() % 160);
                short z = (short)(origin.Z + (Ff7BattleSearchScopeEffect.Sine(angle) * distance >> 12));
                int scale = 5324 * (random() % 2304 + 2816) >> 12;
                int pitch = random() & 4095;
                int pitchStep = (random() & 127) + 64;
                int rollStep = random() % 96 + 32;
                int delay = random() % 6;
                int duration = random() % 14 + 28;
                pass.Allocate(new Ff7BattlePrimaryEmeraldBeamLayer(6, new(x, y, z), 0, scale / duration, delay, duration, pitch, pitchStep, pitch >> 1, rollStep) { Owner = owner });
            }
        }
        if (age == 20)
        {
            pass.Allocate(new Ff7BattlePrimaryEmeraldBeamLine(pass.Cursor) { Owner = owner });
        }
        if (age == 60)
        {
            pass.Allocate(new Ff7BattlePrimaryEmeraldBeamLayer(4, source, 2730, 2730) { Owner = owner });
        }
        if (age is >= 64 and <= 94 && (age & 1) == 0)
        {
            short x = (short)(center.X + 2200 - random() % 4400);
            short y = (short)(-150 - random() % 700);
            short z = (short)(center.Z + 1100 - random() % 2200);
            pass.Allocate(new Ff7BattlePrimaryEmeraldBeamShot(pass.Cursor, source, new(x, y, z), (age & 2) == 0) { Owner = owner });
        }
        if (age is 6 or 20 or 44)
        {
            ushort sound = age == 6 ? (ushort)463 : age == 20 ? (ushort)535 : (ushort)120;
            pass.PositionedSounds.Add(new(sound, -1, 64, Channel: age == 20 ? 2 : 1, Point: source));
        }
        if (age < 20)
        {
            pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
        }
        pass.StageTransparency = (short)(age switch
        {
            < 20 => 0,
            < 60 => (age - 20) * 51,
            < 122 => 2048,
            _ => (130 - age) * 256
        });
        if (age == 120)
        {
            pass.ContactMask(controller.Targets);
        }
        return age == 130 ? null : controller with { Age = age + 1, Origin = source };
    }

    private static Ff7BattlePrimaryEmeraldBeamLine? AdvanceEmeraldBeamLine(Ff7BattlePrimaryEmeraldBeamLine line, PrimaryPass pass, Func<int> random)
    {
        int age = line.Age;
        if (line.Basis is null)
        {
            int count = 1 + Math.Min(age, 26 - age) / 4;
            for (int i = 0; i < count; i++)
            {
                Ff7BattleHomingVector direction = Ff7BattleHomingVector.Direction((random() & 4095) - 2048, (random() & 4095) - 2048, random() & 2047, out _);
                Ff7BattleSearchScopeBasis rotation = EmeraldTurn(new(0, 4096, 0), direction);
                int step = (6080 * (random() % 2560 + 2560) >> 12) / 5;
                pass.Allocate(new Ff7BattlePrimaryEmeraldBeamLine(line.Controller, rotation, WidthStep: step, LengthStep: step) { Owner = line.Owner });
            }
            return age == 26 ? null : line with { Age = age + 1 };
        }
        var controller = (Ff7BattlePrimaryEmeraldBeamController)pass.Slots[line.Controller]!;
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(line.Basis, line.Width, line.Length, line.Width);
        pass.Emit(new Ff7BattlePrimaryEmeraldBeamSpriteDraw(2, controller.Origin!, 0, 4096, 255, basis));
        if (age == 10)
        {
            return null;
        }
        return line with
        {
            Age = age + 1,
            Width = age < 5 ? line.Width + line.WidthStep : Math.Max(0, line.Width - line.WidthStep),
            WidthStep = age < 5 ? line.WidthStep : line.WidthStep + (line.WidthStep >> 5),
            Length = Math.Min(28672, line.Length + line.LengthStep),
            LengthStep = line.LengthStep + (line.LengthStep >> 5)
        };
    }

    private static Ff7BattlePrimaryEmeraldBeamShot? AdvanceEmeraldBeamShot(Ff7BattlePrimaryEmeraldBeamShot shot, PrimaryPass pass, Func<int> random)
    {
        int age = shot.Age;
        Ff7BattleBraverPoint source = shot.Start;
        Ff7BattleBraverPoint end = shot.End;
        if (shot.Trail)
        {
            // The six-entry ring holds five visible samples, with the origin enqueued twice before motion.
            int scale = 3200;
            for (int i = Math.Max(0, age - 4); i <= age; i++)
            {
                int step = Math.Clamp(i - 1, 0, 8);
                short x = (short)(source.X + (end.X - source.X) / 8 * step);
                short y = (short)(source.Y + (end.Y - source.Y) / 8 * step);
                short z = (short)(source.Z + (end.Z - source.Z) / 8 * step);
                pass.Emit(new Ff7BattlePrimaryEmeraldBeamSpriteDraw(3, new(x, y, z), 0, scale, 255));
                scale += scale / 3;
            }
        }
        else if (age == 0)
        {
            if (shot.Ring)
            {
                Ff7BattleBraverPoint center = ((Ff7BattlePrimaryEmeraldBeamController)pass.Slots[shot.Controller]!).Center;
                Ff7BattleHomingVector direction = Ff7BattleHomingVector.Direction(center.X - source.X, center.Y - source.Y, center.Z - source.Z, out _);
                Ff7BattleSearchScopeBasis rotation = EmeraldTurn(new(0, 0, -4096), direction);
                pass.Allocate(new Ff7BattlePrimaryEmeraldBeamLayer(5, source, 1565, 1565, Basis: rotation) { Owner = shot.Owner });
            }
            pass.Allocate(shot with { Trail = true });
        }
        else if (age == 11)
        {
            for (int i = 0; i < 3; i++)
            {
                short x = (short)(end.X + 600 - random() % 1200);
                short y = (short)(end.Y + 600 - random() % 1200);
                short z = (short)(end.Z + 600 - random() % 1200);
                int scale = 12480 * (random() % 2560 + 3072) >> 12;
                pass.Allocate(new Ff7BattlePrimaryEmeraldLaserParticle(new(x, y, z), scale, random() % 6, Beam: true) { Owner = shot.Owner });
            }
        }
        return age == 11 ? null : shot with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryEmeraldBeamLayer? AdvanceEmeraldBeamLayer(Ff7BattlePrimaryEmeraldBeamLayer layer, PrimaryPass pass)
    {
        if (layer.Delay > 0)
        {
            return layer with { Delay = layer.Delay - 1 };
        }
        int age = layer.Age;
        int scale = layer.Scale;
        Ff7BattleSearchScopeBasis rotation = layer.Basis ?? Ff7BattleEffectMatrix.RotateXyz(new((short)layer.Pitch, 0, (short)layer.Roll));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(rotation, scale, scale, scale);
        byte weight = layer.Model switch
        {
            4 => (byte)(255 - (Math.Max(age - 1, 0) * 819 >> 4)),
            5 => EmeraldLaserWeight(Math.Max(age - 4, 0)),
            _ => ExpandEffectBrightness(128 - Math.Max(age - 36, 0) * 16)
        };
        pass.Emit(new Ff7BattlePrimaryEmeraldBeamModelDraw(layer.Model, layer.Position, basis, weight, layer.Model == 4 ? scale >> 4 : 0));
        if (layer.Model == 4)
        {
            return age == 6 ? null : layer with { Age = age + 1, Scale = Math.Min(28672, scale + layer.Speed), Speed = layer.Speed + (layer.Speed >> 3) };
        }
        if (layer.Model == 5)
        {
            return age == 10 ? null : layer with { Age = age + 1, Scale = scale + layer.Speed, Speed = layer.Speed + (layer.Speed >> 4) };
        }
        return age == 44 ? null : layer with
        {
            Age = age + 1,
            Scale = age < layer.Duration ? scale + layer.Speed : scale,
            Pitch = layer.Pitch + layer.PitchStep,
            PitchStep = Math.Max(1, layer.PitchStep - 1),
            Roll = layer.Roll + layer.RollStep,
            RollStep = Math.Max(1, layer.RollStep - 1)
        };
    }
}
