using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleHomingPart
{
    Trail,
    Missile,
    Explosion
}

public readonly record struct Ff7BattleHomingVector(int X, int Y, int Z)
{
    internal static Ff7BattleHomingVector Direction(int x, int y, int z, out int squared)
    {
        (short nx, short ny, short nz) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(x, y, z), out squared);
        return new(nx, ny, nz);
    }

    public static Ff7BattleHomingVector Between(Ff7BattleHomingVector source, Ff7BattleHomingVector target, out int squared)
    {
        return Direction(target.X - source.X, target.Y - source.Y, target.Z - source.Z, out squared);
    }

    public Ff7BattleHomingVector Move(Ff7BattleHomingVector direction, int distance)
    {
        return new((short)(X + (distance * direction.X >> 12)), (short)(Y + (distance * direction.Y >> 12)), (short)(Z + (distance * direction.Z >> 12)));
    }

    internal Ff7BattleHomingVector Turn(Ff7BattleHomingVector axis, int angle)
    {
        Ff7BattleHomingVector right = Axis(axis, angle, out Ff7BattleHomingVector up, out Ff7BattleHomingVector forward);
        return new((right.X * X + up.X * Y + forward.X * Z) / 4096, (right.Y * X + up.Y * Y + forward.Y * Z) / 4096, (right.Z * X + up.Z * Y + forward.Z * Z) / 4096);
    }

    internal int AngleTo(Ff7BattleHomingVector destination, out Ff7BattleHomingVector axis)
    {
        int dot = (X * destination.X + Y * destination.Y + Z * destination.Z) >> 12;
        int x = (Y * destination.Z - Z * destination.Y) / 4096;
        int y = (Z * destination.X - X * destination.Z) / 4096;
        int z = (X * destination.Y - Y * destination.X) / 4096;
        axis = Direction(x, y, z, out _);
        int magnitude = (int)Math.Sqrt(((x * x + y * y + z * z) >> 12) * 4096);
        return (int)(Math.Atan2(magnitude, dot) * 2048 / Math.PI);
    }

    public static Ff7BattleHomingVector Align(Ff7BattleHomingVector direction, out Ff7BattleHomingVector up, out Ff7BattleHomingVector forward)
    {
        Ff7BattleHomingVector back = new(0, 0, -4096);
        int angle = back.AngleTo(direction, out Ff7BattleHomingVector axis);
        return Axis(axis, angle, out up, out forward);
    }

    private static Ff7BattleHomingVector Axis(Ff7BattleHomingVector axis, int angle, out Ff7BattleHomingVector up, out Ff7BattleHomingVector forward)
    {
        int sine = Ff7BattleSearchScopeEffect.Sine(angle);
        int cosine = (int)(Math.Cos(angle * 0.087890625f * (Math.PI / 180)) * 4096);
        int Diagonal(int component)
        {
            int square = component * component >> 12;
            return square + ((4096 - square) * cosine >> 12);
        }
        int Pair(int a, int b) => (a * b >> 12) * (4096 - cosine) >> 12;
        int sx = axis.X * sine >> 12;
        int sy = axis.Y * sine >> 12;
        int sz = axis.Z * sine >> 12;
        int xy = Pair(axis.X, axis.Y);
        int xz = Pair(axis.X, axis.Z);
        int yz = Pair(axis.Y, axis.Z);
        up = new(xy - sz, Diagonal(axis.Y), yz + sx);
        forward = new(xz + sy, yz - sx, Diagonal(axis.Z));
        return new(Diagonal(axis.X), xy + sz, xz - sy);
    }
}

