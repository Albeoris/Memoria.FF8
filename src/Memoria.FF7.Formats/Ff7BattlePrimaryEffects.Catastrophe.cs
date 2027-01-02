using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryCatastropheController(int Source, ushort Targets, ImmutableArray<Ff7BattlePrimaryReactionReceipt> Rows, short CenterZ, bool Reverse, Ff7BattleBraverPoint? Muzzle = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCatastropheBeam(int Controller, int NextTarget = 0, int Remaining = 0, Ff7BattleBraverPoint? Position = null, Ff7BattleBraverPoint? Direction = null, int Speed = 0, Ff7BattleBraverPoint? Axis = null, int Width = 0, int Length = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCatastropheLayer(int Resource, Ff7BattleBraverPoint Position, int Scale = 4096, Ff7BattleBraverPoint? Velocity = null, int Source = -1) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCatastropheSpark(int BeamSlot, int X, int Start, int Length) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCatastropheDraw(int Resource, Ff7BattleBraverPoint Position, int Scale, int Frame = 0, Ff7BattleBraverPoint? Axis = null, int Length = 4096, byte Weight = 255, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleParticlePoint A = default, Ff7BattleParticlePoint B = default) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleCatastrophe(Ff7BattlePrimaryState state, int source, ushort targets, ImmutableArray<byte> rows, Vector3 center, Vector3 root)
    {
        ValidateTargets(targets);
        if (rows.IsDefaultOrEmpty || rows.Length != 10)
        {
            throw new InvalidDataException("FFVII Catastrophe requires ten attack rows.");
        }
        ImmutableArray<Ff7BattlePrimaryReactionReceipt>.Builder order = ImmutableArray.CreateBuilder<Ff7BattlePrimaryReactionReceipt>(rows.Length);
        for (byte target = 0; target < 10; target++)
        {
            for (byte row = 0; row < rows.Length; row++)
            {
                if (rows[row] == target)
                {
                    order.Add(new(target, false) { Row = row });
                }
            }
        }
        if (order.Count != rows.Length)
        {
            throw new InvalidDataException("FFVII Catastrophe has an invalid target.");
        }
        return ScheduleWithRelease(state, new Ff7BattlePrimaryCatastropheController(source, targets, order.MoveToImmutable(), (short)center.Z, center.Z < root.Z));
    }

    private static Ff7BattlePrimaryCallback? ExecuteCatastrophe(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryCatastropheController controller:
                return AdvanceCatastrophe(controller, pass);
            case Ff7BattlePrimaryCatastropheBeam beam:
                return AdvanceCatastropheBeam(beam, pass);
            case Ff7BattlePrimaryCatastropheLayer layer:
                return AdvanceCatastropheLayer(layer, pass);
            case Ff7BattlePrimaryCatastropheSpark spark:
                if (spark.Age == 6)
                {
                    return null;
                }
                int phase = spark.Age % 3 * 4096 / 3;
                int start = spark.Age < 3 ? 0 : 4096 - phase;
                int end = spark.Age < 3 ? phase : 4096;
                Ff7BattleParticlePoint a = new((short)spark.X, (short)(spark.Start + (spark.Length * start >> 12)), 0);
                Ff7BattleParticlePoint b = new((short)spark.X, (short)(spark.Start + (spark.Length * end >> 12)), 0);
                Ff7BattlePrimaryCatastropheBeam active = (Ff7BattlePrimaryCatastropheBeam)pass.Slots[spark.BeamSlot]!;
                Ff7BattlePrimaryCatastropheController source = (Ff7BattlePrimaryCatastropheController)pass.Slots[active.Controller]!;
                pass.Emit(new Ff7BattlePrimaryCatastropheDraw(6, source.Muzzle!, active.Width, Axis: active.Axis, Length: active.Length, A: a, B: b));
                return spark with { Age = spark.Age + 1 };
            default:
                throw new InvalidDataException("FFVII Catastrophe has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceCatastrophe(Ff7BattlePrimaryCatastropheController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int source = controller.Source;
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleBraverPoint root = Ff7BattleBraverPoint.At(context.ActorRoot!(source));
        Ff7BattleBraverPoint? muzzle = controller.Muzzle!;
        if (age == 0)
        {
            pass.StageRed = 64;
            pass.StageGreen = 16;
            pass.StageBlue = 0;
            pass.FadeTo(1280, 10);
        }
        if (age is 30 or 208)
        {
            pass.PositionedSounds.Add(new((ushort)(age == 30 ? 396 : 56), -1, 64, Point: root));
        }
        if (age is >= 30 and <= 64 or >= 83 and < 198)
        {
            Func<int, Vector3, Vector3> weapon = context.WeaponPoint ?? throw new InvalidOperationException("FFVII Catastrophe requires the source weapon matrix.");
            muzzle = Ff7BattleBraverPoint.At(weapon(source, new(0, 0, -150)));
            if (age <= 64)
            {
                EmitCatastropheCharge(pass, controller, muzzle);
            }
            if (age == 83)
            {
                pass.Allocate(new Ff7BattlePrimaryCatastropheBeam(pass.Cursor) { Owner = controller.Owner });
                pass.Allocate(new Ff7BattlePrimaryCatastropheLayer(1, muzzle) { Owner = controller.Owner });
                pass.PositionedSounds.Add(new(386, -1, 64, Point: muzzle));
            }
        }
        if (age is >= 53 and <= 62 or >= 197 and <= 207)
        {
            int time = age < 197 ? age - 53 : age - 197;
            short height = (short)(time * time * 100 - (age < 197 ? 2000 * time : 10000));
            pass.WriteActorModel(new(source, WorldY: height));
            root = root with { Y = height };
        }
        if (age is >= 53 and <= 56 or >= 207 and <= 210)
        {
            Func<int> random = context.NextCrt;
            for (int i = 0; i < 2; i++)
            {
                Ff7BattleBraverPoint dust = new((short)(root.X + random() % 1000 - 500), (short)(root.Y + 100), (short)(root.Z + random() % 1000 - 500));
                short scale = (short)(4096 + random() % 2048);
                pass.SecondaryCallbacks.Add(new Ff7BattleGunDustCallback(dust, scale, scale));
            }
        }
        if (age is >= 102 and <= 183 && (age - 102) % 9 == 0)
        {
            pass.TargetReactions.Add(controller.Rows[(age - 102) / 9]);
        }
        if (age is >= 198 and < 208)
        {
            if (age == 202)
            {
                pass.StageTransparency = 0;
            }
            int level = age < 202 ? Math.Min(65535, (age - 197) * 16384) : 65535 - (age - 202) * 13107;
            if (level > 0)
            {
                pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(level >> 8)));
            }
        }
        if (age == 218)
        {
            pass.ReleaseSound(396, 15);
            pass.ReleaseSound(386, 15);
            pass.ReleaseSound(56, 15);
            return null;
        }
        return controller with { Age = age + 1, Muzzle = muzzle };
    }

    private static void EmitCatastropheCharge(PrimaryPass pass, Ff7BattlePrimaryCatastropheController controller, Ff7BattleBraverPoint muzzle)
    {
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleBraverPoint previous = controller.Age == 30 ? muzzle : controller.Muzzle!;
        for (int i = 0; i < 4; i++)
        {
            Ff7BattleBraverPoint point = new(Mix(muzzle.X, previous.X), Mix(muzzle.Y, previous.Y), Mix(muzzle.Z, previous.Z));
            int speed = 50 + random() % 100;
            Ff7BattleBraverPoint velocity = CatastropheRadial(random() & 4095, speed);
            pass.Allocate(new Ff7BattlePrimaryCatastropheLayer(5, point, 2048 + random() % 2048, velocity) { Owner = controller.Owner });

            short Mix(short current, short prior) => (short)((current * (4 - i) + prior * i) >> 2);
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceCatastropheLayer(Ff7BattlePrimaryCatastropheLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        int resource = layer.Resource;
        Ff7BattleBraverPoint position = layer.Position;
        Ff7BattleBraverPoint? velocity = layer.Velocity;
        if (resource == 1)
        {
            if (age == 8)
            {
                return null;
            }
            int scale = Math.Min(3, age) * 8192 / 3;
            byte weight = Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - 3) * 4096 / 5));
            pass.Emit(new Ff7BattlePrimaryCatastropheDraw(1, position, scale, Weight: weight));
        }
        else if (resource == 2)
        {
            int source = layer.Source;
            Func<int, Vector3, Vector3> weapon = pass.Context!.WeaponPoint!;
            Vector3 origin = weapon(source, Vector3.Zero);
            Ff7BattleSearchScopeBasis basis = new(Axis(Vector3.UnitX), Axis(Vector3.UnitY), Axis(Vector3.UnitZ));
            int phase = age * 4096 / 10;
            Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(weapon(source, new(0, 0, -150)));
            pass.Emit(new Ff7BattlePrimaryCatastropheDraw(2, point, 3 * phase, Weight: Ff7BattleStageFade.Alpha((short)phase), Basis: basis));
            if (age == 9)
            {
                return null;
            }

            Ff7BattleBraverPoint Axis(Vector3 direction) => Ff7BattleBraverPoint.At(weapon(source, direction * 4096) - origin);
        }
        else
        {
            pass.Emit(new Ff7BattlePrimaryCatastropheDraw(resource, position, layer.Scale, age));
            if (age == (resource == 4 ? 7 : 11))
            {
                return null;
            }
            if (velocity is not null)
            {
                position = Ff7BattleEffectMatrix.Add(position, velocity);
            }
            if (resource == 5 && velocity is not null)
            {
                velocity = new((short)(velocity.X * 5 >> 3), (short)((velocity.Y * 5 >> 3) - 10), (short)(velocity.Z * 5 >> 3));
            }
        }
        return layer with { Age = age + 1, Position = position, Velocity = velocity };
    }

    private static Ff7BattleBraverPoint CatastropheRadial(int angle, int radius)
    {
        return new((short)(SilkSine(angle) * radius >> 12), 0, (short)(SilkSine(angle + 1024) * radius >> 12));
    }

    private static Ff7BattlePrimaryCallback? AdvanceCatastropheBeam(Ff7BattlePrimaryCatastropheBeam beam, PrimaryPass pass)
    {
        int age = beam.Age;
        if (age == 115)
        {
            return null;
        }
        Ff7BattlePrimaryCatastropheController controller = (Ff7BattlePrimaryCatastropheController)pass.Slots[beam.Controller]!;
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int> random = context.NextCrt;
        Ff7BattleBraverPoint muzzle = controller.Muzzle!;
        Ff7BattleBraverPoint axis;
        int width = 3328;
        int length = 3328;
        if (age < 15)
        {
            if (age % 5 == 0)
            {
                pass.Allocate(new Ff7BattlePrimaryCatastropheLayer(2, muzzle, Source: controller.Source) { Owner = beam.Owner });
            }
            Vector3 end = context.WeaponPoint!(controller.Source, new(0, 0, -4246));
            axis = Ff7BattleBraverPoint.At(end - muzzle.Position);
            width = age * 3328 / 15;
        }
        else
        {
            beam = MoveCatastropheBeam(beam, controller.Targets, context);
            Vector3 delta = beam.Position!.Position - muzzle.Position;
            axis = Ff7BattleSearchScopeEffect.Normalize(delta);
            length = (int)Math.Sqrt(delta.LengthSquared()) * 4096 / 12500;
            for (int i = 0; i < 3; i++)
            {
                Ff7BattleBraverPoint radial = CatastropheRadial(i * 4096 / 3 + random() % 1365, 1000);
                pass.Allocate(new Ff7BattlePrimaryCatastropheLayer(4, Ff7BattleEffectMatrix.Add(beam.Position, radial), 20480) { Owner = beam.Owner });
            }
            for (int i = 0; i < 2; i++)
            {
                Ff7BattleBraverPoint radial = CatastropheRadial(i * 2048 + random() % 2048, 500 + random() % 700);
                int scale = 16384 + random() % 8192;
                Ff7BattleBraverPoint velocity = new(0, (short)(-50 - random() % 50), 0);
                pass.Allocate(new Ff7BattlePrimaryCatastropheLayer(3, Ff7BattleEffectMatrix.Add(beam.Position, radial), scale, velocity) { Owner = beam.Owner });
            }
        }
        pass.Emit(new Ff7BattlePrimaryCatastropheDraw(0, muzzle, width, Axis: axis, Length: length));
        if (age < 108)
        {
            for (int i = 0; i < 5; i++)
            {
                int x = random() % 3000 - 1500;
                int size = 500 + random() % 1500;
                int start = 1000 + random() % (11500 - size);
                pass.Allocate(new Ff7BattlePrimaryCatastropheSpark(pass.Cursor, x, start, size) { Owner = beam.Owner });
            }
        }
        return beam with { Age = age + 1, Axis = axis, Width = width, Length = length };
    }

    private static Ff7BattlePrimaryCatastropheBeam MoveCatastropheBeam(Ff7BattlePrimaryCatastropheBeam beam, ushort targets, Ff7BattlePrimaryContext context)
    {
        int period = 90 / BitOperations.PopCount(targets);
        int first = period / 2;
        int second = period - first;
        int next = beam.NextTarget;
        int remaining = beam.Remaining;
        int speed = beam.Speed;
        Ff7BattleBraverPoint position = beam.Position!;
        Ff7BattleBraverPoint direction = beam.Direction!;
        if (remaining == 0)
        {
            if (next == 0)
            {
                next = BitOperations.TrailingZeroCount(targets);
                Ff7BattleBraverPoint start = Joint(next);
                position = new((short)(start.X + context.NextCrt() % 2000 - 1000), 0, (short)(start.Z + context.NextCrt() % 2000 - 1000));
            }
            (direction, speed) = Aim(next, first, position);
            uint mask = (uint)targets & (uint)(-2 << next);
            next = mask == 0 ? -1 : BitOperations.TrailingZeroCount(mask);
            remaining = period;
        }
        int step = speed;
        Ff7BattleBraverPoint move = direction;
        if (remaining <= second)
        {
            if (next == -1)
            {
                remaining++;
            }
            else
            {
                (Ff7BattleBraverPoint outgoing, int outgoingSpeed) = Aim(next, second, position);
                int phase = remaining * 4096 / second;
                int weight = (SilkSine(phase / 4) * 48 + phase * 208) >> 8;
                move = new((short)Mix(direction.X, outgoing.X), 0, (short)Mix(direction.Z, outgoing.Z));
                step = Mix(speed, outgoingSpeed);

                int Mix(int a, int b) => (a * weight + b * (4096 - weight)) >> 12;
            }
        }
        position = new((short)(position.X + (move.X * step >> 12)), 0, (short)(position.Z + (move.Z * step >> 12)));
        return beam with { Position = position, Remaining = remaining - 1, NextTarget = next, Direction = direction, Speed = speed };

        Ff7BattleBraverPoint Joint(int slot) => Ff7BattleBraverPoint.At(context.JointPoint!(slot, 0)) with { Y = 0 };

        (Ff7BattleBraverPoint, int) Aim(int slot, int ticks, Ff7BattleBraverPoint current)
        {
            Vector3 delta = Joint(slot).Position - current.Position;
            return (Ff7BattleSearchScopeEffect.Normalize(delta), (int)Math.Sqrt(delta.LengthSquared()) / ticks);
        }
    }
}
