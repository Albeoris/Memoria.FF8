using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimarySleepelMesh(int Target, Ff7BattleBraverPoint Origin, int Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySleepelEmitter(Ff7BattleBraverPoint Origin, short Radius, short Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySleepelParticle(Ff7BattleBraverPoint Position, short Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySilenceMesh(int Target, Ff7BattleBraverPoint Origin, int Distance, short Yaw) : Ff7BattlePrimaryCallback
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Card { get; init; }
}
public sealed record Ff7BattlePrimaryBerserkController(Ff7BattleBraverPoint Position, short Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBerserkMesh(Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBerserkSprite(short X, short Y, short Z, short Radius, bool Smoke, short StepX = 0, short StepZ = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStatusMeshDraw(Ff7BattlePrimaryFamily Family, int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight, ushort UvOffset = 0) : Ff7BattlePrimaryDraw
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Card { get; init; }
}
public sealed record Ff7BattlePrimarySleepelParticleDraw(Ff7BattleBraverPoint Position, short Scale, int Frame) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryBerserkSpriteDraw(short X, short Y, short Z, short Radius, bool Smoke, int Frame, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleSleepel(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        return ScheduleStatusMagic(state, targets, Ff7BattlePrimaryFamily.Sleepel, owner);
    }

    public static Ff7BattlePrimaryState ScheduleSilence(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        return ScheduleStatusMagic(state, targets, Ff7BattlePrimaryFamily.Silence, owner);
    }

    private static Ff7BattlePrimaryState ScheduleStatusMagic(Ff7BattlePrimaryState state, ushort targets, Ff7BattlePrimaryFamily family, int owner)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryTargetGroup(family, targets, 1) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleBerserk(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        int step = BitOperations.PopCount(targets) > 3 ? 8 : 0;
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Berserk, targets, step) { Owner = owner });
    }

    private static void InitializeStatusMagicTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context, bool card = false)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII status magic requires original target joints.");
        Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(joint(target, 0));
        short radius = (short)context.UnscaledRadius(target);
        switch (group.Family)
        {
            case Ff7BattlePrimaryFamily.Sleepel:
                if (radius <= 0)
                {
                    throw new InvalidDataException("FFVII Sleepel requires a positive radius for its particle volume.");
                }
                (ushort x, ushort z) = context.ShadowScale?.Invoke(target) ?? throw new InvalidOperationException("FFVII Sleepel requires the target shadow dimensions.");
                short scale = Math.Max((short)4096, (short)(x + z));
                Ff7BattleBraverPoint origin = position with { Y = (short)(position.Y - (position.Y >> 1)) };
                pass.Allocate(new Ff7BattlePrimarySleepelMesh(target, origin, Math.Min((int)(short)(2 * radius), 1900)) { Owner = group.Owner });
                pass.Allocate(new Ff7BattlePrimarySleepelEmitter(origin, radius, scale) { Owner = group.Owner });
                break;
            case Ff7BattlePrimaryFamily.Silence:
                pass.Allocate(new Ff7BattlePrimarySilenceMesh(target, position, Math.Min(radius + 224, 1900), context.ActorRotation(target).Y) { Owner = group.Owner, Card = card });
                break;
            case Ff7BattlePrimaryFamily.Berserk:
                Vector3 root = context.ActorRoot?.Invoke(target) ?? throw new InvalidOperationException("FFVII Berserk requires the actor root for sound projection.");
                pass.Allocate(new Ff7BattlePrimaryBerserkController(position, radius) { Owner = group.Owner });
                pass.Contact(target);
                pass.PositionedSounds.Add(new(66, -1, 64, Point: Ff7BattleBraverPoint.At(root)));
                break;
            default:
                throw new InvalidOperationException("FFVII status magic has no matching target initializer.");
        }
    }

    private static Ff7BattlePrimaryCallback? ExecuteStatusMagic(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimarySleepelMesh sleep:
                return AdvanceSleepel(sleep, pass);
            case Ff7BattlePrimarySleepelEmitter emitter:
                if (age > 8)
                {
                    Func<int> random = pass.Context!.NextCrt;
                    short Offset(short center) => (short)(center + random() % (short)(2 * emitter.Radius) - emitter.Radius);
                    for (int i = 0; i < 2; i++)
                    {
                        Ff7BattleBraverPoint point = new(Offset(emitter.Origin.X), Offset(emitter.Origin.Y), Offset(emitter.Origin.Z));
                        pass.Allocate(new Ff7BattlePrimarySleepelParticle(point, emitter.Scale) { Owner = emitter.Owner });
                    }
                }
                return age == 31 ? null : emitter with { Age = age + 1 };
            case Ff7BattlePrimarySleepelParticle particle:
                pass.Emit(new Ff7BattlePrimarySleepelParticleDraw(particle.Position, particle.Scale, age));
                return age == 6 ? null : particle with { Age = age + 1 };
            case Ff7BattlePrimarySilenceMesh silence:
                return AdvanceSilence(silence, pass);
            case Ff7BattlePrimaryBerserkController controller:
                return AdvanceBerserk(controller, pass);
            case Ff7BattlePrimaryBerserkMesh mesh:
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 80), 0));
                byte weight = ExpandEffectBrightness(128 - Math.Max(0, age - 12) * 128 / 10);
                pass.Emit(new Ff7BattlePrimaryStatusMeshDraw(Ff7BattlePrimaryFamily.Berserk, 0, mesh.Position, basis, weight, (ushort)((age & 1) << 7)));
                return age == 21 ? null : mesh with { Age = age + 1 };
            case Ff7BattlePrimaryBerserkSprite sprite:
                int frame = sprite.Smoke ? age : age & 3;
                byte brightness = sprite.Smoke ? byte.MaxValue : ExpandEffectBrightness(128 - Math.Max(0, age - 12) * 128 / 5);
                pass.Emit(new Ff7BattlePrimaryBerserkSpriteDraw(sprite.X, sprite.Y, sprite.Z, sprite.Radius, sprite.Smoke, frame, brightness));
                if (!sprite.Smoke)
                {
                    return age == 16 ? null : sprite with { Age = age + 1 };
                }
                return age == 13 ? null : sprite with { Age = age + 1, X = (short)(sprite.X + sprite.StepX), Y = (short)(sprite.Y - 8 * age), Z = (short)(sprite.Z + sprite.StepZ) };
            default:
                throw new InvalidOperationException("FFVII status magic has no matching callback.");
        }
    }

    private static Ff7BattlePrimarySleepelMesh? AdvanceSleepel(Ff7BattlePrimarySleepelMesh mesh, PrimaryPass pass)
    {
        int age = mesh.Age;
        int fade = Math.Max(0, age - 38);
        int rise = Math.Max(22, -mesh.Origin.Y * 3 / 55);
        int distance = Math.Max(0, mesh.Radius - age * Math.Max(1, mesh.Radius / 38));
        short orbit = (short)(-256 * age);
        Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new((short)distance, (short)(-rise * (age + fade)), 0), Ff7BattleEffectMatrix.RotateYxz(new(0, orbit, 0)));
        Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(mesh.Origin, offset);
        // From pass 32 the mesh loses 11 more units of spin per pass while the orbit continues unchanged.
        int deceleration = Math.Max(0, age - 32);
        short yaw = (short)(1024 + orbit + 11 * deceleration * (deceleration - 1) / 2);
        int scale = 1024 + age * 188 + fade * 94;
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateYxz(new(2048, yaw, 0)), scale, scale, scale);
        byte weight = ExpandEffectBrightness(128 - Math.Max(0, 6 - age) * 21 - fade * 7);
        pass.Emit(new Ff7BattlePrimaryStatusMeshDraw(Ff7BattlePrimaryFamily.Sleepel, 0, position, basis, weight));
        if (age == 38)
        {
            pass.Contact(mesh.Target);
        }
        return age == 55 ? null : mesh with { Age = age + 1 };
    }

    private static Ff7BattlePrimarySilenceMesh? AdvanceSilence(Ff7BattlePrimarySilenceMesh mesh, PrimaryPass pass)
    {
        int age = mesh.Age;
        int growth = Math.Min(8, age);
        int fade = Math.Max(0, age - 12);
        int distance = mesh.Distance - fade * (mesh.Distance / 16);
        int scale = growth * ((Math.Min(mesh.Distance, 1266) << 12) / 250 / 8);
        Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateXyz(new(0, mesh.Yaw, (short)(growth << 9)));
        Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, 0, (short)-distance), rotation);
        Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(mesh.Origin, offset);
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(rotation, scale, scale, scale);
        pass.Emit(new Ff7BattlePrimaryStatusMeshDraw(Ff7BattlePrimaryFamily.Silence, age < 12 ? 0 : 1, position, basis, ExpandEffectBrightness(128 - fade * 8)) { Card = mesh.Card });
        if (age == 20)
        {
            pass.Contact(mesh.Target);
        }
        return age == 28 ? null : mesh with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryBerserkController? AdvanceBerserk(Ff7BattlePrimaryBerserkController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        if (age == 8)
        {
            return null;
        }
        Ff7BattleBraverPoint position = controller.Position;
        if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryBerserkMesh(position with { Y = 0 }) { Owner = controller.Owner });
            pass.Allocate(new Ff7BattlePrimaryBerserkSprite(position.X, position.Y, position.Z, controller.Radius, false) { Owner = controller.Owner });
        }
        for (int i = 0; i < 3; i++)
        {
            int angle = pass.Context!.NextCrt() & 4095;
            int sine = Ff7BattleSearchScopeEffect.Sine(angle);
            int cosine = WaveCosine(angle);
            short x = (short)(position.X + ((sine * 250) >> 12));
            short z = (short)(position.Z + ((cosine * 250) >> 12));
            pass.Allocate(new Ff7BattlePrimaryBerserkSprite(x, 0, z, 0, true, (short)((sine * 70) >> 12), (short)((cosine * 70) >> 12)) { Owner = controller.Owner });
        }
        return controller with { Age = age + 1 };
    }
}
