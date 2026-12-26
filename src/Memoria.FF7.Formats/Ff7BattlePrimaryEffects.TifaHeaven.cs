using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryTifaCharge(int ControllerSlot, int Scale = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTifaStreak(int ControllerSlot, Ff7BattleHomingVector Position, int Length, int Decay, int Speed, int Green, int Distance = 10000) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTifaRock(int Resource, Ff7BattleBraverPoint Position, int Velocity, int Gravity, int Scale, int Yaw, int Pitch, int Roll, int PitchStep, int RollStep, int Lifetime, Ff7BattleTifaArena Arena) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTifaChargeDraw(Ff7BattleBraverPoint Position, int Scale, int Fade, Ff7BattleTifaArena? Arena = null) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTifaStreakDraw(Ff7BattleHomingVector Start, Ff7BattleHomingVector End, int Green) : Ff7BattlePrimaryDraw;

public sealed record Ff7BattleTifaArena(int X, int Z, int Divisor, bool Reverse);

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryTifaController? AdvanceFinalHeaven(Ff7BattlePrimaryTifaController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int source = controller.Source;
        int target = controller.Target;
        int owner = controller.Owner;
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int> random = context.NextCrt;
        var hand = Ff7BattleBraverPoint.At(context.ActorPoint(source, 32, new(0, 0, -180)));
        controller = controller with { Hand = hand };
        if (age < 16)
        {
            pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
        }
        pass.StageTransparency = (short)(age < 16 ? age << 7 : age < 117 ? 2048 : 2048 - ((age - 117) << 8));
        if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryTifaCharge(pass.Cursor) { Owner = owner });
        }
        if (age == 12)
        {
            pass.PositionedSounds.Add(new(577, -1, 64, Point: hand));
        }
        if (age is >= 12 and <= 61)
        {
            int occupied = 0;
            foreach (var slot in pass.Slots)
            {
                if (slot != null)
                {
                    occupied++;
                }
            }
            for (int i = 0; i < 6 && occupied + i < 90; i++)
            {
                var direction = TifaDirection(random);
                var position = new Ff7BattleHomingVector(hand.X, hand.Y, hand.Z).Move(direction, age * 9 + random() % 240 + 350);
                int length = random() % 100 + 210;
                int decay = age / 2 + random() % 16 + 16;
                int speed = age / 2 + random() % 26 + 22;
                int green = age / 2 + random() % 56 + 10;
                pass.Allocate(new Ff7BattlePrimaryTifaStreak(pass.Cursor, position, length, decay, speed, green) { Owner = owner });
            }
        }
        if (age == 68)
        {
            var targetPoint = Ff7BattleBraverPoint.At(context.JointPoint!(target, 0));
            int radius = Math.Clamp(context.UnscaledRadius(target) + 300, 1000, 1900);
            bool reverse = ((context.ActorRotation(source).Y + 2048) & 4095) != 0;
            Ff7BattleTifaArena arena = new(targetPoint.X, targetPoint.Z, radius * 2 / 128, reverse);
            var origin = Ff7BattleBraverPoint.At(context.JointPoint(source, 0));
            controller = controller with
            {
                Anchor = targetPoint,
                Radius = radius + (radius >> 1),
                Arena = arena,
                StepX = (targetPoint.X - origin.X) / 3,
                StepZ = (targetPoint.Z - origin.Z) / 3
            };
        }
        if (age is >= 68 and <= 70)
        {
            controller = controller with { ArcOrigin = new(hand.X, hand.Y, hand.Z) };
            for (int i = 0; i < 7; i++)
            {
                LaunchTifaArc(pass, hand, pass.Cursor);
            }
        }
        if (age == 85)
        {
            int scale = controller.Radius * 3 * 4096 / 1000;
            pass.Allocate(new Ff7BattlePrimaryTifaModel(5, controller.Anchor!, scale, Lifetime: 2) { Owner = owner });
        }
        if (age == 89)
        {
            var anchor = controller.Anchor!;
            int size = controller.Radius * 4096 / 1430 / 3;
            pass.Allocate(new Ff7BattlePrimaryTifaModel(11, anchor with { Y = 0 }, size, size, 18, 12, 6, Yaw: random() % 4096) { Owner = owner });
            for (int i = 0; i < 3; i++)
            {
                int spread = random() % 100;
                int distance = controller.Radius + i * (100 + spread) + 100 + random() % 200;
                int step = distance * 4096 / 1250 / 3;
                short y = (short)(-i * (700 + spread * 4) - 500 - random() % 650);
                int yaw = random() % 4096;
                int spin = random() % 64 + 46;
                pass.Allocate(new Ff7BattlePrimaryTifaModel(12, anchor with { Y = y }, step, step, 18, 12, 6, 2293, Yaw: yaw, Spin: spin) { Owner = owner });
            }
            pass.PositionedSounds.Add(new(374, -1, 64, Point: anchor));
        }
        if (age is >= 89 and <= 94)
        {
            for (int i = 0; i < 12; i++)
            {
                LaunchTifaRock(controller, pass);
            }
        }
        if (age == 89)
        {
            controller = StartTifaThrow(controller, pass);
        }
        if (age is 11 or 69 or >= 82 and <= 87)
        {
            LaunchFootDust(pass, source);
        }
        if (age is >= 84 and <= 86)
        {
            Vector3 position = context.ActorRoot!(source);
            pass.WriteActorModel(new(source, WorldX: (short)(position.X + controller.StepX), WorldZ: (short)(position.Z + controller.StepZ)));
        }
        if (age == 82)
        {
            pass.Allocate(new Ff7BattlePrimaryTifaTrail(source, 6, [], []) { Owner = owner });
        }
        if (age == 125)
        {
            pass.ClearCameraActiveAction = true;
            return null;
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryTifaController FinalHeavenAt(PrimaryPass pass, int slot)
    {
        return pass.Slots[slot] as Ff7BattlePrimaryTifaController ?? throw new InvalidDataException("Final Heaven lost its hand position.");
    }

    private static Ff7BattlePrimaryTifaCharge? AdvanceTifaCharge(Ff7BattlePrimaryTifaCharge charge, PrimaryPass pass)
    {
        int age = charge.Age;
        int scale = charge.Scale;
        if (age >= 12)
        {
            var controller = FinalHeavenAt(pass, charge.ControllerSlot);
            pass.Emit(new Ff7BattlePrimaryTifaChargeDraw(controller.Hand!, scale, Math.Max(0, age - 84) << 10, controller.Arena));
            if (age < 18)
            {
                scale += 150;
            }
            else if (age < 68)
            {
                scale += Ff7BattleSearchScopeEffect.Sine(380 * (age - 18)) * 240 >> 12;
            }
            else
            {
                scale = Math.Max(0, scale - (scale >> 3));
            }
        }
        return age == 88 ? null : charge with { Age = age + 1, Scale = scale };
    }

    private static Ff7BattlePrimaryTifaStreak? AdvanceTifaStreak(Ff7BattlePrimaryTifaStreak line, PrimaryPass pass)
    {
        var hand = FinalHeavenAt(pass, line.ControllerSlot).Hand!;
        var direction = Ff7BattleHomingVector.Between(line.Position, new(hand.X, hand.Y, hand.Z), out int squared);
        int distance = (int)Math.Sqrt(squared);
        pass.Emit(new Ff7BattlePrimaryTifaStreakDraw(line.Position, line.Position.Move(direction, -line.Length), line.Green + 56));
        if (distance < 60 || distance > line.Distance || line.Length < 0)
        {
            return null;
        }
        return line with
        {
            Age = line.Age + 1,
            Position = line.Position.Move(direction, line.Speed),
            Length = line.Length - line.Decay,
            Decay = line.Decay + (line.Decay >> 3),
            Green = line.Green + 1,
            Distance = distance
        };
    }

    private static Ff7BattlePrimaryTifaTrail? AdvanceTifaHandTrail(Ff7BattlePrimaryTifaTrail trail, PrimaryPass pass)
    {
        if (trail.Age < 10)
        {
            trail = trail with { Outer = trail.Outer.Add(Joint(-170, 0)), Inner = trail.Inner.Add(Joint(-110, -120)) };
        }
        if (trail.Age > 0)
        {
            pass.Emit(new Ff7BattlePrimaryTifaTrailDraw(trail.Outer, trail.Inner, trail.Start));
        }
        int start = trail.Start + (trail.Age >= 10 ? 1 : 0);
        return trail.Age == 18 ? null : trail with { Age = trail.Age + 1, Start = start };

        Ff7BattleHomingVector Joint(int x, int y)
        {
            Vector3 p = pass.Context!.ActorPoint(trail.Source, 32, new(x, y, -130));
            return new((short)p.X, (short)p.Y, (short)p.Z);
        }
    }

    private static Ff7BattlePrimaryTifaArc? AdvanceTifaHeavenArc(Ff7BattlePrimaryTifaArc arc, PrimaryPass pass)
    {
        int age = arc.Age;
        var origin = FinalHeavenAt(pass, arc.ControllerSlot).ArcOrigin;
        var a = origin.Move(arc.Direction, arc.Speed);
        var b = a.Move(arc.Normal, arc.Width * (age <= 5 ? age + 1 : 11 - age));
        pass.Emit(new Ff7BattlePrimaryTifaArcDraw(origin, a, b));
        var normal = arc.Normal.Turn(arc.Direction, 30 + pass.Context!.NextCrt() % 60);
        var direction = Ff7BattleHomingVector.Between(origin, a.Move(normal, arc.Drift), out _);
        return age == 10 ? null : arc with { Age = age + 1, Direction = direction, Normal = normal };
    }

    private static void LaunchTifaRock(Ff7BattlePrimaryTifaController controller, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        int radius = controller.Radius + (controller.Radius >> 1);
        var origin = controller.Anchor!;
        int kind = random() % 3;
        short x = (short)(origin.X + random() % (radius * 2) - radius);
        short y = (short)(origin.Y - 450 - random() % (radius >> 2));
        short z = (short)(origin.Z + random() % (radius * 2) - radius);
        int velocity = -380 - random() % 240;
        int gravity = 24 + random() % 16;
        int angle = random() % 4096;
        int pitchStep = 96 + random() % 180;
        int rollStep = 78 + random() % 200;
        ReadOnlySpan<int> original = [600, 550, 750];
        ReadOnlySpan<int> desired = [400, 350, 550];
        int scale = desired[kind] * 4096 / original[kind] * (1280 + random() % 1600) >> 12;
        int life = 12 + random() % 10;
        pass.Allocate(new Ff7BattlePrimaryTifaRock(13 + kind, new(x, y, z), velocity, gravity, scale, angle, angle, angle, pitchStep, rollStep, life, controller.Arena!) { Owner = controller.Owner });
    }

    private static Ff7BattlePrimaryTifaRock? AdvanceTifaRock(Ff7BattlePrimaryTifaRock rock, PrimaryPass pass)
    {
        var rotation = Ff7BattleEffectMatrix.RotateXyz(new((short)rock.Pitch, 0, (short)rock.Roll));
        var basis = Ff7BattleEffectMatrix.Scale(rotation, rock.Scale, rock.Scale, rock.Scale);
        pass.Emit(new Ff7BattlePrimaryTifaModelDraw(rock.Resource, rock.Position, rock.Scale, basis, Arena: rock.Arena));
        var ground = Ff7BattleEffectMatrix.RotateXyz(new(0, (short)rock.Yaw, 0));
        int scale = rock.Scale - rock.Scale / 4 * Math.Max(0, rock.Age - rock.Lifetime + 4);
        var shadow = Ff7BattleEffectMatrix.Scale(ground, scale, 0, scale);
        pass.Emit(new Ff7BattlePrimaryTifaModelDraw(rock.Resource, rock.Position with { Y = 0 }, scale, shadow, Weight: 0, Shadow: true));
        if (rock.Age >= rock.Lifetime || rock.Position.Y > 0)
        {
            return null;
        }
        return rock with
        {
            Age = rock.Age + 1,
            Position = rock.Position with { Y = (short)(rock.Position.Y + rock.Velocity) },
            Velocity = (short)(rock.Velocity + rock.Gravity),
            Gravity = rock.Gravity + (rock.Gravity >> 4),
            Pitch = (short)(rock.Pitch + rock.PitchStep),
            Roll = (short)(rock.Roll + rock.RollStep)
        };
    }

    private static Ff7BattlePrimaryTifaThrow? AdvanceTifaFinalThrow(Ff7BattlePrimaryTifaThrow motion, PrimaryPass pass)
    {
        int age = motion.Age;
        if (age == 0)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            var joint = Ff7BattleBraverPoint.At(context.JointPoint!(motion.Target, 0));
            Func<int> random = context.NextCrt;
            var step = new Ff7BattleHomingVector(168 + random() % 180, -650, 150 + random() % 208);
            step = step with { Y = step.Y - random() % 100 };
            WriteTifaGroup(pass, motion, motion.Root);
            return motion with
            {
                Age = 1,
                Axis = step,
                Anchor = joint,
                Step = 38 + random() % 14,
                Minimum = pass.TifaLandingHeight,
                SourceHeight = (short)motion.Root.Y
            };
        }
        if (age == 31)
        {
            WriteTifaGroup(pass, motion, motion.Root, restore: true);
            return null;
        }
        var delta = motion.Axis;
        short height = (short)(motion.SourceHeight + delta.Y);
        var rotation = motion.Rotation with { X = (short)(motion.Rotation.X + delta.X), Z = (short)(motion.Rotation.Z + delta.Z) };
        var current = motion.Current;
        if (delta.X != 0 && height < motion.Root.Y)
        {
            var center = motion.Anchor!;
            Ff7BattleBraverPoint offset = new((short)(center.X - motion.Root.X), (short)(center.Y - motion.Root.Y), (short)(center.Z - motion.Root.Z));
            var pivot = Ff7BattleEffectMatrix.Transform(offset, Ff7BattleEffectMatrix.RotateYxz(rotation));
            current = new((short)(center.X - pivot.X), (short)(offset.Y - pivot.Y + height - center.Y), (short)(center.Z - pivot.Z));
        }
        else if (delta.X != 0 && delta.Z != 0)
        {
            current = motion.Root with { Y = motion.Minimum };
            rotation = new(2048, (short)((delta.X + delta.Z) * 4), 0);
            delta = default;
            pass.Contact(motion.Target);
        }
        motion = motion with
        {
            Age = age + 1,
            Current = current,
            Rotation = rotation,
            Axis = new(delta.X, (short)(delta.Y + motion.Step), delta.Z < 6 ? delta.Z + 1 : delta.Z),
            SourceHeight = height,
            Step = motion.Step + (motion.Step >> 4)
        };
        WriteTifaGroup(pass, motion, current!);
        return motion;
    }
}
