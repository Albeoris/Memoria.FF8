using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public enum Ff7BattleLevel4SuicideLayer
{
    Path,
    Sparks,
    Blast
}

public readonly record struct Ff7BattleLevel4SuicidePoint(short X, short Y, short Z)
{
    [JsonIgnore]
    public Vector3 Position => new(X, Y, Z);
}

public readonly record struct Ff7BattleLevel4SuicideNode(Ff7BattleLevel4SuicidePoint Center, short Cosine, short Sine, short Vertical);
public readonly record struct Ff7BattleLevel4SuicideSpark(Ff7BattleLevel4SuicidePoint Tip, Ff7BattleLevel4SuicidePoint Side, int Color);
public sealed record Ff7BattlePrimaryLevel4SuicideController(int Target, Ff7BattleBraverPoint Position, int Radius, ImmutableArray<Ff7BattleLevel4SuicideNode> Path) : Ff7BattlePrimaryCallback
{
    [JsonIgnore]
    public int Segments => Path.Length - 1;
}

public sealed record Ff7BattlePrimaryLevel4SuicideBurst(Ff7BattleBraverPoint Position, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLevel4SuicideDraw(Ff7BattleLevel4SuicideLayer Layer, ImmutableArray<Ff7BattleLevel4SuicideNode> Path, ImmutableArray<Ff7BattleLevel4SuicideSpark> Sparks, Ff7BattleBraverPoint? Position = null, int Frame = 0, int Scale = 0, byte Brightness = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleLevel4Suicide(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        if (source is < 0 or > 9 or 3)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Level4Suicide, targets, 1, Source: source) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeLevel4Suicide(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII L4 Suicide requires the selected actor joints.");
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        int radius = Math.Min(1266, context.UnscaledRadius(target) + 224);
        Ff7BattleLevel4SuicidePoint source;
        if (group.NextTarget == 0)
        {
            Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 0));
            source = new(origin.X, 0, origin.Z);
        }
        else
        {
            // The first trail retains the sampled caster position throughout the one-tick target dispatch.
            source = Level4SuicideSource(group, pass);
        }
        ImmutableArray<Ff7BattleLevel4SuicideNode> path = CreateLevel4SuicidePath(source, destination, radius, context.NextCrt());
        pass.Allocate(new Ff7BattlePrimaryLevel4SuicideController(target, destination, radius, path) { Owner = group.Owner });
    }

    private static Ff7BattleLevel4SuicidePoint Level4SuicideSource(Ff7BattlePrimaryTargetGroup group, PrimaryPass pass)
    {
        foreach (Ff7BattlePrimaryCallback? slot in pass.Slots)
        {
            if (slot is Ff7BattlePrimaryLevel4SuicideController controller && controller.Owner == group.Owner)
            {
                return controller.Path[0].Center;
            }
        }
        throw new InvalidDataException("FFVII L4 Suicide lost its original caster position.");
    }

    private static ImmutableArray<Ff7BattleLevel4SuicideNode> CreateLevel4SuicidePath(Ff7BattleLevel4SuicidePoint source, Ff7BattleBraverPoint destination, int radius, int seed)
    {
        int dx = destination.X - source.X;
        int dz = destination.Z - source.Z;
        (short x, _, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(dx, 0, dz), out int squaredLength);
        int step = 200 + seed % 140;
        int deltaX = x * step >> 12;
        int deltaZ = z * step >> 12;
        int segments = Math.Min(32, (int)Math.Sqrt(squaredLength) / step + 1);
        int amplitude = radius / 3 + seed % (radius / 3);
        int frequency = 4096 / (16 + seed % 12);
        int sideX = (seed & 1) != 0 ? -z : z;
        int sideZ = (seed & 1) != 0 ? x : -x;
        ImmutableArray<Ff7BattleLevel4SuicideNode>.Builder path = ImmutableArray.CreateBuilder<Ff7BattleLevel4SuicideNode>(segments + 1);
        path.Add(default);
        Ff7BattleLevel4SuicidePoint previous = source;
        for (int i = 1; i <= segments; i++)
        {
            int offset = Ff7BattleSearchScopeEffect.Sine(i * frequency) * amplitude >> 12;
            short px = (short)(source.X + i * deltaX + (sideX * offset >> 12));
            short pz = (short)(source.Z + i * deltaZ + (sideZ * offset >> 12));
            (short cosine, short sine, short vertical) = Ff7BattleEffectMatrix.FacingXZ(new(px - previous.X, 0, pz - previous.Z));
            previous = new(px, 0, pz);
            path.Add(new(previous, cosine, sine, vertical));
        }
        path[0] = path[1] with { Center = source };
        return path.MoveToImmutable();
    }

    private static Ff7BattlePrimaryCallback? ExecuteLevel4Suicide(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryLevel4SuicideController controller:
                int remaining = controller.Segments + 11 - age;
                if (remaining > 0)
                {
                    int start = Math.Max(0, age - 11);
                    pass.Emit(new Ff7BattlePrimaryLevel4SuicideDraw(Ff7BattleLevel4SuicideLayer.Path, controller.Path, [], Frame: start, Brightness: (byte)(Math.Min(8, age) * 6)));
                    if (age >= 11)
                    {
                        Ff7BattleLevel4SuicidePoint center = controller.Path[start].Center;
                        pass.Emit(new Ff7BattlePrimaryLevel4SuicideDraw(Ff7BattleLevel4SuicideLayer.Sparks, [], Level4SuicideSparks(center, pass.Context!.NextCrt), new(center.X, center.Y, center.Z)));
                    }
                }
                else if (remaining == 0)
                {
                    pass.PositionedSounds.Add(new(250, -1, 64, Point: controller.Position));
                }
                else if (remaining >= -4)
                {
                    EmitLevel4SuicideBlasts(controller, pass);
                }
                else if (remaining == -10)
                {
                    pass.Contact(controller.Target);
                }
                return remaining == -17 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryLevel4SuicideBurst burst:
                pass.Emit(new Ff7BattlePrimaryLevel4SuicideDraw(Ff7BattleLevel4SuicideLayer.Blast, [], [], burst.Position, age, burst.Scale));
                return age == 11 ? null : burst with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII L4 Suicide callback.");
        }
    }

    private static ImmutableArray<Ff7BattleLevel4SuicideSpark> Level4SuicideSparks(Ff7BattleLevel4SuicidePoint center, Func<int> random)
    {
        ImmutableArray<Ff7BattleLevel4SuicideSpark>.Builder sparks = ImmutableArray.CreateBuilder<Ff7BattleLevel4SuicideSpark>(40);
        for (int i = 0; i < 40; i++)
        {
            int dx = random() % 4096 - 2048;
            int dy = -(random() % 2048);
            int dz = random() % 4096 - 2048;
            (short x, short y, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(dx, dy, dz), out _);
            (short sx, short sy, short sz) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(-dy - dz, dx - dz, dx + dy), out _);
            int length = 400 + random() % 180;
            Ff7BattleLevel4SuicidePoint tip = Offset(x, y, z, length);
            Ff7BattleLevel4SuicidePoint side = Offset(sx, sy, sz, length >> 3);
            sparks.Add(new(tip, side, x & 0x1F1F3F));
        }
        return sparks.MoveToImmutable();

        Ff7BattleLevel4SuicidePoint Offset(short x, short y, short z, int scale)
        {
            return new((short)(center.X + (x * scale >> 12)), (short)(center.Y + (y * scale >> 12)), (short)(center.Z + (z * scale >> 12)));
        }
    }

    private static void EmitLevel4SuicideBlasts(Ff7BattlePrimaryLevel4SuicideController controller, PrimaryPass pass)
    {
        int radius = controller.Radius;
        int scale = (radius << 12) / 300;
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < 2; i++)
        {
            short x = (short)(controller.Position.X + random() % (radius * 2) - radius);
            short y = (short)(controller.Position.Y + random() % (radius * 2) - radius);
            short z = (short)(controller.Position.Z + random() % (radius * 2) - radius);
            int size = (2048 + random() % 4096) * scale >> 12;
            pass.Allocate(new Ff7BattlePrimaryLevel4SuicideBurst(new(x, y, z), size) { Owner = controller.Owner });
        }
    }
}
