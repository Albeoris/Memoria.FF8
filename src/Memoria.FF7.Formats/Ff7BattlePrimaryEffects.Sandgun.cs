using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleSandgunSegment(Ff7BattleParticlePoint Start, Ff7BattleParticlePoint End, int Remaining);
public sealed record Ff7BattleSandgunField
{
    public short Direction { get; init; } = 1;
    public IReadOnlyList<Ff7BattleSandgunSegment> Segments { get; init; } = [];
}

public sealed record Ff7BattlePrimarySandgunController(int Target, int PrimaryTarget, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySandgunLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySandgunStrand(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Step, short Angle, short Spin, short MaxRadius, short Radius = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySandgunDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, Ff7BattleSearchScopeBasis? Basis = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleSandgunSegment> Segments = default) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private sealed partial class PrimaryPass
    {
        private List<Ff7BattleSandgunSegment>? sandgunSegments;

        public List<Ff7BattleSandgunSegment> SandgunSegments()
        {
            if (sandgunSegments is null)
            {
                sandgunSegments = [.. Sandgun.Segments];
                Sandgun = Sandgun with { Segments = sandgunSegments.AsReadOnly() };
            }
            return sandgunSegments;
        }
    }

    public static Ff7BattlePrimaryState ScheduleSandgun(Ff7BattlePrimaryState state, int source, ushort targets, int primaryTarget, int owner = 0)
    {
        ValidateTargets(targets);
        if (primaryTarget is < 0 or > 9 || (targets & (1 << primaryTarget)) == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(primaryTarget));
        }
        PrimaryPass pass = new(state, null);
        pass.Sandgun = pass.Sandgun with { Segments = [] };
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Sandgun, targets, 4, Source: source, Variant: (byte)primaryTarget) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeSandgunTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Sandgun requires original joint selectors.");
        Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        if (start.Z > end.Z)
        {
            pass.Sandgun = pass.Sandgun with { Direction = -1 };
        }
        pass.Allocate(new Ff7BattlePrimarySandgunController(target, group.Variant, start, end) { Owner = group.Owner });
        pass.Allocate(new Ff7BattlePrimarySandgunLayer(2, start) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteSandgun(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimarySandgunController controller)
        {
            Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Sandgun requires its actor and random sources.");
            if (age == 0)
            {
                Ff7BattleBraverPoint start = controller.Origin;
                Ff7BattleBraverPoint end = controller.Destination;
                short yaw = (short)(int)((double)(float)Math.Atan2(end.X - start.X, end.Z - start.Z) * (180 / Math.PI) * 11.377778f);
                Ff7BattleBraverPoint offset = Ff7BattleBraverPoint.At(Vector3.Transform(new(0, 0, 400), Ff7BattleRocketEffect.YawMatrix(yaw)));
                Ff7BattleBraverPoint muzzle = Ff7BattleEffectMatrix.Add(start, offset);
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(yaw - 1024), 0));
                pass.Allocate(new Ff7BattlePrimarySandgunLayer(0, muzzle, Ff7BattleEffectMatrix.Scale(basis, 6144, 6144, 6144)) { Owner = controller.Owner });
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Sandgun requires the target height joint.");
                short height = (short)((short)joint(controller.Target, 10).Y - 200);
                for (int i = 0; i < 10; i++)
                {
                    Ff7BattleParticlePoint step = new((short)((end.X - muzzle.X) / 10), (short)((height / 10 * i - muzzle.Y) / 10), (short)((end.Z - muzzle.Z) / 10));
                    bool even = (i & 1) == 0;
                    short angle = (short)(context.NextCrt() % 512 + (even ? -256 : 1792));
                    short spin = (short)(pass.Sandgun.Direction * (even ? 384 : -384));
                    short radius = (short)((Ff7BattleSearchScopeEffect.Sine(i * 204) * 900 >> 12) + 300);
                    pass.Allocate(new Ff7BattlePrimarySandgunStrand(new(muzzle.X, muzzle.Y, muzzle.Z), step, angle, spin, radius) { Owner = controller.Owner });
                }
            }
            if (age == 10)
            {
                pass.Contact(controller.Target);
            }
            if (age is >= 11 and <= 14)
            {
                Func<int, int, int> selector = context.JointSelector ?? throw new InvalidOperationException("FFVII Sandgun requires the primary target's joint selector.");
                Vector3 center = context.ActorPoint(controller.Target, selector(controller.PrimaryTarget, 0), Vector3.Zero);
                short Scatter(float value) => (short)((short)value + context.NextCrt() % 1000 - 500);
                Ff7BattleBraverPoint impact = new(Scatter(center.X), Scatter(center.Y), Scatter(center.Z));
                pass.Allocate(new Ff7BattlePrimarySandgunLayer(1, impact) { Owner = controller.Owner });
            }
            return age == 29 ? null : controller with { Age = age + 1 };
        }
        if (callback is Ff7BattlePrimarySandgunStrand strand)
        {
            Ff7BattleParticlePoint from = SandgunPoint(strand);
            if (age < 10)
            {
                Ff7BattleParticlePoint p = strand.Position;
                Ff7BattleParticlePoint step = strand.Step;
                Ff7BattleParticlePoint position = new((short)(p.X + step.X), (short)(p.Y + step.Y), (short)(p.Z + step.Z));
                strand = strand with { Position = position, Radius = (short)(Ff7BattleSearchScopeEffect.Sine(age * 200) * strand.MaxRadius >> 12) };
            }
            else
            {
                strand = strand with { Angle = (short)(strand.Angle + strand.Spin), Radius = (short)(strand.Radius - strand.Radius / 16) };
            }
            List<Ff7BattleSandgunSegment> segments = pass.SandgunSegments();
            int index = segments.FindIndex(item => item.Remaining == 0);
            Ff7BattleSandgunSegment segment = new(from, SandgunPoint(strand), 8);
            if (index >= 0)
            {
                segments[index] = segment;
            }
            else if (segments.Count < 500)
            {
                segments.Add(segment);
            }
            return age == 15 ? null : strand with { Age = age + 1 };
        }

        Ff7BattlePrimarySandgunLayer layer = (Ff7BattlePrimarySandgunLayer)callback;
        if (layer.Resource != 2)
        {
            pass.Emit(new Ff7BattlePrimarySandgunDraw(layer.Resource, layer.Position, layer.Resource == 0 ? age % 4 : age, layer.Basis));
            return age == 7 ? null : layer with { Age = age + 1 };
        }

        List<Ff7BattleSandgunSegment> rows = pass.SandgunSegments();
        if (rows.Count > 0)
        {
            pass.Emit(new Ff7BattlePrimarySandgunDraw(2, layer.Position, age, Segments: [.. rows]));
            int active = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                Ff7BattleSandgunSegment segment = rows[i];
                if (segment.Remaining > 1)
                {
                    rows[i] = segment with { Remaining = segment.Remaining - 1 };
                    active = i + 1;
                }
                else
                {
                    rows[i] = default;
                }
            }
            rows.RemoveRange(active, rows.Count - active);
        }
        return age == 29 ? null : layer with { Age = age + 1 };
    }

    private static Ff7BattleParticlePoint SandgunPoint(Ff7BattlePrimarySandgunStrand strand)
    {
        int x = WaveCosine(strand.Angle) * strand.Radius >> 12;
        int z = Ff7BattleSearchScopeEffect.Sine(strand.Angle) * strand.Radius >> 12;
        return new((short)(strand.Position.X + x), strand.Position.Y, (short)(strand.Position.Z + z));
    }
}