public readonly record struct Ff7BattleHomingTarget(Ff7BattleHomingVector Center, int Radius);
public sealed record Ff7BattlePrimaryHomingController(bool Laser, int Source, ushort Targets, ImmutableArray<Ff7BattleHomingTarget> Anchors, Ff7BattleHomingTarget Origin = default, int Launched = 0, ulong Order = 0, int Arrivals = 0, int Extensions = 0, int ContactClock = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHomingFlight(bool Laser, int Controller, int Index, bool Audible, int Stage, Ff7BattleHomingTarget Target, Ff7BattleHomingVector Position, Ff7BattleHomingVector StartDirection, Ff7BattleHomingVector Lateral, Ff7BattleHomingVector Velocity, int Speed, int Width, ImmutableArray<Ff7BattleHomingVector> Trail, int Acceleration = 0, int Growth = 0, int Phase = 0, int Period = 0, int Decay = 0, int Distance = 0, int Extension = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHomingImpact(bool Laser, Ff7BattleHomingVector Position, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHomingDraw(bool Laser, Ff7BattleHomingPart Part, ImmutableArray<Ff7BattleHomingVector> Trail, Ff7BattleHomingVector Position = default, int Scale = 0, int Frame = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleHoming(Ff7BattlePrimaryState state, int source, ushort targets, bool laser, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryHomingController(laser, source, targets, []) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteHoming(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryHomingController controller)
        {
            return AdvanceHomingController(controller, pass);
        }
        if (callback is Ff7BattlePrimaryHomingImpact impact)
        {
            int last = impact.Laser ? 17 : 11;
            pass.Emit(new Ff7BattlePrimaryHomingDraw(impact.Laser, Ff7BattleHomingPart.Explosion, [], impact.Position, impact.Scale, Math.Min(impact.Age, impact.Laser ? 16 : 11)));
            return impact.Age == last ? null : impact with { Age = impact.Age + 1 };
        }
        return AdvanceHomingFlight((Ff7BattlePrimaryHomingFlight)callback, pass);
    }

    private static Ff7BattlePrimaryCallback? AdvanceHomingController(Ff7BattlePrimaryHomingController shot, PrimaryPass pass)
    {
        int age = shot.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        if (shot.Anchors.IsEmpty)
        {
            Ff7BattleHomingTarget Anchor(int actor, int bonus, int maximum)
            {
                Vector3 point = context.JointPoint?.Invoke(actor, 0) ?? throw new InvalidOperationException("FFVII homing effects require actor joints.");
                int radius = Math.Min(context.UnscaledRadius(actor) + bonus, maximum);
                return new(new((short)point.X, (short)point.Y, (short)point.Z), radius);
            }

            ushort targets = shot.Laser ? (ushort)(shot.Targets & -shot.Targets) : shot.Targets;
            ImmutableArray<Ff7BattleHomingTarget>.Builder anchors = ImmutableArray.CreateBuilder<Ff7BattleHomingTarget>(BitOperations.PopCount(targets));
            for (int mask = targets; mask != 0; mask &= mask - 1)
            {
                anchors.Add(Anchor(BitOperations.TrailingZeroCount(mask), shot.Laser ? 170 : 140, 1266));
            }
            pass.Allocate(shot with { Targets = targets, Anchors = anchors.MoveToImmutable(), Origin = Anchor(shot.Source, shot.Laser ? 300 : 500, 1900) });
            return null;
        }
        bool contact;
        int launched = shot.Launched;
        int count = shot.Anchors.Length;
        ulong order = shot.Order;
        if (shot.Laser)
        {
            ReadOnlySpan<byte> launches = [1, 1, 1, 2, 3, 3, 5, 6, 8, 9, 10, 11];
            while (launched < launches.Length && age == launches[launched])
            {
                LaunchHoming(shot, launched++, shot.Anchors[0], false, pass);
            }
            contact = shot.Arrivals >= 8;
        }
        else
        {
            if (launched < count * 8)
            {
                if (order == 0)
                {
                    Span<int> indices = stackalloc int[count];
                    for (int i = 0; i < count; i++)
                    {
                        indices[i] = i;
                    }
                    for (int i = 0; i < count - 1; i++)
                    {
                        int swap = i + context.NextCrt() % (count - i);
                        (indices[i], indices[swap]) = (indices[swap], indices[i]);
                    }
                    for (int i = count - 1; i >= 0; i--)
                    {
                        order = order << 4 | (uint)(indices[i] + 1);
                    }
                }
                int index = launched % 28;
                bool free = true;
                if (launched >= 28)
                {
                    foreach (Ff7BattlePrimaryCallback? slot in pass.Slots)
                    {
                        if (slot is Ff7BattlePrimaryHomingFlight flight && flight.Controller == pass.Cursor && flight.Index == index)
                        {
                            free = false;
                            break;
                        }
                    }
                }
                if (free)
                {
                    LaunchHoming(shot, index, shot.Anchors[(int)(order & 15) - 1], launched / count is 0 or 3, pass);
                    order >>= 4;
                    launched++;
                }
            }
            contact = launched == count * 8;
        }

        int clock = shot.ContactClock;
        if (contact)
        {
            if (clock == 15)
            {
                pass.ContactMask(shot.Targets);
            }
            clock++;
        }
        return clock == 20 ? null : shot with { Age = age + 1, Launched = launched, Order = order, ContactClock = clock };
    }

    private static void LaunchHoming(Ff7BattlePrimaryHomingController shot, int index, Ff7BattleHomingTarget target, bool audible, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        int radius = target.Radius;
        int Scatter(int value) => (short)(value + random() % (2 * radius) - radius);
        Ff7BattleHomingVector aim = new(Scatter(target.Center.X), Scatter(target.Center.Y), Scatter(target.Center.Z));
        Ff7BattleHomingVector origin = shot.Origin.Center;
        int x = aim.X - origin.X;
        int y = aim.Y - origin.Y;
        int z = aim.Z - origin.Z;
        Ff7BattleHomingVector direction = Ff7BattleHomingVector.Direction(x, y, z, out _);
        Ff7BattleHomingVector tangent = Ff7BattleHomingVector.Direction(-y - z, x - z, x + y, out _);
        tangent = tangent.Turn(direction, random() & 4095);
        int speed = shot.Origin.Radius / (shot.Laser ? 8 : 10);
        int width = shot.Origin.Radius + (shot.Origin.Radius >> 1);
        pass.Allocate(new Ff7BattlePrimaryHomingFlight(shot.Laser, pass.Cursor, index, audible, 1, new(aim, radius), origin, direction, tangent, default, speed, width, []) { Owner = shot.Owner });
    }

    private static Ff7BattlePrimaryCallback? AdvanceHomingFlight(Ff7BattlePrimaryHomingFlight flight, PrimaryPass pass)
    {
        bool laser = flight.Laser;
        int age = flight.Age;
        int stage = flight.Stage;
        if (stage == 6)
        {
            return null;
        }
        ImmutableArray<Ff7BattleHomingVector> trail = flight.Trail;
        Ff7BattleHomingVector position = flight.Position;
        Ff7BattleHomingVector point = default;
        if (stage == 1)
        {
            position = position.Move(flight.Lateral, flight.Speed);
            int angle = (age + 1) * (laser ? 256 : 170);
            int displacement = Ff7BattleSearchScopeEffect.Sine(angle) * flight.Width >> 12;
            point = position.Move(flight.StartDirection, -displacement);
            if (age == (laser ? 7 : 11))
            {
                stage = 2;
            }
        }
        else if (stage is 2 or 3)
        {
            Func<int> random = pass.Context!.NextCrt;
            if (stage == 2)
            {
                int acceleration = random() % 14 + (laser ? 12 : 16);
                int growth = random() % (laser ? 8 : 12) + (laser ? 8 : 12);
                Ff7BattleHomingVector velocity = Ff7BattleHomingVector.Between(position, flight.Target.Center, out int distance);
                int angle = flight.StartDirection.AngleTo(velocity, out Ff7BattleHomingVector axis);
                Ff7BattleHomingVector lateral = flight.Lateral.Turn(axis, angle);
                int width = 2 * angle + (angle >> 1) + (laser ? random() & 63 : 0);
                int period = 4096 / (10 + (random() & 7));
                int decay = (random() & 7) + (laser ? 4 : 6);
                flight = flight with { Speed = laser ? 507 : 603, Acceleration = acceleration, Width = width, Growth = growth, Velocity = velocity, Lateral = lateral, Phase = period, Period = period, Decay = decay, Distance = distance };
                stage = 3;
            }
            position = position.Move(flight.Velocity, flight.Speed);
            int displacement = Ff7BattleSearchScopeEffect.Sine(flight.Phase) * flight.Width >> 12;
            point = position.Move(flight.Lateral, displacement);
            int extension = flight.Extension;
            int accelerationStep = flight.Acceleration;
            int remaining = flight.Distance;
            if (extension != 0)
            {
                if (++extension == 12)
                {
                    stage = 4;
                }
            }
            else
            {
                Ff7BattleHomingVector.Between(position, flight.Target.Center, out remaining);
                int radius = flight.Target.Radius >> 1;
                if (remaining < radius * radius || remaining > flight.Distance)
                {
                    stage = 4;
                    if (laser && pass.Slots[flight.Controller] is Ff7BattlePrimaryHomingController controller)
                    {
                        bool self = (controller.Targets & 1 << controller.Source) != 0;
                        int extensions = controller.Extensions;
                        if (extensions < 4)
                        {
                            int choice = random() & (self ? 3 : 15);
                            if (self)
                            {
                                extensions = 0;
                            }
                            if (choice == 2)
                            {
                                extensions++;
                                accelerationStep *= 2;
                                extension = 1;
                                stage = 3;
                            }
                        }
                        pass.Slots[flight.Controller] = controller with { Arrivals = controller.Arrivals + 1, Extensions = extensions };
                    }
                }
            }
            flight = flight with { Speed = flight.Speed + flight.Acceleration, Width = flight.Width + flight.Growth, Phase = flight.Phase + flight.Period, Period = flight.Period - flight.Decay, Acceleration = accelerationStep, Extension = extension, Distance = remaining };
        }
        else
        {
            if (stage == 4 && flight.Extension == 0)
            {
                Ff7BattleHomingVector hit = trail[^1];
                int scale = (flight.Target.Radius << 12) / 300;
                pass.Allocate(new Ff7BattlePrimaryHomingImpact(laser, hit, scale) { Owner = flight.Owner });
                bool audible = laser ? pass.Slots[flight.Controller] is Ff7BattlePrimaryHomingController controller && controller.Arrivals % 3 == 1 : flight.Audible;
                if (audible)
                {
                    Ff7BattleBraverPoint origin = laser ? new((short)hit.X, (short)hit.Y, (short)hit.Z) : new(0, 0, 0);
                    pass.PositionedSounds.Add(new(250, -1, 64, Channel: 2, Point: origin));
                }
            }
            trail = trail.RemoveAt(0);
            stage = trail.IsEmpty ? 6 : 5;
        }

        if (flight.Stage < 4)
        {
            int length = Math.Min(trail.Length + 1, laser ? 23 : 5);
            ImmutableArray<Ff7BattleHomingVector>.Builder points = ImmutableArray.CreateBuilder<Ff7BattleHomingVector>(length);
            points.AddRange(trail.AsSpan().Slice(trail.Length - length + 1));
            points.Add(point);
            trail = points.MoveToImmutable();
        }
        if (trail.Length > 1)
        {
            pass.Emit(new Ff7BattlePrimaryHomingDraw(laser, Ff7BattleHomingPart.Trail, trail));
            if (!laser && stage < 4)
            {
                pass.Emit(new Ff7BattlePrimaryHomingDraw(false, Ff7BattleHomingPart.Missile, trail));
            }
        }
        return !laser && age >= 55 ? null : flight with { Age = age + 1, Stage = stage, Position = position, Trail = trail };
    }
}
