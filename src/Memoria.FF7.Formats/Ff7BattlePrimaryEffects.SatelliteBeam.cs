using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleSatelliteBeamPart
{
    Scan,
    Acquire,
    Cross,
    Site,
    Lock,
    Group,
    Scatter,
    Strike,
    Beam,
    Flash,
    Shell,
    Rings,
    Ring
}

public sealed record Ff7BattlePrimarySatelliteBeamController(ushort Targets, Ff7BattleBraverPoint Center, short Pitch) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart Part, Ff7BattleBraverPoint Position, int Start = 0, int Value = 0, int Pitch = 0, Ff7BattleBraverPoint? Destination = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySatelliteBeamRock(Ff7BattleBraverPoint Position, Ff7BattleParticlePoint Velocity, short SpinX, short SpinY) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySatelliteBeamDraw(int Resource, Ff7BattleBraverPoint Position, int Scale = 4096, byte Weight = 255, int OffsetX = 0, int OffsetY = 0, int Frame = 0, BattleRotationWords Rotation = default) : Ff7BattlePrimaryDraw
{
    public Matrix4x4 RockAxes() => Ff7BattleEffectMatrix.ScaledYxzMatrix(Rotation, 4096);
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleSatelliteBeam(Ff7BattlePrimaryState state, int source, ushort targets, Vector3 center, short yaw)
    {
        ValidateTargets(targets);
        if ((uint)source >= 10)
        {
            throw new InvalidDataException("FFVII Satellite Beam requires a source actor.");
        }
        short pitch = yaw + 1024 >= 2048 ? (short)256 : (short)-256;
        return Schedule(state, new Ff7BattlePrimarySatelliteBeamController(targets, Ff7BattleBraverPoint.At(center), pitch));
    }

