using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public delegate void Ff7BattleEffectPose(int slot, Span<Matrix4x4> joints);

public readonly record struct Ff7BattleEffectJoint(float Xx, float Xy, float Xz, float Yx, float Yy, float Yz, float Zx, float Zy, float Zz, float X, float Y, float Z)
{
    internal static Ff7BattleEffectJoint From(Matrix4x4 transform)
    {
        return new(transform.M11, transform.M12, transform.M13, transform.M21, transform.M22, transform.M23, transform.M31, transform.M32, transform.M33, transform.M41, transform.M42, transform.M43);
    }

    public Matrix4x4 Transform() => new(Xx, Xy, Xz, 0, Yx, Yy, Yz, 0, Zx, Zy, Zz, 0, X, Y, Z, 1);
}

public sealed record Ff7BattleTentacleGround(ImmutableArray<ImmutableArray<Ff7BattleParticlePoint>> Keys)
{
    public const int Vertices = 341;

    public Ff7BattleParticlePoint Interpolate(int time, int index)
    {
        int frame = Math.Min(27, time) / 4;
        int amount = time >= 27 ? 0 : 3 - time % 4;
        Ff7BattleParticlePoint first = Keys[frame][index];
        Ff7BattleParticlePoint last = Keys[frame + 1][index];
        return new(Component(first.X, last.X), Component(first.Y, last.Y), Component(first.Z, last.Z));

        short Component(short a, short b) => (short)(b + ((a - b) * amount >> 2));
    }
}

