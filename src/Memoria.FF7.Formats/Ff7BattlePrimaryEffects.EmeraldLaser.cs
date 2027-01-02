using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryEmeraldLaserInitializer(int Source, int Target, bool Gold) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEmeraldLaserController(int Source, int Target, bool Gold, Ff7BattleBraverPoint End, short Radius, Ff7BattleBraverPoint? Origin = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEmeraldLaserLayer(int Controller, bool Beam, int Scale, int Speed = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEmeraldLaserParticle(Ff7BattleBraverPoint Position, int Scale, int Delay = 0, bool Gold = false, Ff7BattleBraverPoint? Velocity = null, bool Beam = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEmeraldLaserSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Brightness, bool Gold = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryEmeraldLaserModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight, int DepthOffset = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleEmeraldLaser(Ff7BattlePrimaryState state, int source, ushort targets, bool gold, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryEmeraldLaserInitializer(source, BitOperations.TrailingZeroCount(targets), gold) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteEmeraldLaser(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryEmeraldLaserInitializer start:
                Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(start.Target, 0) ?? throw new InvalidOperationException("FFVII Emerald Laser requires joint positions."));
                pass.Allocate(new Ff7BattlePrimaryEmeraldLaserController(start.Source, start.Target, start.Gold, end, (short)(context.UnscaledRadius(start.Target) + 256)) { Owner = start.Owner });
                return null;
            case Ff7BattlePrimaryEmeraldLaserController controller:
                return AdvanceEmeraldLaser(controller, pass, context);
            case Ff7BattlePrimaryEmeraldLaserLayer layer:
                return AdvanceEmeraldLaserLayer(layer, pass, context);
            case Ff7BattlePrimaryEmeraldLaserParticle particle:
                return AdvanceEmeraldLaserParticle(particle, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Emerald Laser callback.");
        }
    }

    private static Ff7BattlePrimaryEmeraldLaserController? AdvanceEmeraldLaser(Ff7BattlePrimaryEmeraldLaserController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Source, 0));
        Ff7BattleBraverPoint end = controller.End;
        int age = controller.Age;
        int owner = controller.Owner;
        Func<int> random = context.NextCrt;
        if (age == 1)
        {
            pass.Allocate(new Ff7BattlePrimaryEmeraldLaserLayer(pass.Cursor, false, 24576, 24576 / 5) { Owner = owner });
        }
        if (age == 6)
        {
            pass.Allocate(new Ff7BattlePrimaryEmeraldLaserLayer(pass.Cursor, true, 1638) { Owner = owner });
        }
        if (age == 7)
        {
            pass.PositionedSounds.Add(new(577, -1, 64, Point: source, Routing: Ff7BattleSoundRouting.PreloadedChannel));
        }
        if (age == 16)
        {
            for (int i = 0; i < 3; i++)
            {
                short x = (short)(end.X + 400 - random() % 800);
                short y = (short)(end.Y + 400 - random() % 800);
                short z = (short)(end.Z + 400 - random() % 800);
                int scale = 9280 * (random() % 2560 + 3072) >> 12;
                pass.Allocate(new Ff7BattlePrimaryEmeraldLaserParticle(new(x, y, z), scale, random() % 6, controller.Gold) { Owner = owner });
            }
            pass.PositionedSounds.Add(new(466, -1, 64, Channel: 2, Point: end, Routing: Ff7BattleSoundRouting.PreloadedChannel));
            pass.PositionedSounds.Add(new(466, -1, 64, Channel: 3, Point: end, Routing: Ff7BattleSoundRouting.PreloadedChannel));
        }
        if (age is >= 18 and <= 21)
        {
            for (int i = 0; i < 10; i++)
            {
                int angle = random() & 4095;
                int distance = (controller.Radius >> 1) + random() % 100;
                short x = (short)(end.X + (WaveCosine(angle) * distance >> 12));
                short y = (short)(end.Y + random() % 180 + 30);
                short z = (short)(end.Z + (Ff7BattleSearchScopeEffect.Sine(angle) * distance >> 12));
                int speed = random() % 180 + 50;
                Ff7BattleBraverPoint velocity = new((short)(WaveCosine(angle) * speed >> 12), (short)(-20 - random() % 60), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * speed >> 12));
                int scale = 1638 * (random() % 2560 + 2048) >> 12;
                pass.Allocate(new Ff7BattlePrimaryEmeraldLaserParticle(new(x, y, z), scale, Velocity: velocity) { Owner = owner });
            }
        }
        if (age == 26)
        {
            pass.Contact(controller.Target);
        }
        if (age == 40)
        {
            pass.ReleaseSound(577, 15);
            pass.ReleaseSound(466, 15);
            return null;
        }
        return controller with { Age = age + 1, Origin = source };
    }

    private static Ff7BattlePrimaryEmeraldLaserParticle? AdvanceEmeraldLaserParticle(Ff7BattlePrimaryEmeraldLaserParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        if (particle.Velocity is not { } velocity)
        {
            if (particle.Delay > 0)
            {
                return particle with { Delay = particle.Delay - 1 };
            }
            pass.Emit(particle.Beam ? new Ff7BattlePrimaryEmeraldBeamSpriteDraw(1, particle.Position, age, particle.Scale, 255) : new Ff7BattlePrimaryEmeraldLaserSpriteDraw(1, particle.Position, age, particle.Scale, 255, particle.Gold));
            return age == 15 ? null : particle with { Age = age + 1 };
        }
        byte brightness = ExpandEffectBrightness(128 - Math.Max(0, age - 10) * 21);
        pass.Emit(particle.Beam ? new Ff7BattlePrimaryEmeraldBeamSpriteDraw(0, particle.Position, 0, particle.Scale, brightness) : new Ff7BattlePrimaryEmeraldLaserSpriteDraw(0, particle.Position, 0, particle.Scale, brightness));
        if (age == 16)
        {
            return null;
        }
        Ff7BattleBraverPoint next = Ff7BattleEffectMatrix.Add(particle.Position, velocity);
        Ff7BattleBraverPoint speed = new((short)(velocity.X - (velocity.X >> 3)), (short)(velocity.Y + (velocity.Y >> 3)), (short)(velocity.Z - (velocity.Z >> 3)));
        return particle with { Age = age + 1, Position = next, Velocity = speed };
    }

    private static Ff7BattlePrimaryEmeraldLaserLayer? AdvanceEmeraldLaserLayer(Ff7BattlePrimaryEmeraldLaserLayer layer, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        if (pass.Slots[layer.Controller] is not Ff7BattlePrimaryEmeraldLaserController { Origin: { } source } controller)
        {
            throw new InvalidDataException("FFVII Emerald Laser lost its controller.");
        }
        int age = layer.Age;
        int scale = layer.Scale;
        if (layer.Beam)
        {
            SceneCameraPlacement camera = context.ScriptCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Emerald Laser requires its script camera.");
            Ff7BattleSearchScopeBasis beam = EmeraldLaserBasis(source, controller.End, camera.Position, age, scale);
            pass.Emit(new Ff7BattlePrimaryEmeraldLaserModelDraw(controller.Gold ? 3 : 2, source, beam, EmeraldLaserWeight(Math.Max(0, age - 4))));
            return age == 10 ? null : layer with { Age = age + 1 };
        }
        Ff7BattleSearchScopeBasis facing = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(default), scale, scale, scale);
        int fade = age < 6 ? 6 - age : Math.Max(0, age - 10);
        byte weight = age < 6 ? (byte)Math.Max(0, 255 - ((4096 - age * 682) >> 4)) : EmeraldLaserWeight(fade);
        pass.Emit(new Ff7BattlePrimaryEmeraldLaserModelDraw(controller.Gold ? 5 : 4, source, facing, weight, scale >> 3));
        if (age < 6)
        {
            return layer with { Age = age + 1, Scale = scale - layer.Speed, Speed = layer.Speed - layer.Speed / 9 };
        }
        return age == 16 ? null : layer with { Age = age + 1 };
    }

    private static byte EmeraldLaserWeight(int steps)
    {
        return (byte)(255 - (steps * 682 >> 4));
    }

    private static Ff7BattleSearchScopeBasis EmeraldLaserBasis(Ff7BattleBraverPoint source, Ff7BattleBraverPoint target, Vector3 camera, int age, int scale)
    {
        int dx = target.X - source.X;
        int dy = target.Y - source.Y;
        int dz = target.Z - source.Z;
        Ff7BattleHomingVector horizontal = Ff7BattleHomingVector.Direction(dx, 0, dz, out _);
        Ff7BattleHomingVector line = Ff7BattleHomingVector.Direction(dx, dy, dz, out int squared);
        Ff7BattleSearchScopeBasis yaw = EmeraldTurn(new(-4096, 0, 0), horizontal);
        Ff7BattleSearchScopeBasis aim = Ff7BattleEffectMatrix.Compose(yaw, EmeraldTurn(horizontal, line));
        Ff7BattleBraverPoint eye = Ff7BattleBraverPoint.At(camera);
        int along = (dx * (eye.X - source.X) + dy * (eye.Y - source.Y) + dz * (eye.Z - source.Z)) >> 12;
        Ff7BattleHomingVector point = new Ff7BattleHomingVector(source.X, source.Y, source.Z).Move(line, along);
        Ff7BattleHomingVector normal = Ff7BattleHomingVector.Direction(eye.X - point.X, eye.Y - point.Y, eye.Z - point.Z, out _);
        int roll = new Ff7BattleHomingVector(0, -4096, 0).AngleTo(normal, out _);
        if ((line.Z * normal.X - line.X * normal.Z) / 4096 > 0)
        {
            roll = -roll;
        }
        Ff7BattleSearchScopeBasis turn = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(new((short)roll, 0, 0)), aim);
        int extent = (int)Math.Sqrt(squared) * 4096 / 1525;
        return Ff7BattleEffectMatrix.Scale(turn, age < 3 ? extent / 3 * age : extent, scale, scale);
    }

    private static Ff7BattleSearchScopeBasis EmeraldTurn(Ff7BattleHomingVector from, Ff7BattleHomingVector to)
    {
        int angle = from.AngleTo(to, out Ff7BattleHomingVector axis);
        Ff7BattleHomingVector right = Ff7BattleHomingVector.Axis(axis, angle, out Ff7BattleHomingVector up, out Ff7BattleHomingVector forward);
        return new(new((short)right.X, (short)right.Y, (short)right.Z), new((short)up.X, (short)up.Y, (short)up.Z), new((short)forward.X, (short)forward.Y, (short)forward.Z));
    }
}
