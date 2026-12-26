using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryDynamiteController(int Source, ushort Targets, Ff7BattleBraverPoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDynamiteStick(int Source, Ff7BattleBraverPoint? Position = null, Ff7BattleBraverPoint? Velocity = null, short Yaw = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDynamiteFragment(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, int Frame, short Roll = 0) : Ff7BattlePrimaryBlastFragment(Position, Velocity, Frame, Roll);
public sealed record Ff7BattlePrimaryDynamiteModelDraw(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryDynamiteFuseDraw(Ff7BattleBraverPoint Origin, ImmutableArray<Ff7BattleParticlePoint> Points) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryDynamiteFragmentDraw(Ff7BattleBraverPoint Position, int Frame, short Roll, byte Weight) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleDynamite(Ff7BattlePrimaryState state, int source, ushort targets, Vector3 center, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryDynamiteController(source, targets, new((short)center.X, 0, (short)center.Z)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteDynamite(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryDynamiteController controller:
                switch (age)
                {
                    case 17:
                        pass.Allocate(new Ff7BattlePrimaryDynamiteStick(controller.Source) { Owner = callback.Owner });
                        break;
                    case 42:
                        pass.PositionedSounds.Add(new(278, controller.Source, 64));
                        break;
                    case 70:
                        var start = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Source, 9));
                        var step = Ff7BattleEffectMatrix.ProjectileStep(start, controller.Center, 20) with { Y = -200 };
                        short yaw = Ff7BattleEffectMatrix.ProjectileYaw(start, controller.Center);
                        pass.Allocate(new Ff7BattlePrimaryDynamiteStick(controller.Source, start, step, yaw) { Owner = callback.Owner });
                        break;
                    case 90:
                        pass.Allocate(new Ff7BattlePrimaryDynamiteStick(controller.Source, controller.Center) { Owner = callback.Owner });
                        for (int i = 0; i < 20; i++)
                        {
                            var velocity = BlastVelocity(context.NextCrt, 300, 50);
                            pass.Allocate(new Ff7BattlePrimaryDynamiteFragment(controller.Center, velocity, context.NextCrt() % 3) { Owner = callback.Owner });
                        }
                        pass.PositionedSounds.Add(new(250, -1, 64));
                        break;
                    case 110:
                        pass.ContactMask(controller.Targets);
                        break;
                    case 119:
                        pass.ReleaseSound(278, 15);
                        pass.ReleaseSound(250, 15);
                        return null;
                }
                return controller with { Age = age + 1 };
            case Ff7BattlePrimaryDynamiteStick stick:
                return AdvanceDynamiteStick(stick, pass, context);
            case Ff7BattlePrimaryDynamiteFragment fragment:
                byte brightness = ExpandEffectBrightness(Math.Min(8, 30 - age) * 16);
                pass.Emit(new Ff7BattlePrimaryDynamiteFragmentDraw(fragment.Position, fragment.Frame, fragment.Roll, brightness));
                return AdvanceBlastFragment(fragment, 30);
            default:
                throw new InvalidDataException("Unknown FFVII Dynamite callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceDynamiteStick(Ff7BattlePrimaryDynamiteStick stick, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = stick.Age;
        if (stick.Position is null)
        {
            Vector3 point = context.JointPoint?.Invoke(stick.Source, 6) ?? throw new InvalidOperationException("FFVII Dynamite requires the hand joint.");
            BattleRotationWords joint = context.JointRotation?.Invoke(stick.Source, 6) ?? throw new InvalidOperationException("FFVII Dynamite requires the local hand rotation.");
            short yaw = context.ActorRotation(stick.Source).Y;
            var hand = DynamiteOrientation(joint, yaw);
            var position = Ff7BattleEffectMatrix.Add(Ff7BattleBraverPoint.At(point), Ff7BattleEffectMatrix.Transform(new(20, -50, -30), hand));
            var pose = DynamiteOrientation(new((short)(joint.X - 600), joint.Y, (short)(joint.Z - 400)), yaw);
            EmitDynamiteStick(pass, position, pose, age >= 25);
            return age == 52 ? null : stick with { Age = age + 1 };
        }
        if (stick.Velocity is { } velocity)
        {
            var spin = Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(stick.Yaw + 1024), (short)(-age * 512)));
            EmitDynamiteStick(pass, stick.Position, spin, true);
            return age == 19 ? null : stick with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(stick.Position, velocity), Velocity = velocity with { Y = (short)(velocity.Y + 20) } };
        }
        var burst = Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(age * 32), 0));
        int scale = 1024 + age * 200;
        pass.Emit(new Ff7BattlePrimaryDynamiteModelDraw(1, stick.Position, Ff7BattleEffectMatrix.Scale(burst, scale, scale, scale), Ff7BattleStageFade.Alpha((short)(age * 120))));
        return age == 29 ? null : stick with { Age = age + 1 };
    }

    private static Ff7BattleSearchScopeBasis DynamiteOrientation(BattleRotationWords rotation, short yaw)
    {
        var local = Ff7BattleEffectMatrix.RotateXyz(rotation);
        return new(Ff7BattleEffectMatrix.RotateProjectileAxis(local.Right, yaw), Ff7BattleEffectMatrix.RotateProjectileAxis(local.Up, yaw), Ff7BattleEffectMatrix.RotateProjectileAxis(local.Forward, yaw));
    }

    private static void EmitDynamiteStick(PrimaryPass pass, Ff7BattleBraverPoint position, Ff7BattleSearchScopeBasis axis, bool lit)
    {
        pass.Emit(new Ff7BattlePrimaryDynamiteModelDraw(0, position, Ff7BattleEffectMatrix.Scale(axis, 3072, 3072, 3072), 255));
        if (!lit)
        {
            return;
        }
        var tip = Ff7BattleEffectMatrix.Add(position, Ff7BattleEffectMatrix.Transform(new(0, -180, 0), axis));
        var points = ImmutableArray.CreateBuilder<Ff7BattleParticlePoint>(20);
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < points.Capacity; i++)
        {
            BattleRotationWords turn = new((short)(random() & 4095), (short)(random() & 4095), 0);
            int length = 100 + random() % 100;
            var end = Ff7BattleEffectMatrix.RotateYxz(turn).Forward;
            points.Add(new((short)(tip.X + end.X * length / 4096), (short)(tip.Y + end.Y * length / 4096), (short)(tip.Z + end.Z * length / 4096)));
        }
        pass.Emit(new Ff7BattlePrimaryDynamiteFuseDraw(tip, points.MoveToImmutable()));
    }
}