    private static Ff7BattlePrimaryCallback? ExecuteSatelliteBeam(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimarySatelliteBeamController controller:
                if (age == 18)
                {
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Scan, controller.Center, Value: controller.Targets) { Owner = controller.Owner });
                    pass.PositionedSounds.Add(new(582, -1, 64));
                }
                if (age == 90)
                {
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Group, controller.Center, Value: controller.Targets, Pitch: controller.Pitch) { Owner = controller.Owner });
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Scatter, controller.Center, Pitch: controller.Pitch) { Owner = controller.Owner });
                    return null;
                }
                return controller with { Age = age + 1 };
            case Ff7BattlePrimarySatelliteBeamLayer layer:
                return AdvanceSatelliteBeamLayer(layer, pass);
            case Ff7BattlePrimarySatelliteBeamRock rock:
                if (age == 15)
                {
                    return null;
                }
                BattleRotationWords angles = new((short)(rock.SpinX * age), (short)(rock.SpinY * age), 0);
                Ff7BattleBraverPoint p = rock.Position;
                Ff7BattleParticlePoint v = rock.Velocity;
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(5, p, Weight: ExpandEffectBrightness(128 - Math.Max(0, age - 10) * 128 / 5), Rotation: angles));
                return rock with
                {
                    Age = age + 1,
                    Position = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z)),
                    Velocity = new((short)(v.X * 15 >> 4), (short)((v.Y * 15 >> 4) + 60), (short)(v.Z * 15 >> 4))
                };
            default:
                throw new InvalidDataException("FFVII Satellite Beam has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceSatelliteBeamLayer(Ff7BattlePrimarySatelliteBeamLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        Ff7BattleBraverPoint point = layer.Position;
        int owner = layer.Owner;
        Ff7BattlePrimaryContext context = pass.Context!;
        switch (layer.Part)
        {
            case Ff7BattleSatelliteBeamPart.Scan:
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(-1, point));
                if (layer.Value != 0 && age % 5 == 0)
                {
                    int slot = BitOperations.TrailingZeroCount((uint)layer.Value);
                    Ff7BattleBraverPoint target = Ff7BattleBraverPoint.At(context.JointPoint!(slot, 0));
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Acquire, target, age) { Owner = owner });
                    return layer with { Value = layer.Value & ~(1 << slot), Age = age + 1 };
                }
                return age == 65 ? null : layer with { Age = age + 1 };
            case Ff7BattleSatelliteBeamPart.Acquire:
                if (age == 0)
                {
                    BattleCameraBasis camera = BattleCameraBasis.Create(context.CurrentCamera!());
                    Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(camera.Position + camera.Forward * 5000);
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Cross, start, layer.Start, Destination: point) { Owner = owner });
                }
                if (age == 5)
                {
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Site, point, layer.Start + age) { Owner = owner });
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Lock, point, layer.Start + age, 80 + context.NextCrt() % 40, 60 + context.NextCrt() % 30) { Owner = owner });
                    return null;
                }
                break;
            case Ff7BattleSatelliteBeamPart.Cross:
                if (layer.Start + age >= 65)
                {
                    return null;
                }
                Ff7BattleBraverPoint dest = layer.Destination!;
                int alpha = Math.Min(5, age) * 4096 / 5;
                Ff7BattleBraverPoint current = age >= 5 ? dest : new(Move(point.X, dest.X), Move(point.Y, dest.Y), Move(point.Z, dest.Z));
                int span = 640 - 624 * Math.Clamp(age - 5, 0, 5) / 5;
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(-2, current, span));
                return layer with { Age = age + 1, Position = current };

                short Move(short start, short end) => (short)((end * alpha + start * (4096 - alpha)) >> 12);
            case Ff7BattleSatelliteBeamPart.Site:
                if (layer.Start + age >= 65)
                {
                    return null;
                }
                if (age is not (8 or 10 or 12))
                {
                    int distance = Math.Max(0, 5 - age);
                    for (int i = 0; i < 4; i++)
                    {
                        int flags = i ^ (i >> 1);
                        int dx = (flags & 1) == 0 ? 16 : -16;
                        int dy = (flags & 2) == 0 ? -12 : 12;
                        pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(0, point, 512, OffsetX: dx * distance, OffsetY: dy * distance, Frame: flags));
                    }
                }
                break;
            case Ff7BattleSatelliteBeamPart.Lock:
                if (layer.Start + age >= 65)
                {
                    return null;
                }
                int t = Math.Min(5, age);
                int x = layer.Value - layer.Value * t / 5 - (SilkSine(t * 2048 / 5) * 50 >> 12);
                int y = layer.Pitch - layer.Pitch * t / 5;
                int size = 4096 - t * 2048 / 5;
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(4, point, size, OffsetX: x, OffsetY: y));
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(4, point, size, OffsetX: -x, OffsetY: -y, Frame: 1));
                break;
            case Ff7BattleSatelliteBeamPart.Group:
                if (age % 5 == 0)
                {
                    int target = 4 + age / 5;
                    bool selected = (layer.Value & (1 << target)) != 0;
                    Ff7BattleBraverPoint impact = selected ? Ff7BattleBraverPoint.At(context.JointPoint!(target, 0)) with { Y = 0 } : ScatterSatelliteBeam(point, context.NextCrt);
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Strike, impact, Value: selected ? target : -1, Pitch: layer.Pitch) { Owner = owner });
                }
                if (age == 25)
                {
                    return null;
                }
                break;
            case Ff7BattleSatelliteBeamPart.Scatter:
                if (age % 3 == 0)
                {
                    Ff7BattleBraverPoint scattered = ScatterSatelliteBeam(point, context.NextCrt);
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Beam, scattered, Value: 512, Pitch: layer.Pitch) { Owner = owner });
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Flash, scattered, Value: 2048) { Owner = owner });
                }
                if (age == 32)
                {
                    return null;
                }
                break;
            case Ff7BattleSatelliteBeamPart.Strike:
                if (age == 0)
                {
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Beam, point, Value: 2048, Pitch: layer.Pitch) { Owner = owner });
                    break;
                }
                pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Shell, point) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Rings, point) { Owner = owner });
                Func<int> random = context.NextCrt;
                for (int i = 0; i < 15; i++)
                {
                    BattleRotationWords angles = new(0, (short)(random() & 4095), (short)(-512 - (random() & 511)));
                    Ff7BattleBraverPoint v = Ff7BattleEffectMatrix.Transform(new((short)(500 + random() % 300), 0, 0), Ff7BattleEffectMatrix.RotateYxz(angles));
                    pass.Allocate(new Ff7BattlePrimarySatelliteBeamRock(point, new(v.X, v.Y, v.Z), (short)(random() & 63), (short)(random() & 63)) { Owner = owner });
                }
                pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Flash, point, Value: 8192) { Owner = owner });
                if (layer.Value != -1)
                {
                    pass.Contact(layer.Value);
                }
                return null;
            case Ff7BattleSatelliteBeamPart.Beam:
                int hold = layer.Value == 512 ? 5 : 10;
                if (age == hold + 5)
                {
                    return null;
                }
                int width = layer.Value - layer.Value * Math.Max(0, age - hold) / 5;
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(1, point, width, OffsetX: layer.Value == 512 ? -300 : -1000, Rotation: new((short)layer.Pitch, 0, 0)));
                break;
            case Ff7BattleSatelliteBeamPart.Flash:
                int phase = age * 4096 / 10;
                int scale = layer.Value * (512 + (3584 * phase >> 12)) >> 12;
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(8, point, scale, ExpandEffectBrightness(128 + (-128 * phase >> 12))));
                if (age == 9)
                {
                    return null;
                }
                break;
            case Ff7BattleSatelliteBeamPart.Shell:
                if (age == 20)
                {
                    return null;
                }
                byte weight = Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - 5) * 4096 / 15));
                int radius = age * 4096 / 20;
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(7, point, radius, weight));
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(6, point, radius, weight));
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(2, point, radius * 2, weight));
                break;
            case Ff7BattleSatelliteBeamPart.Rings:
                pass.Allocate(new Ff7BattlePrimarySatelliteBeamLayer(Ff7BattleSatelliteBeamPart.Ring, point with { Y = (short)(-100 * age) }, Value: 1024 + age * 3072 / 13) { Owner = owner, Age = Math.Max(0, age - 10) });
                if (age == 12)
                {
                    return null;
                }
                break;
            case Ff7BattleSatelliteBeamPart.Ring:
                pass.Emit(new Ff7BattlePrimarySatelliteBeamDraw(3, point, layer.Value, Ff7BattleStageFade.Alpha((short)(age * 4096 / 3))));
                if (age == 2)
                {
                    return null;
                }
                break;
            default:
                throw new InvalidDataException("FFVII Satellite Beam has an unknown layer.");
        }
        return layer with { Age = age + 1 };
    }

    private static Ff7BattleBraverPoint ScatterSatelliteBeam(Ff7BattleBraverPoint center, Func<int> random)
    {
        return new((short)(center.X + random() % 6000 - 3000), 0, (short)(center.Z + random() % 6000 - 3000));
    }
}
