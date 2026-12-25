using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleTimeMagicModel
{
    HasteClock,
    HasteHand,
    SlowClock,
    SlowHand,
    StopFace,
    StopRing,
    StopHand
}

public sealed record Ff7BattlePrimaryHasteGroup(ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHasteController(ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHasteClock(Ff7BattleBraverPoint Origin, int Radius, short Orbit, short Roll = 0, int Direction = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySlowController(ushort Targets, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, Ff7BattleSearchScopeBasis Flight) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStopPart(int Target, Ff7BattleBraverPoint Origin, short Yaw, Ff7BattleTimeMagicModel Model, int Radius, int Side) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTimeMagicDraw(Ff7BattleTimeMagicModel Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Frame, byte Weight = 255, bool Additive = false, int DepthOffset = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleHaste(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryHasteGroup(targets) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState ScheduleSlow(Ff7BattlePrimaryState state, ushort targets, Vector3 center, SceneCameraPlacement camera, int owner = 0)
    {
        ValidateTargets(targets);
        BattleCameraBasis view = BattleCameraBasis.Create(camera);
        Vector3 projected = view.Transform(center);
        Ff7BattleSearchScopeBasis inverse = TimeCameraInverse(view);
        Ff7BattleBraverPoint translation = Ff7BattleBraverPoint.At(view.Transform(Vector3.Zero));
        Ff7BattleBraverPoint start = Ff7BattleEffectMatrix.Transform(new((short)(((int)projected.X < 0 ? 2000 : -2000) - translation.X), (short)(((int)-projected.Y < 0 ? 1000 : -1000) + translation.Y), (short)-translation.Z), inverse);
        Ff7BattleBraverPoint delta = new((short)(((int)center.X - start.X) / 30), (short)(((int)center.Y - 1000 - start.Y) / 30), (short)(((int)center.Z - start.Z) / 30));
        return Schedule(state, new Ff7BattlePrimarySlowController(targets, start, delta, Ff7BattleSearchScopeEffect.AimFromDirection(delta)) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleStop(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Stop, targets, 1) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteTimeMagic(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryHasteGroup group:
                InitializeHaste(group, pass);
                return null;
            case Ff7BattlePrimaryHasteController controller:
                if (controller.Age == 20)
                {
                    pass.ContactMask(controller.Targets);
                    return null;
                }
                return controller with { Age = controller.Age + 1 };
            case Ff7BattlePrimaryHasteClock clock:
                return AdvanceHasteClock(clock, pass);
            case Ff7BattlePrimarySlowController slow:
                return AdvanceSlow(slow, pass);
            case Ff7BattlePrimaryStopPart part:
                return AdvanceStopPart(part, pass);
            default:
                throw new InvalidDataException("Invalid FFVII time magic callback.");
        }
    }

    private static void InitializeHaste(Ff7BattlePrimaryHasteGroup group, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Haste requires live target geometry.");
        Ff7BattleBraverPoint origin;
        int radius;
        if (BitOperations.PopCount(group.Targets) == 1)
        {
            int target = BitOperations.TrailingZeroCount(group.Targets);
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Haste requires the selected actor joint.");
            origin = Ff7BattleBraverPoint.At(joint(target, 0));
            radius = Math.Min(context.UnscaledRadius(target) + 224, 1900);
        }
        else
        {
            Vector3 center = context.TargetMaskCenter?.Invoke(group.Targets) ?? throw new InvalidOperationException("FFVII Haste requires the selected root bounds.");
            origin = Ff7BattleBraverPoint.At(center with { Y = -896 });
            radius = 1344;
        }
        pass.Allocate(new Ff7BattlePrimaryHasteController(group.Targets) { Owner = group.Owner });
        for (short phase = 0; phase < 4096; phase += 1024)
        {
            pass.Allocate(new Ff7BattlePrimaryHasteClock(origin, radius, phase) { Owner = group.Owner });
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceHasteClock(Ff7BattlePrimaryHasteClock clock, PrimaryPass pass)
    {
        int age = clock.Age;
        int flying = Math.Max(0, age - 20);
        Ff7BattleSearchScopeBasis orbit = Ff7BattleEffectMatrix.RotateXyz(new(0, clock.Orbit, 0));
        Ff7BattleBraverPoint face = Offset(clock.Radius);
        Ff7BattleBraverPoint hand = Offset(clock.Radius + Math.Min(age * 3, 60));
        int direction = clock.Direction;
        if (age >= 20)
        {
            SceneCameraPlacement camera = pass.Context?.ScriptCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Haste requires the current camera script output.");
            if (direction == 0)
            {
                direction = HasteDirection(camera.Focus - camera.Position, clock.Origin.Position - face.Position);
            }
            if (direction != 0)
            {
                SceneCameraPlacement rendered = pass.Context?.CurrentCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Haste requires the rendered camera.");
                (BattleRotationWords turn, int duration) = direction switch
                {
                    1 => (new BattleRotationWords(-80, 96, 0), 21),
                    2 => (new BattleRotationWords(64, -80, 0), 16),
                    3 => (new BattleRotationWords(32, 64, 0), 12),
                    4 => (new BattleRotationWords(-64, -96, 0), 10),
                    _ => throw new InvalidDataException("Invalid FFVII Haste departure sector.")
                };
                Ff7BattleSearchScopeBasis inverse = TimeCameraInverse(BattleCameraBasis.Create(rendered));
                Ff7BattleBraverPoint relative = Ff7BattleEffectMatrix.Transform(Ff7BattleBraverPoint.At(camera.Position - camera.Focus), TimeTranspose(inverse));
                Ff7BattleBraverPoint rotated = Ff7BattleEffectMatrix.Transform(relative, Ff7BattleEffectMatrix.RotateXyz(turn));
                Ff7BattleBraverPoint end = Ff7BattleEffectMatrix.Add(Ff7BattleBraverPoint.At(camera.Focus), Ff7BattleEffectMatrix.Transform(rotated, inverse));
                face = Depart(face);
                hand = Depart(hand);

                Ff7BattleBraverPoint Depart(Ff7BattleBraverPoint start)
                {
                    return new((short)(start.X + (end.X - start.X) / duration * flying), (short)(start.Y + (end.Y - start.Y) / duration * flying), (short)(start.Z + (end.Z - start.Z) / duration * flying));
                }
            }
        }
        BattleRotationWords angles = new((short)(64 * flying), (short)(clock.Orbit - 1024 + 128 * flying), 0);
        int scale = 1024 + Math.Min(age, 20) * 256;
        pass.Emit(new Ff7BattlePrimaryTimeMagicDraw(Ff7BattleTimeMagicModel.HasteClock, face, TimeBasis(angles, scale), age));
        pass.Emit(new Ff7BattlePrimaryTimeMagicDraw(Ff7BattleTimeMagicModel.HasteHand, hand, TimeBasis(angles with { Z = clock.Roll }, scale), age, DepthOffset: -2 * age));
        if (age >= 41)
        {
            return null;
        }
        // A clock that has not entered an exit sector continues turning at age 20.
        return clock with { Age = age < 20 || direction != 0 ? age + 1 : age, Direction = direction, Roll = (short)(clock.Roll + 384), Orbit = direction == 0 ? (short)(clock.Orbit - 256) : clock.Orbit };

        Ff7BattleBraverPoint Offset(int distance)
        {
            return Ff7BattleEffectMatrix.Add(clock.Origin, Ff7BattleEffectMatrix.Transform(new((short)distance, 0, 0), orbit));
        }
    }

    private static int HasteDirection(Vector3 gaze, Vector3 radial)
    {
        Vector3 forward = Ff7BattleSearchScopeEffect.Normalize(gaze with { Y = 0 }).Position;
        Vector3 inward = Ff7BattleSearchScopeEffect.Normalize(radial with { Y = 0 }).Position;
        int dot = (int)Vector3.Dot(forward, inward) >> 12;
        int cross = (int)(Vector3.Cross(forward, inward).Y / 4096);
        int sine = (int)Math.Sqrt((cross * cross >> 12) * 4096);
        int angle = (int)(Math.Atan2(sine, dot) * 2048 / Math.PI);
        return angle switch
        {
            <= 128 => 4,
            >= 1920 and <= 2176 => 2,
            >= 896 and <= 1152 => cross > 0 ? 3 : 1,
            _ => 0
        };
    }

    private static Ff7BattlePrimaryCallback? AdvanceSlow(Ff7BattlePrimarySlowController slow, PrimaryPass pass)
    {
        int age = slow.Age;
        if (age >= 60)
        {
            return null;
        }
        if (age == 45)
        {
            pass.ContactMask(slow.Targets);
        }
        Ff7BattleBraverPoint position = age < 30 ? Ff7BattleEffectMatrix.Add(slow.Position, slow.Velocity) : slow.Position;
        Ff7BattleSearchScopeBasis basis = slow.Flight;
        int exit = Math.Max(0, age - 45);
        if (age >= 30)
        {
            SceneCameraPlacement rendered = pass.Context?.CurrentCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Slow requires the rendered camera.");
            Ff7BattleSearchScopeBasis inverse = TimeCameraInverse(BattleCameraBasis.Create(rendered));
            Ff7BattleSearchScopeBasis local = Ff7BattleEffectMatrix.Compose(basis, TimeTranspose(inverse));
            int phase = Math.Min(age - 30, 15);
            int remaining = 15 - phase;
            Ff7BattleBraverPoint right = Ff7BattleSearchScopeEffect.Normalize(new((local.Right.X * remaining + phase * 4096) / 15, local.Right.Y * remaining / 15, local.Right.Z * remaining / 15));
            Ff7BattleBraverPoint up = Ff7BattleSearchScopeEffect.Normalize(new(local.Up.X * remaining / 15, local.Up.Y, local.Up.Z));
            Vector3 cross = Vector3.Cross(right.Position, up.Position) / 4096;
            Ff7BattleBraverPoint forward = Ff7BattleSearchScopeEffect.Normalize(new((int)cross.X, (int)cross.Y, (int)cross.Z));
            local = new(right, up, forward);
            if (age >= 45)
            {
                Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new((short)((exit + 1) * 260), (short)((exit + 1) * 135), 0));
                local = Ff7BattleEffectMatrix.Compose(rotation, local);
                int scale = 4096 + exit * 12288 / 15;
                local = Ff7BattleEffectMatrix.Scale(local, scale, scale, scale);
            }
            basis = Ff7BattleEffectMatrix.Compose(local, inverse);
        }
        Ff7BattleSearchScopeBasis hand = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(new(0, 0, (short)(-256 * age))), basis);
        byte weight = Ff7BattleStageFade.Alpha((short)(exit * 4096 / 15));
        pass.Emit(new Ff7BattlePrimaryTimeMagicDraw(Ff7BattleTimeMagicModel.SlowClock, position, basis, age, weight, age >= 45));
        pass.Emit(new Ff7BattlePrimaryTimeMagicDraw(Ff7BattleTimeMagicModel.SlowHand, position, hand, age, weight, age >= 45));
        return slow with { Age = age + 1, Position = position };
    }

    private static void InitializeStopTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Stop requires the selected actor joint.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(target, 0));
        short yaw = context.ActorRotation(target).Y;
        int radius = Math.Min(context.UnscaledRadius(target) + 256, 1900);
        pass.Allocate(new Ff7BattlePrimaryStopPart(target, origin, yaw, Ff7BattleTimeMagicModel.StopFace, radius, 0) { Owner = group.Owner });
        for (int side = 1; side >= -1; side -= 2)
        {
            pass.Allocate(new Ff7BattlePrimaryStopPart(target, origin, yaw, Ff7BattleTimeMagicModel.StopRing, radius, side) { Owner = group.Owner });
            pass.Allocate(new Ff7BattlePrimaryStopPart(target, origin, yaw, Ff7BattleTimeMagicModel.StopHand, radius, side) { Owner = group.Owner });
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceStopPart(Ff7BattlePrimaryStopPart part, PrimaryPass pass)
    {
        int age = part.Age;
        int exit = Math.Max(0, age - 25);
        int radius = Math.Min(part.Radius, 1266);
        int peak = radius * 4096 / 1000;
        int scale;
        int roll = 128 * exit;
        int separation;
        switch (part.Model)
        {
            case Ff7BattleTimeMagicModel.StopFace:
                scale = Math.Min(age, 4) * (peak / 4);
                separation = 0;
                if (age == 25)
                {
                    pass.Contact(part.Target);
                }
                break;
            case Ff7BattleTimeMagicModel.StopRing:
                if (age < 3)
                {
                    return part with { Age = age + 1 };
                }
                peak = radius * 4096 / 1120;
                scale = Math.Min(age - 3, 8) * (peak / 8);
                separation = radius * 200 / 1000;
                break;
            case Ff7BattleTimeMagicModel.StopHand:
                if (age < 15)
                {
                    return part with { Age = age + 1 };
                }
                scale = 2 * peak - Math.Min(age - 15, 8) * (peak / 8);
                roll += 2048 + Math.Min(age - 15, 8) * 256;
                separation = radius * 264 / 1000;
                break;
            default:
                throw new InvalidDataException("Invalid FFVII Stop model.");
        }
        scale -= exit * (peak / 10);
        int distance = part.Radius + part.Side * separation - exit * (separation / 10);
        Ff7BattleSearchScopeBasis yaw = Ff7BattleEffectMatrix.RotateXyz(new(0, part.Yaw, 0));
        Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(part.Origin, Ff7BattleEffectMatrix.Transform(new(0, 0, (short)-distance), yaw));
        Emit(roll, scale, 0);
        if (part.Model == Ff7BattleTimeMagicModel.StopHand)
        {
            ReadOnlySpan<short> fades = [2048, 3072, 3328, 3584];
            for (int index = 0; index < fades.Length; index++)
            {
                int angle = 1792 - 256 * index + (age - 15) * 256;
                if (angle is >= 2048 and < 4096)
                {
                    scale = Math.Min(2 * peak, scale + peak / 8);
                    Emit(angle, scale, fades[index]);
                }
            }
        }
        return age >= 35 ? null : part with { Age = age + 1 };

        void Emit(int angle, int size, short fade)
        {
            Ff7BattleSearchScopeBasis basis = TimeBasis(new(0, part.Yaw, (short)angle), size);
            pass.Emit(new Ff7BattlePrimaryTimeMagicDraw(part.Model, position, basis, age, Ff7BattleStageFade.Alpha(fade), part.Model == Ff7BattleTimeMagicModel.StopRing));
        }
    }

    private static Ff7BattleSearchScopeBasis TimeBasis(BattleRotationWords angles, int scale)
    {
        return Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(angles), scale, scale, scale);
    }

    private static Ff7BattleSearchScopeBasis TimeCameraInverse(BattleCameraBasis camera)
    {
        return new(Ff7BattleBraverPoint.At(camera.Right * 4096), Ff7BattleBraverPoint.At(camera.Up * -4096), Ff7BattleBraverPoint.At(camera.Forward * 4096));
    }

    private static Ff7BattleSearchScopeBasis TimeTranspose(Ff7BattleSearchScopeBasis basis)
    {
        return new(new(basis.Right.X, basis.Up.X, basis.Forward.X), new(basis.Right.Y, basis.Up.Y, basis.Forward.Y), new(basis.Right.Z, basis.Up.Z, basis.Forward.Z));
    }
}