public sealed record Ff7BattlePrimaryTentaclesController(bool Emerge = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTentaclesActor(int ActorSlot, Ff7BattleBraverPoint Origin, bool Emerge = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTentaclesSmoke(Ff7BattleBraverPoint Position, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTentaclesTerrainDraw(int Time, bool Mirrored) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTentaclesSmokeDraw(Ff7BattleBraverPoint Position, int Scale, int Frame) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTentaclesActorDraw(int ActorSlot, ImmutableArray<Ff7BattleEffectJoint> Joints) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleRisingTentacles(Ff7BattlePrimaryState state, Ff7BattlePrimaryContext context, int owner = 0)
    {
        PrimaryPass pass = new(state, context);
        context.NextCrt();
        pass.Allocate(new Ff7BattlePrimaryTentaclesController(Emerge: true) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState ScheduleTentacles(Ff7BattlePrimaryState state, int owner = 0)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryTentaclesController { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteTentacles(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryTentaclesController controller:
                if (controller.Emerge)
                {
                    return AdvanceRisingTentacles(controller, pass, context);
                }
                if (controller.Age == 0)
                {
                    BeginTentacleActors(controller, pass, context);
                    pass.PositionedSounds.Add(new(632, -1, 64));
                }
                if (controller.Age < 40)
                {
                    EmitTentacleSmoke(2500, -3500, true, pass, context);
                    EmitTentacleSmoke(-2500, -3500, true, pass, context);
                }
                return controller.Age == 46 ? null : controller with { Age = controller.Age + 1 };
            case Ff7BattlePrimaryTentaclesActor actor:
                return AdvanceTentacleActor(actor, pass, context);
            case Ff7BattlePrimaryTentaclesSmoke smoke:
                pass.Emit(new Ff7BattlePrimaryTentaclesSmokeDraw(smoke.Position, smoke.Scale, smoke.Age));
                return smoke.Age == 15 ? null : smoke with { Age = smoke.Age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII tentacle callback.");
        }
    }

    private static void BeginTentacleActors(Ff7BattlePrimaryTentaclesController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        for (int slot = 5; slot <= 6; slot++)
        {
            Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(context.ActorRoot?.Invoke(slot) ?? throw new InvalidOperationException("FFVII tentacles require actor placement."));
            pass.Allocate(new Ff7BattlePrimaryTentaclesActor(slot, origin, controller.Emerge) { Owner = controller.Owner });
        }
    }

    private static Ff7BattlePrimaryTentaclesController? AdvanceRisingTentacles(Ff7BattlePrimaryTentaclesController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = controller.Age;
        if (age == 84)
        {
            pass.ClearCameraActiveAction = true;
            return null;
        }
        if (age is >= 1 and <= 10)
        {
            if (age == 1)
            {
                pass.PositionedSounds.Add(new(332, -1, 64));
            }
            for (int side = 0; side < 2; side++)
            {
                int x = side == 0 ? 2500 : -2500;
                EmitTentacleSmoke(x, -3500, true, pass, context);
                EmitTentacleSmoke(x, -3500, true, pass, context);
            }
        }
        if (age >= 11)
        {
            int time = age - 11;
            pass.Emit(new Ff7BattlePrimaryTentaclesTerrainDraw(time, true));
            pass.Emit(new Ff7BattlePrimaryTentaclesTerrainDraw(time, false));
            if (time < 28)
            {
                EmitRisingGroundSmoke(time, pass, context);
            }
            if (age == 39)
            {
                BeginTentacleActors(controller, pass, context);
                pass.PositionedSounds.Add(new(338, -1, 64));
            }
        }
        return controller with { Age = age + 1 };
    }

    private static void EmitRisingGroundSmoke(int time, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Ff7BattleTentacleGround ground = context.TentacleGround?.Invoke() ?? throw new InvalidOperationException("FFVII rising tentacles require the terrain keyframes.");
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, -128, 0)), 4096, 4096, 3328);
        for (int i = 0; i < 3; i++)
        {
            int start = context.NextCrt() % Ff7BattleTentacleGround.Vertices;
            int frame = time / 4;
            for (int offset = 0; offset < Ff7BattleTentacleGround.Vertices; offset++)
            {
                int index = (start + offset) % Ff7BattleTentacleGround.Vertices;
                if (ground.Keys[frame][index].Y <= ground.Keys[frame + 1][index].Y)
                {
                    continue;
                }
                Ff7BattleParticlePoint point = ground.Interpolate(time, index);
                Ff7BattleBraverPoint rotated = Ff7BattleEffectMatrix.Transform(new(point.X, point.Y, point.Z), basis);
                short x = (short)((rotated.X + 1000) * (((time + i) & 1) == 0 ? 1 : -1));
                pass.Allocate(new Ff7BattlePrimaryTentaclesSmoke(rotated with { X = x }, 6144 + (context.NextCrt() & 2047)) { Owner = pass.CurrentOwner });
                break;
            }
        }
    }

    private static Ff7BattlePrimaryTentaclesActor? AdvanceTentacleActor(Ff7BattlePrimaryTentaclesActor actor, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int slot = actor.ActorSlot;
        if (actor.Age == 0)
        {
            pass.WriteActorModel(actor.Emerge ? new(slot, WorldY: 5000) : new(slot, pass.ReadActorModel(slot) with { Visible = false }));
            return actor with { Age = 1 };
        }
        if (actor.Age == (actor.Emerge ? 15 : 30))
        {
            return null;
        }
        bool emerged = actor.Emerge && actor.Age == 14;
        short y = (short)(emerged ? 0 : actor.Emerge ? 5000 - actor.Age * 333 : actor.Origin.Y + actor.Age * 166);
        pass.WriteActorModel(new(slot, emerged ? pass.ReadActorModel(slot) with { Visible = true } : null, WorldY: y));
        EmitTentacleSmoke(actor.Origin.X, actor.Origin.Z, false, pass, context);
        float shift = y - context.ActorRoot!(slot).Y;
        pass.Emit(new Ff7BattlePrimaryTentaclesActorDraw(slot, CaptureEffectPose(context, slot, shift)));
        return actor with { Age = actor.Age + 1 };
    }

    private static ImmutableArray<Ff7BattleEffectJoint> CaptureEffectPose(Ff7BattlePrimaryContext context, int slot, float shift = 0)
    {
        int count = context.BoneCount?.Invoke(slot) ?? throw new InvalidOperationException("The FFVII body effect requires the actor skeleton.");
        if (count is <= 1 or > 64 || context.EffectPose is null)
        {
            throw new InvalidOperationException("The FFVII body effect requires a complete joint pose.");
        }
        Span<Matrix4x4> pose = stackalloc Matrix4x4[count];
        context.EffectPose(slot, pose);
        var joints = ImmutableArray.CreateBuilder<Ff7BattleEffectJoint>(count - 1);
        for (int i = 1; i < count; i++)
        {
            pose[i].M42 += shift;
            joints.Add(Ff7BattleEffectJoint.From(pose[i]));
        }
        return joints.MoveToImmutable();
    }

    private static void EmitTentacleSmoke(int x, int z, bool cloud, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int angle = context.NextCrt() & 4095;
        int radius = context.NextCrt() % 500 + (cloud ? 500 : 300);
        short px = (short)(x + (Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12));
        short pz = (short)(z + (WaveCosine(angle) * radius >> 12));
        int scale = 6144 + (context.NextCrt() & (cloud ? 4095 : 2047));
        pass.Allocate(new Ff7BattlePrimaryTentaclesSmoke(new(px, 0, pz), scale) { Owner = pass.CurrentOwner });
    }
}
