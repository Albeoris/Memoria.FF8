using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryDiceController(int Source, int Target, uint Faces) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDie(int Index, int Face, int PitchStep, int RollStep, Ff7BattleDieMotion Motion, Ff7BattleParticlePoint CollisionPoint = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDiceDraw(int Resource, int Face, Ff7BattleParticlePoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;

public struct Ff7BattleDieMotion
{
    public short X { get; set; }
    public short Y { get; set; }
    public short Z { get; set; }
    public short Dx { get; set; }
    public short Dy { get; set; }
    public short Dz { get; set; }
    public short Gravity { get; set; }
    public short Pitch { get; set; }
    public short Roll { get; set; }
    public short Tilt { get; set; }
    public short TiltStep { get; set; }
    public int Remaining { get; set; }
    public int Phase { get; set; }
    public Ff7BattleParticlePoint Axis { get; set; }
    public Ff7BattleParticlePoint Direction { get; set; }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleDice(Ff7BattlePrimaryState state, int source, ushort targets, uint faces, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryDiceController(source, BitOperations.TrailingZeroCount(targets), faces) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteDice(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryDiceController controller)
        {
            if (controller.Age == 9)
            {
                ThrowDice(pass, controller);
            }
            if (controller.Age == 55)
            {
                pass.Contact(controller.Target);
            }
            return controller.Age == 60 ? null : controller with { Age = controller.Age + 1 };
        }

        Ff7BattlePrimaryDie die = (Ff7BattlePrimaryDie)callback;
        Ff7BattleDieMotion motion = die.Motion;
        Ff7BattleParticlePoint collision = new(motion.X, motion.Y, motion.Z);
        if (die.Age > 7)
        {
            DeflectDie(die, pass, ref motion);
        }
        // The native transform is captured before integration, including on the landing pass.
        Ff7BattleParticlePoint position = new(motion.X, motion.Y, motion.Z);
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateXyz(new(motion.Pitch, 0, motion.Roll));
        if (motion.Phase == 0)
        {
            if (motion.Y < -100)
            {
                MoveDie(ref motion);
                motion.Pitch += (short)die.PitchStep;
                motion.Roll += (short)die.RollStep;
            }
            else
            {
                LandDie(die.Face, basis, pass, ref motion);
            }
        }
        else
        {
            if (motion.Phase == 1)
            {
                if (motion.Y < -100 && motion.Remaining > 0)
                {
                    MoveDie(ref motion);
                }
                else
                {
                    motion.Phase = 2;
                }
            }
            basis = Ff7BattleEffectMatrix.Compose(basis, EffectAxisRotation(motion.Axis, motion.Tilt));
            if (motion.Remaining > 0)
            {
                motion.Tilt += motion.TiltStep;
                motion.Remaining--;
            }
            else
            {
                SettleDie(die.Face, basis, pass.Context!.NextCrt, ref motion);
            }
        }
        int fade = Math.Max(0, die.Age - 42);
        byte weight = (byte)Math.Min(255, 256 - fade * 32);
        pass.Emit(new Ff7BattlePrimaryDiceDraw(die.Age >= 42 ? 1 : 0, die.Face, position, Ff7BattleEffectMatrix.Scale(basis, 1489, 1489, 1489), weight));
        return die.Age == 50 ? null : die with { Age = die.Age + 1, Motion = motion, CollisionPoint = collision };
    }

    private static void ThrowDice(PrimaryPass pass, Ff7BattlePrimaryDiceController controller)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        Vector3 point = context.JointPoint?.Invoke(controller.Source, 6) ?? throw new InvalidOperationException("FFVII Dice requires a source joint.");
        short yaw = context.ActorRotation(controller.Source).Y;
        Func<int> random = context.NextCrt;
        int index = 0;
        for (int i = 0; i < 6; i++)
        {
            int face = (int)(controller.Faces >> (i * 4)) & 15;
            if (face == 15)
            {
                continue;
            }
            if (face >= 6)
            {
                throw new InvalidDataException("Invalid FFVII die face.");
            }
            short x = (short)(point.X + random() % 200 - 100);
            short z = (short)(point.Z + random() % 200 - 100);
            short direction = (short)(yaw + random() % 700 - 350);
            (short cosine, _, short negativeSine) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, direction, 0));
            int speed = 80 + random() % 30;
            Ff7BattleDieMotion motion = new()
            {
                X = x,
                Y = (short)point.Y,
                Z = z,
                Dx = (short)(negativeSine * speed >> 12),
                Dy = (short)(-320 - random() % 90),
                Dz = (short)(-cosine * speed >> 12),
                Gravity = (short)(80 + random() % 20),
                Direction = new(negativeSine, 0, (short)-cosine)
            };
            pass.Allocate(new Ff7BattlePrimaryDie(index++, face, 400 + random() % 100, 340 + random() % 90, motion) { Owner = controller.Owner });
        }
        pass.PositionedSounds.Add(new(21, -1, 64, Point: Ff7BattleBraverPoint.At(point)));
    }

    private static void DeflectDie(Ff7BattlePrimaryDie die, PrimaryPass pass, ref Ff7BattleDieMotion motion)
    {
        int start = pass.Cursor - die.Index;
        for (int index = 0; index < 6; index++)
        {
            if (index == die.Index || start + index >= Capacity || pass.Slots[start + index] is not Ff7BattlePrimaryDie other || other.Owner != die.Owner)
            {
                continue;
            }
            Ff7BattleParticlePoint p = other.CollisionPoint;
            Vector3 delta = new(p.X - motion.X, p.Y - motion.Y, p.Z - motion.Z);
            (short x, _, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(delta, out int squared);
            if ((int)Math.Sqrt(squared) > 150)
            {
                continue;
            }
            (x, _, z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(x, 0, z), out _);
            EffectDirectionAngle(motion.Direction, new(x, 0, z), out Ff7BattleParticlePoint axis);
            Ff7BattleSearchScopeBasis basis = EffectAxisRotation(axis, -400 - pass.Context!.NextCrt() % 200);
            int dx = (basis.Right.X * motion.Dx + basis.Forward.X * motion.Dz) / 4096;
            int dz = (basis.Right.Z * motion.Dx + basis.Forward.Z * motion.Dz) / 4096;
            motion.Dx = (short)dx;
            motion.Dz = (short)dz;
            (x, _, z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(dx, 0, dz), out _);
            motion.Direction = new(x, 0, z);
            motion.X += (short)(dx + (dx >> 1));
            motion.Z += (short)(dz + (dz >> 1));
        }
    }

    private static void MoveDie(ref Ff7BattleDieMotion motion)
    {
        motion.X += motion.Dx;
        motion.Z += motion.Dz;
        LiftDie(ref motion);
        if (motion.Y > -100)
        {
            motion.Y = -100;
        }
    }

    private static void LiftDie(ref Ff7BattleDieMotion motion)
    {
        motion.Y += motion.Dy;
        motion.Dy += motion.Gravity;
        motion.Gravity -= (short)(motion.Gravity >> 4);
    }

    private static int DieAngle(int face, Ff7BattleSearchScopeBasis basis, out Ff7BattleParticlePoint axis)
    {
        Ff7BattleBraverPoint normal = face switch
        {
            0 or 5 => basis.Up,
            1 or 4 => basis.Forward,
            2 or 3 => basis.Right,
            _ => throw new InvalidDataException("Invalid FFVII die face.")
        };
        int sign = face is 0 or 1 or 3 ? -1 : 1;
        return EffectDirectionAngle(new((short)(normal.X * sign), (short)(normal.Y * sign), (short)(normal.Z * sign)), new(0, -4096, 0), out axis);
    }

    private static void LandDie(int face, Ff7BattleSearchScopeBasis basis, PrimaryPass pass, ref Ff7BattleDieMotion motion)
    {
        int angle = DieAngle(face, basis, out Ff7BattleParticlePoint axis);
        motion.Axis = axis;
        if (angle <= 512)
        {
            motion.Phase = 2;
            motion.Tilt = (short)angle;
            motion.TiltStep = 0;
            motion.Remaining = 1;
            return;
        }
        Func<int> random = pass.Context!.NextCrt;
        motion.Phase = 1;
        motion.Tilt = 0;
        if ((angle & 1) != 0)
        {
            BounceDie(random, true, ref motion);
            motion.TiltStep = (short)((Math.Min(angle, 1024) + 4096) / motion.Remaining);
        }
        else
        {
            TurnDie(random() % 600 - 300, ref motion);
            motion.Y = -101;
            motion.Gravity = 0;
            motion.Dy = 0;
            motion.Remaining = 6 + (random() & 3);
            motion.TiltStep = (short)((angle + 8192) / motion.Remaining);
            motion.X += motion.Dx;
            motion.Z += motion.Dz;
            pass.PositionedSounds.Add(new(550, -1, 64, Point: new(motion.X, motion.Y, motion.Z)));
        }
    }

    private static void SettleDie(int face, Ff7BattleSearchScopeBasis basis, Func<int> random, ref Ff7BattleDieMotion motion)
    {
        int angle = DieAngle(face, basis, out _);
        if (angle > 512)
        {
            motion.Phase = 1;
            BounceDie(random, false, ref motion);
            motion.TiltStep = (short)(angle / motion.Remaining);
        }
        else
        {
            motion.Tilt += (short)angle;
            motion.TiltStep = 0;
            motion.Remaining = 1;
            motion.Y = -100;
        }
    }

    private static void TurnDie(int yaw, ref Ff7BattleDieMotion motion)
    {
        (short cosine, _, short negativeSine) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, (short)yaw, 0));
        short dx = (short)((cosine * motion.Dx - negativeSine * motion.Dz) / 4096);
        short dz = (short)((negativeSine * motion.Dx + cosine * motion.Dz) / 4096);
        motion.Dx = (short)(dx / 3 * 2);
        motion.Dz = (short)(dz / 3 * 2);
    }

    private static void BounceDie(Func<int> random, bool initial, ref Ff7BattleDieMotion motion)
    {
        TurnDie(random() & 4095, ref motion);
        motion.Dy = (short)(initial ? -100 - random() % 40 : -80 - random() % 30);
        motion.Gravity = (short)(initial ? 32 + (random() & 15) : 26 + random() % 10);
        int height = motion.Dy;
        int velocity = motion.Dy + motion.Gravity;
        int acceleration = motion.Gravity;
        int count = 0;
        for (; count < 99; count++)
        {
            height += velocity;
            velocity += acceleration;
            acceleration -= acceleration >> 4;
            if (height >= 0 && velocity > 0)
            {
                break;
            }
        }
        motion.Remaining = count;
        LiftDie(ref motion);
    }
}
