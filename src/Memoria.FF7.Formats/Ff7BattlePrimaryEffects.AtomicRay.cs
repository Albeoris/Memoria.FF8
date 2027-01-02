using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleAtomicRayState(int CoreSlot = -1, Ff7BattleSearchScopeBasis? Aim = null, short CoreFade = 0, short CoreFrame = 0, short FloorFade = 0);
public sealed record Ff7BattlePrimaryAtomicRayController(int Target, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAtomicRayLayer(int Resource, Ff7BattleBraverPoint Position, int Phase = 0, int Scale = 4096, int Orbit = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAtomicRayDraw(int Resource, Ff7BattleBraverPoint Position, byte Weight = 255, Ff7BattleSearchScopeBasis? Basis = null, int Scale = 4096, int Frame = 0, int DepthOffset = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleAtomicRay(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.AtomicRay, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeAtomicRayTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Atomic Ray requires model joints.");
        _ = joint(group.Source, 0);
        pass.AtomicRay ??= new();
        pass.Allocate(new Ff7BattlePrimaryAtomicRayController(target, Ff7BattleBraverPoint.At(joint(target, 0))) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteAtomicRay(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryAtomicRayController controller)
        {
            TickAtomicRayController(pass, controller);
            return age == 99 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryAtomicRayLayer layer = (Ff7BattlePrimaryAtomicRayLayer)callback;
        Ff7BattleAtomicRayState shared = pass.AtomicRay!;
        Ff7BattleBraverPoint point = layer.Position;
        int lifetime;
        switch (layer.Resource)
        {
            case 0:
            {
                int scale = Math.Min(age, 8) * 1536;
                byte shade = Ff7BattleStageFade.Alpha((short)(shared.FloorFade << 9));
                AtomicRayMesh(pass, 0, point, WaveIdentity, scale, shade);
                if (age > 92)
                {
                    pass.AtomicRay = shared with { FloorFade = (short)(shared.FloorFade + 1) };
                }
                lifetime = 100;
                break;
            }
            case 1:
                return AdvanceAtomicRayCore(pass, layer, shared);
            case 7:
            {
                int scale = age * 400;
                int power = Math.Min(8, 28 - age);
                Ff7BattleSearchScopeBasis yaw = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 64), 0));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(yaw, scale, scale, scale);
                byte shade = ExpandEffectBrightness(power * 16);
                pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(7, point, shade, basis));
                pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(8, point, shade, basis));
                pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(9, point, Ff7BattleStageFade.Alpha((short)(4096 - power * 512)), basis));
                pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(18, point, Scale: 4096 + (age & 1) * 1024));
                lifetime = 28;
                break;
            }
            case 12:
            {
                int width = 2048 + 250 * age;
                Ff7BattleSearchScopeBasis yaw = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 64), 0));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(yaw, width, 16384 - 800 * age, width);
                pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(12, point, ExpandEffectBrightness(128 - 4 * age), basis));
                lifetime = 20;
                break;
            }
            case 14:
            case 15:
                pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(layer.Resource, point, Scale: 6144, Frame: age < 14 ? age : age - 12));
                lifetime = 28;
                break;
            case 17:
            case 18:
                pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(layer.Resource, point, Scale: layer.Scale + (age & 1) * 1024, DepthOffset: -800));
                lifetime = 48;
                break;
            case 19:
            {
                Ff7BattleSearchScopeBasis aim = shared.Aim ?? throw new InvalidDataException("FFVII Atomic Ray has no beam direction.");
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(AtomicRayRotation, aim), 8192, layer.Scale, 8192);
                pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(19, point, Basis: basis, Frame: (age < 24 ? age / 2 : age) % 6));
                lifetime = 48;
                break;
            }
            case 20:
            {
                int phase = layer.Phase + age * 256;
                Ff7BattleBraverPoint orbit = new((short)(WaveCosine(phase) * 800 >> 12), 0, (short)(Ff7BattleSearchScopeEffect.Sine(phase) * 800 >> 12));
                Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(point, Ff7BattleEffectMatrix.Transform(orbit, AtomicRayOrbits[layer.Orbit]));
                byte shade = ExpandEffectBrightness(Math.Min(8, 30 - age) * 16);
                pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(20, position, shade, Scale: layer.Scale));
                lifetime = 30;
                break;
            }
            case >= 21 and <= 25:
                pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(layer.Resource, point, Scale: layer.Resource == 25 ? 16384 : 8192, Frame: age));
                lifetime = layer.Resource == 25 ? 16 : 12;
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Atomic Ray layer.");
        }
        return age + 1 == lifetime ? null : layer with { Age = age + 1 };
    }

    private static readonly Ff7BattleSearchScopeBasis AtomicRayRotation = Ff7BattleEffectMatrix.RotateXyz(new(0, -1024, 1024));
    private static readonly Ff7BattleSearchScopeBasis[] AtomicRayOrbits = Enumerable.Range(0, 6).Select(index => Ff7BattleEffectMatrix.RotateYxz(new(0, 0, (short)(index * 170 - 512)))).ToArray();

    private static void TickAtomicRayController(PrimaryPass pass, Ff7BattlePrimaryAtomicRayController controller)
    {
        int age = controller.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int> random = context.NextCrt;
        if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryAtomicRayLayer(0, new(0, 0, 0)) { Owner = controller.Owner });
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
            pass.FadeTo(4096, 20);
        }
        if (age == 20)
        {
            int slot = pass.Allocate(new Ff7BattlePrimaryAtomicRayLayer(1, new(0, -400, 0)) { Owner = controller.Owner });
            pass.AtomicRay = pass.AtomicRay! with { CoreSlot = slot };
        }
        if (age is 10 or 15 or 20 or 25)
        {
            pass.Allocate(new Ff7BattlePrimaryAtomicRayLayer(12, new(0, 0, 0)) { Owner = controller.Owner });
        }
        if (age is >= 30 and < 38)
        {
            Ff7BattleBraverPoint origin = new((short)(random() % 4000 - 2000), 0, (short)(random() % 4000 - 2000));
            pass.Allocate(new Ff7BattlePrimaryAtomicRayLayer(14 + (random() & 1), origin) { Owner = controller.Owner });
            pass.Allocate(new Ff7BattlePrimaryAtomicRayLayer(7, origin) { Owner = controller.Owner });
        }
        if (age == 30)
        {
            LaunchAtomicRay(pass, controller);
        }
        if (age == 50)
        {
            for (int index = 0; index < 6; index++)
            {
                pass.Allocate(new Ff7BattlePrimaryAtomicRayLayer(20, controller.Destination, random() & 4095, 6144 + (random() & 3) * 512, index) { Owner = controller.Owner });
            }
        }
        if (age is >= 51 and <= 79 or >= 87 and <= 93)
        {
            Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
            Ff7BattleBraverPoint point = ScatterPoint(origin, 500, random);
            int resource = age < 80 ? 21 + (random() & 3) : 25;
            pass.Allocate(new Ff7BattlePrimaryAtomicRayLayer(resource, point) { Owner = controller.Owner });
        }
        if (age == 90)
        {
            pass.Contact(controller.Target);
            pass.PositionedSounds.Add(new(250, controller.Target, 64));
            pass.FadeTo(0, 20);
        }
    }

    private static void LaunchAtomicRay(PrimaryPass pass, Ff7BattlePrimaryAtomicRayController controller)
    {
        Ff7BattleAtomicRayState shared = pass.AtomicRay!;
        if ((uint)shared.CoreSlot >= pass.Slots.Length || pass.Slots[shared.CoreSlot] is not Ff7BattlePrimaryAtomicRayLayer { Resource: 1 } core)
        {
            throw new InvalidDataException("FFVII Atomic Ray lost its launch point.");
        }
        Ff7BattleBraverPoint start = core.Position;
        Ff7BattleBraverPoint end = controller.Destination;
        Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(new((short)(end.X - start.X), (short)(end.Y - start.Y), (short)(end.Z - start.Z)));
        pass.AtomicRay = shared with { Aim = aim };
        Ff7BattleBraverPoint origin = Ff7BattleEffectMatrix.Add(start, Ff7BattleEffectMatrix.Transform(new(0, 0, 600), aim));
        int distance = (short)Math.Sqrt(Vector3.DistanceSquared(origin.Position, end.Position));
        pass.Allocate(new Ff7BattlePrimaryAtomicRayLayer(17, origin) { Owner = controller.Owner });
        pass.Allocate(new Ff7BattlePrimaryAtomicRayLayer(19, origin, Scale: (short)(distance * 4096 / 900)) { Owner = controller.Owner });
        pass.Allocate(new Ff7BattlePrimaryAtomicRayLayer(18, end, Scale: 8192) { Owner = controller.Owner });
    }

    private static Ff7BattlePrimaryCallback? AdvanceAtomicRayCore(PrimaryPass pass, Ff7BattlePrimaryAtomicRayLayer layer, Ff7BattleAtomicRayState shared)
    {
        int age = layer.Age;
        Ff7BattleBraverPoint point = layer.Position;
        int frame = shared.CoreFrame;
        int resource = frame switch
        {
            0 => 2,
            <= 12 => 3 + (frame - 1) / 3,
            <= 28 => 3 + (frame - 13) / 2 % 4,
            _ => 3 + frame - 29
        };
        byte outerShade = ExpandEffectBrightness((8 - shared.CoreFade) * 16);
        byte innerShade = Ff7BattleStageFade.Alpha((short)(shared.CoreFade << 9));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(WaveIdentity, 11264, 11264, 11264);
        pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(resource, point, outerShade, basis));
        pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(10, point, innerShade, basis));
        pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(11, point, innerShade, basis));
        Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 64), (short)(age * 64)));
        AtomicRayMesh(pass, 1, point, spin, 4608, innerShade);
        if (age < 14)
        {
            point = point with { Y = (short)(point.Y - 140 + 10 * age) };
        }
        if (age >= 13)
        {
            pass.AtomicRay = shared with { CoreFrame = (short)(frame == 32 ? 1 : frame + 1), CoreFade = (short)(shared.CoreFade + (age > 72 ? 1 : 0)) };
        }
        return age == 79 ? null : layer with { Position = point, Age = age + 1 };
    }

    private static void AtomicRayMesh(PrimaryPass pass, int resource, Ff7BattleBraverPoint point, Ff7BattleSearchScopeBasis rotation, int scale, byte shade)
    {
        pass.Emit(new Ff7BattlePrimaryAtomicRayDraw(resource, point, shade, Ff7BattleEffectMatrix.Scale(rotation, scale, scale, scale)));
    }
}
