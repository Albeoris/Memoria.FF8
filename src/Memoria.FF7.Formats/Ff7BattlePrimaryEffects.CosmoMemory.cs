using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryCosmoMemoryController(int Source, ushort Targets, Ff7BattleBraverPoint? Origin = null, Ff7BattleBraverPoint? Center = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCosmoMemoryLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleBraverPoint? Step = null, short Roll = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCosmoMemoryDraw(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis? Basis = null, int Frame = 0, int Scale = 4096, byte Weight = 255) : Ff7BattlePrimaryDraw
{
    public Ff7BattleParticlePoint OrbitPoint(int index)
    {
        Ff7BattleParticlePoint local = Ff7BattlePrimaryEffects.CosmoMemoryCircle(Frame, index);
        Ff7BattleSearchScopeBasis axes = Basis!;
        return new(Project(Position.X, axes.Right.X, axes.Up.X), Project(Position.Y, axes.Right.Y, axes.Up.Y), Project(Position.Z, axes.Right.Z, axes.Up.Z));

        short Project(short origin, short x, short y) => (short)(origin + (local.X * x + local.Y * y) / 4096);
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleCosmoMemory(Ff7BattlePrimaryState state, int source, ushort targets)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryCosmoMemoryController(source, targets));
        pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
        pass.FadeTo(4096, 16);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteCosmoMemory(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryCosmoMemoryLayer layer)
        {
            return AdvanceCosmoMemoryLayer(layer, pass);
        }
        Ff7BattlePrimaryCosmoMemoryController controller = (Ff7BattlePrimaryCosmoMemoryController)callback;
        int age = controller.Age;
        if (age == 0)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            Vector3 joint = context.JointPoint!(controller.Source, 10);
            Ff7BattleBraverPoint origin = new((short)joint.X, (short)(joint.Y - 1000), (short)joint.Z);
            Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.TargetMaskCenter!(controller.Targets));
            pass.PositionedSounds.Add(new(296, -1, 64, Point: origin));
            pass.PositionedSounds.Add(new(426, -1, 64, Channel: 2, Point: origin));
            return controller with { Age = 1, Origin = origin, Center = center };
        }
        Ff7BattleBraverPoint start = controller.Origin!;
        Ff7BattleBraverPoint end = controller.Center!;
        if (age == 20)
        {
            Add(0, start);
            Add(1, start);
        }
        if (age == 50)
        {
            Add(28, start);
        }
        if (age is 135 or 140)
        {
            Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(new((short)(end.X - start.X), 0, (short)(end.Z - start.Z)));
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(new(-1024, 0, 0)), aim);
            Add(age == 135 ? 4 : 5, start, basis);
            if (age == 140)
            {
                pass.PositionedSounds.Add(new(386, -1, 64, Point: start));
            }
        }
        if (age is >= 170 and < 200 && age % 5 == 0)
        {
            Add(14, end);
        }
        if (age == 170)
        {
            Add(-1, end);
            Add(27, end);
            pass.PositionedSounds.Add(new(525, -1, 64, Point: end));
            pass.PositionedSounds.Add(new(602, -1, 64, Channel: 2, Point: end));
        }
        if (age == 230)
        {
            pass.ContactMask(controller.Targets);
        }
        if (age == 249)
        {
            pass.FadeTo(0, 12);
            pass.ClearCameraActiveAction = true;
            return null;
        }
        return controller with { Age = age + 1 };

        void Add(int resource, Ff7BattleBraverPoint point, Ff7BattleSearchScopeBasis? basis = null)
        {
            pass.Allocate(new Ff7BattlePrimaryCosmoMemoryLayer(resource, point, basis) { Owner = controller.Owner });
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceCosmoMemoryLayer(Ff7BattlePrimaryCosmoMemoryLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        Ff7BattleBraverPoint point = layer.Position;
        int scale;
        Ff7BattleSearchScopeBasis basis;
        switch (layer.Resource)
        {
            case -1:
                byte channel = (byte)Math.Max(0, 240 - 10 * age);
                pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw((byte)(240 - 4 * age), channel, channel));
                return Next(60);
            case 0:
                DrawCosmoMemoryStars(pass, point, age);
                return Next(120);
            case 1:
                scale = 1024 + 64 * Math.Min(age, 120) - 256 * Math.Max(0, age - 120);
                pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(1, point, Scale: scale));
                pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(2, point, Scale: scale));
                pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(30, point, Frame: age & 1, Scale: scale));
                if (age is >= 20 and < 110)
                {
                    LaunchCosmoMemoryStreak(pass, layer);
                }
                return Next(150);
            case 3:
                pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(3, point, layer.Basis));
                Ff7BattleBraverPoint next = Ff7BattleEffectMatrix.Add(point, layer.Step!);
                if (age == 8)
                {
                    pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.CosmoMemory, next, 29));
                    return null;
                }
                return layer with { Age = age + 1, Position = next };
            case 4:
                scale = age * 1500;
                basis = Ff7BattleEffectMatrix.Scale(layer.Basis!, scale, scale, scale);
                pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(4, point, basis, Weight: Fade(age * 256)));
                return Next(30);
            case 5:
                scale = 20480 - age * 600;
                basis = Ff7BattleEffectMatrix.Scale(layer.Basis!, scale, 16384, scale);
                byte weight = Fade(2048 + 256 * Math.Max(0, age - 22));
                pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(5, point, basis, Weight: weight));
                pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(6 + age % 8, point, basis, Weight: weight));
                return Next(30);
            case 14:
                pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(14, point, Scale: age * 2000, Weight: Fade(age * 256)));
                return Next(30);
            case >= 15 and <= 18:
                scale = layer.Resource < 17 ? 2048 : 8192;
                basis = Ff7BattleEffectMatrix.RotateXyz(new(0, 0, (short)(layer.Roll + age * 256)));
                pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(layer.Resource, point with { Y = (short)(-400 * age) }, Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale)));
                return Next(10);
            case 27:
                AdvanceCosmoMemoryBlast(layer, pass);
                return Next(60);
            case 28:
                scale = 1024 + 128 * Math.Min(age, 40) - 72 * Math.Max(0, age - 40);
                for (int axis = 0; axis < 3; axis++)
                {
                    basis = Ff7BattleEffectMatrix.RotateXyz(new((short)(age * 64), (short)(axis * 1365), 0));
                    pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(28, point, Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale), age));
                }
                return Next(120);
            default:
                throw new InvalidDataException("FFVII Cosmo Memory has an unknown layer.");
        }

        Ff7BattlePrimaryCallback? Next(int duration) => age + 1 == duration ? null : layer with { Age = age + 1 };
        static byte Fade(int value) => Ff7BattleStageFade.Alpha((short)value);
    }

    internal static Ff7BattleParticlePoint CosmoMemoryCircle(int frame, int index)
    {
        int angle = frame * 128 + index * 256;
        return new((short)(SilkCosine(angle) * 600 >> 12), (short)(SilkSine(angle) * 600 >> 12), 0);
    }

    private static void DrawCosmoMemoryStars(PrimaryPass pass, Ff7BattleBraverPoint center, int age)
    {
        BattleRotationWords rotation = new((short)(age * 16), (short)(1024 + age * 16), 0);
        Ff7BattleSearchScopeBasis orbit = Ff7BattleEffectMatrix.RotateYxz(rotation);
        int radius = 4096 - age * 40;
        Ff7BattleSearchScopeBasis placement = Ff7BattleEffectMatrix.Scale(orbit, radius, radius, radius);
        int size = 32512 - age * 270;
        byte weight = Ff7BattleStageFade.Alpha((short)(4096 - 256 * Math.Min(age, 16)));
        for (int i = 0; i < 3; i++)
        {
            Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Add(center, Ff7BattleEffectMatrix.Transform(new(0, 0, (short)((i - 1) * 800)), placement));
            Ff7BattleSearchScopeBasis turn = Ff7BattleEffectMatrix.RotateXyz(new(1024, (short)((48 + 16 * i) * age), 0));
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(turn, orbit), size, size, size);
            if (i != 1)
            {
                basis = Ff7BattleEffectMatrix.Scale(basis, 2560, 2560, 2560);
            }
            pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(0, point, basis, Weight: weight));
        }
    }

    private static void LaunchCosmoMemoryStreak(PrimaryPass pass, Ff7BattlePrimaryCosmoMemoryLayer layer)
    {
        Func<int> random = pass.Context!.NextCrt;
        BattleRotationWords rotation = new((short)(random() % 4096), (short)(random() % 4096), 0);
        Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, 0, 4000), Ff7BattleEffectMatrix.RotateYxz(rotation));
        Ff7BattleBraverPoint start = Ff7BattleEffectMatrix.Add(layer.Position, offset);
        Ff7BattleBraverPoint step = Ff7BattleEffectMatrix.ProjectileStep(start, layer.Position, 10);
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(new(-1024, 0, 0)), Ff7BattleSearchScopeEffect.AimFromDirection(step));
        pass.Allocate(new Ff7BattlePrimaryCosmoMemoryLayer(3, start, Ff7BattleEffectMatrix.Scale(basis, 12288, 12288, 12288), step) { Owner = layer.Owner });
    }

    private static void AdvanceCosmoMemoryBlast(Ff7BattlePrimaryCosmoMemoryLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        int scale = 4096 + age * 400;
        byte weight = Ff7BattleStageFade.Alpha((short)(age * 68));
        Ff7BattleSearchScopeBasis basis = new(new((short)scale, 0, 0), new(0, 32512, 0), new(0, 0, (short)scale));
        pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(27, layer.Position, basis, Weight: weight));
        pass.Emit(new Ff7BattlePrimaryCosmoMemoryDraw(19 + age % 8, layer.Position, basis, Weight: weight));
        Func<int> random = pass.Context!.NextCrt;
        int radius = 400 + age * 70;
        if (age < 50)
        {
            Ff7BattleBraverPoint point = Scatter();
            int resource = 15 + random() % 4;
            short roll = (short)(random() % 4096);
            pass.Allocate(new Ff7BattlePrimaryCosmoMemoryLayer(resource, point, Roll: roll) { Owner = layer.Owner });
        }
        for (int i = 0; i < 4; i++)
        {
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.CosmoMemory, Scatter(), 31));
        }
        pass.CameraFocusYDelta += (short)((age & 1) == 0 ? 64 : -64);

        Ff7BattleBraverPoint Scatter()
        {
            int angle = random() % 4096;
            return new((short)(layer.Position.X + (SilkSine(angle) * radius >> 12)), 0, (short)(layer.Position.Z + (SilkCosine(angle) * radius >> 12)));
        }
    }
}
