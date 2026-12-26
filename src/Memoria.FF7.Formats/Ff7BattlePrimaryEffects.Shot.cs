using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleShotKind : byte
{
    Spit = 0x03,
    Seed = 0x07,
    Wheel = 0x0E
}

public sealed record Ff7BattlePrimaryShotController(Ff7BattleShotKind Kind, int Source, int Target, int FirstTarget, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Step, short Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShotSprite(Ff7BattleShotKind Kind, int Resource, Ff7BattleBraverPoint Position, int Scale, int Depth = 0, Ff7BattleBraverPoint? Step = null, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShotSeed(int Model, Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, short Yaw, short Pitch) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShotWheel(int Source, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step, short Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShotSpriteDraw(Ff7BattleShotKind Kind, int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, int Depth, Ff7BattleSearchScopeBasis? Basis) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryShotModelDraw(Ff7BattleShotKind Kind, int Model, Ff7BattleParticlePoint Position, BattleRotationWords Rotation, int Scale, byte Weight) : Ff7BattlePrimaryDraw
{
    public Matrix4x4 Transform()
    {
        Matrix4x4 transform = Ff7BattleEffectMatrix.ScaledYxzMatrix(Rotation, Scale);
        transform.Translation = new(Position.X, Position.Y, Position.Z);
        return transform;
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleShot(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattleShotKind kind, int owner = 0)
    {
        ValidateTargets(targets);
        if (kind is not (Ff7BattleShotKind.Seed or Ff7BattleShotKind.Spit or Ff7BattleShotKind.Wheel))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        if (kind == Ff7BattleShotKind.Wheel)
        {
            state = state with { WheelFade = 0 };
        }
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Shot, targets, 4, Source: source, Variant: (byte)kind) { Owner = owner });
    }

    private static void InitializeShotTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII projectile effects require actor joints.");
        Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleShotKind kind = (Ff7BattleShotKind)group.Variant;
        Ff7BattleBraverPoint step = Ff7BattleEffectMatrix.ProjectileStep(start, end, kind == Ff7BattleShotKind.Seed ? 8 : 12);
        pass.Allocate(new Ff7BattlePrimaryShotController(kind, group.Source, target, BitOperations.TrailingZeroCount(group.Targets), start, step, Ff7BattleEffectMatrix.ProjectileYaw(start, end)) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteShot(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryShotController controller:
                switch (controller.Kind)
                {
                    case Ff7BattleShotKind.Spit:
                        AdvanceSpit(controller, pass, context);
                        break;
                    case Ff7BattleShotKind.Seed:
                        AdvanceSeedShot(controller, pass, context);
                        break;
                    case Ff7BattleShotKind.Wheel:
                        AdvanceWheelShot(controller, pass, context);
                        break;
                }
                return age == 39 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryShotSprite sprite:
                int frame = sprite.Step is null ? age : 0;
                pass.Emit(new Ff7BattlePrimaryShotSpriteDraw(sprite.Kind, sprite.Resource, sprite.Position, frame, sprite.Scale, sprite.Depth, sprite.Basis));
                int frames = sprite.Step is not null ? 12 : sprite.Kind == Ff7BattleShotKind.Wheel && sprite.Resource != 7 ? 6 : 8;
                if (age + 1 == frames)
                {
                    return null;
                }
                return sprite with { Age = age + 1, Position = sprite.Step is null ? sprite.Position : Add(sprite.Position, sprite.Step) };
            case Ff7BattlePrimaryShotSeed seed:
                return AdvanceFlyingSeed(seed, pass, context.NextCrt);
            case Ff7BattlePrimaryShotWheel wheel:
                int travel = Math.Min(12, age);
                int scale = (2048 + travel * 256) * context.CollisionRadius(wheel.Source) / 600;
                BattleRotationWords rotation = new((short)(1024 + travel * 1024 / 12), wheel.Yaw, (short)(-age * 512));
                byte weight = Ff7BattleElectromagEffect.Weight((short)(pass.WheelFade * 600), inverseFixedPoint: true);
                pass.Emit(new Ff7BattlePrimaryShotModelDraw(Ff7BattleShotKind.Wheel, 0, new(wheel.Position.X, wheel.Position.Y, wheel.Position.Z), rotation, scale, weight));
                if (age > 12)
                {
                    pass.WheelFade++;
                }
                return age == 17 ? null : wheel with { Age = age + 1, Position = Add(wheel.Position, wheel.Step) };
            default:
                throw new ArgumentOutOfRangeException(nameof(callback));
        }
    }

    private static void AdvanceSpit(Ff7BattlePrimaryShotController shot, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = shot.Age;
        if (age < 3)
        {
            ReadOnlySpan<int> scales = [4096, 6144, 5120, 4352, 2432, 1536];
            Ff7BattleBraverPoint step = shot.Step;
            Ff7BattleBraverPoint second = new((short)(shot.Origin.X - step.X / 2), (short)(shot.Origin.Y - step.Y / 2), (short)(shot.Origin.Z - step.Z / 2));
            pass.Allocate(new Ff7BattlePrimaryShotSprite(shot.Kind, 0, shot.Origin, scales[age * 2], Step: step) { Owner = shot.Owner });
            pass.Allocate(new Ff7BattlePrimaryShotSprite(shot.Kind, 0, second, scales[age * 2 + 1], Step: step) { Owner = shot.Owner });
        }
        if (age == 12)
        {
            pass.Contact(shot.Target);
        }
        if (age is >= 11 and < 20)
        {
            SpawnShotHit(shot, pass, context, 1, 7168, 0);
        }
    }

    private static void SpawnShotHit(Ff7BattlePrimaryShotController shot, PrimaryPass pass, Ff7BattlePrimaryContext context, int resource, int scale, int depth)
    {
        Ff7BattleBraverPoint joint = Ff7BattleBraverPoint.At(context.JointPoint!(shot.Target, 0));
        pass.Allocate(new Ff7BattlePrimaryShotSprite(shot.Kind, resource, ScatterPoint(joint, 400, context.NextCrt), scale, depth) { Owner = shot.Owner });
    }

    private static void AdvanceSeedShot(Ff7BattlePrimaryShotController shot, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = shot.Age;
        if (age < 15)
        {
            Func<int> random = context.NextCrt;
            Ff7BattleParticlePoint velocity = new(shot.Step.X, shot.Step.Y, shot.Step.Z);
            (short cosine, _, short negativeSine) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, shot.Yaw, 0));
            for (int i = 0; i < 2; i++)
            {
                int x = random() % 300 - 150;
                int y = random() % 300 - 150;
                int z = random() % 100 - 50;
                int offsetX = (cosine * x - negativeSine * z) / 4096;
                int offsetZ = (negativeSine * x + cosine * z) / 4096;
                Ff7BattleParticlePoint point = new((short)(shot.Origin.X + offsetX), (short)(shot.Origin.Y + y), (short)(shot.Origin.Z + offsetZ));
                pass.Allocate(new Ff7BattlePrimaryShotSeed((random() & 1) == 0 ? 1 : 0, point, velocity, shot.Yaw, -1024) { Owner = shot.Owner });
            }
        }
        if (age == 15)
        {
            pass.Contact(shot.Target);
        }
        if (age is >= 9 and < 28)
        {
            SpawnShotHit(shot, pass, context, 2, 4096, context.CollisionRadius(shot.FirstTarget));
        }
    }

    private static Ff7BattlePrimaryShotSeed? AdvanceFlyingSeed(Ff7BattlePrimaryShotSeed seed, PrimaryPass pass, Func<int> random)
    {
        int age = seed.Age;
        Ff7BattleParticlePoint position = seed.Position;
        Ff7BattleParticlePoint velocity = seed.Velocity;
        short pitch = seed.Pitch;
        short yaw = seed.Yaw;
        pass.Emit(new Ff7BattlePrimaryShotModelDraw(Ff7BattleShotKind.Seed, seed.Model, position, new(pitch, yaw, 0), 512, 255));
        if (age == 29)
        {
            return null;
        }
        if (age == 8)
        {
            int angle = random() & 4095;
            int speed = random() % 6;
            velocity = new((short)(WaveCosine(angle) * speed >> 8), -256, (short)(Ff7BattleSearchScopeEffect.Sine(angle) * speed >> 8));
            pitch = (short)(random() & 4095);
            yaw = (short)(random() & 4095);
        }
        if (age > 8)
        {
            pitch += 128;
            velocity = velocity with { Y = (short)(velocity.Y + 52) };
        }
        position = new((short)(position.X + velocity.X), (short)(position.Y + velocity.Y), (short)(position.Z + velocity.Z));
        if (position.Y > 0)
        {
            velocity = velocity with { Y = (short)-(velocity.Y >> 1) };
            position = position with { Y = 0 };
        }
        return seed with { Age = age + 1, Position = position, Velocity = velocity, Pitch = pitch, Yaw = yaw };
    }

    private static void AdvanceWheelShot(Ff7BattlePrimaryShotController shot, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        switch (shot.Age)
        {
            case 0:
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, shot.Yaw, 0));
                Ff7BattleBraverPoint origin = Add(shot.Origin, Ff7BattleEffectMatrix.Transform(new(0, 0, 200), basis));
                pass.Allocate(new Ff7BattlePrimaryShotSprite(shot.Kind, 7, origin, 5632, Basis: basis) { Owner = shot.Owner });
                break;
            case 2:
                pass.Allocate(new Ff7BattlePrimaryShotWheel(shot.Source, shot.Origin, shot.Step, (short)(shot.Yaw + 1024)) { Owner = shot.Owner });
                break;
            case >= 11 and < 16:
                for (int i = 0; i < 2; i++)
                {
                    Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(context.JointPoint!(shot.Target, 0));
                    pass.Allocate(new Ff7BattlePrimaryShotSprite(shot.Kind, 1 + context.NextCrt() % 6, point, 12288) { Owner = shot.Owner });
                }
                break;
            case 16:
                pass.Hitmarks.Add(new(shot.Target, 9));
                pass.Contact(shot.Target);
                break;
        }
    }
}
