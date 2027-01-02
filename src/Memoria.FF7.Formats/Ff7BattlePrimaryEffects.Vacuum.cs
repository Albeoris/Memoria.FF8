using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleVacuumField(int Controllers, int Strength, Ff7BattleSearchScopeBasis? Basis, IReadOnlyList<Ff7BattleRibbonSegment> Segments);
public sealed record Ff7BattlePrimaryVacuumController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint End) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryVacuumLayer(int Resource, Ff7BattleBraverPoint Origin, Ff7BattleSearchScopeBasis Basis, Ff7BattleParticlePoint Offset = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryVacuumDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, Ff7BattleSearchScopeBasis? Basis = null, byte Weight = 255, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleRibbonSegment> Segments = default) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private sealed partial class PrimaryPass
    {
        private List<Ff7BattleRibbonSegment>? vacuumSegments;

        public List<Ff7BattleRibbonSegment> VacuumSegments()
        {
            if (vacuumSegments is null)
            {
                Ff7BattleVacuumField field = Vacuum ?? throw new InvalidDataException("FFVII Vacuum lost its shared ribbons.");
                vacuumSegments = new(Math.Min(200, field.Segments.Count + 10));
                vacuumSegments.AddRange(field.Segments);
                Vacuum = field with { Segments = vacuumSegments.AsReadOnly() };
            }
            return vacuumSegments;
        }
    }

    public static Ff7BattlePrimaryState ScheduleVacuum(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null) { Vacuum = new(BitOperations.PopCount(targets), 0, null, []) };
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Vacuum, targets, 4, Source: source) { Owner = owner });
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.FadeTo(3072, 8);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeVacuumTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Vacuum requires the actor joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryVacuumController(target, source, end) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteVacuum(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryVacuumController controller)
        {
            List<Ff7BattleRibbonSegment> rows = pass.VacuumSegments();
            Ff7BattleVacuumField field = pass.Vacuum!;
            if (rows.Count != 0)
            {
                pass.Emit(new Ff7BattlePrimaryVacuumDraw(2, controller.Origin, age, Segments: [.. rows]));
                AgeRibbonSegments(rows);
            }
            else if (age >= 29)
            {
                pass.FadeTo(0, 10);
                pass.Vacuum = field.Controllers == 1 ? null : field with { Controllers = field.Controllers - 1 };
                return null;
            }
            if (age == 0)
            {
                short yaw = Ff7BattleEffectMatrix.ProjectileYaw(controller.Origin, controller.End);
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, yaw, 0));
                pass.Vacuum = field with { Basis = basis };
                Ff7BattleBraverPoint center = Ff7BattleEffectMatrix.Add(controller.Origin, Ff7BattleEffectMatrix.Transform(new(0, 0, 2400), basis));
                Ff7BattleSearchScopeBasis reverse = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(yaw + 2048), 0));
                pass.Allocate(new Ff7BattlePrimaryVacuumLayer(0, center, Ff7BattleEffectMatrix.Scale(reverse, 28672, 28672, 28672)) { Owner = controller.Owner });
            }
            else if (age < 24)
            {
                for (int i = 0; i < 3; i++)
                {
                    int angle = pass.Context!.NextCrt() & 4095;
                    Ff7BattleParticlePoint local = new((short)(WaveCosine(angle) * 3000 >> 12), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 3000 >> 12), 5000);
                    pass.Allocate(new Ff7BattlePrimaryVacuumLayer(i == 0 ? 2 : 1, controller.Origin, field.Basis!, local) { Owner = controller.Owner });
                }
            }
            if (age == 20)
            {
                pass.Hitmarks.Add(new(controller.Target, 0x31, 16384));
                pass.Contact(controller.Target);
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryVacuumLayer layer = (Ff7BattlePrimaryVacuumLayer)callback;
        if (layer.Resource == 0)
        {
            Ff7BattleVacuumField field = pass.Vacuum!;
            pass.Emit(new Ff7BattlePrimaryVacuumDraw(0, layer.Origin, age, layer.Basis, ExpandEffectBrightness(field.Strength * 112 / 6)));
            pass.CameraFocusYDelta += (short)((age & 1) == 0 ? -32 : 32);
            pass.Vacuum = field with { Strength = field.Strength + (age < 6 ? 1 : age > 30 ? -1 : 0) };
            return age == 35 ? null : layer with { Age = age + 1 };
        }

        Ff7BattleParticlePoint point = layer.Offset;
        Ff7BattleParticlePoint next = new((short)(point.X - point.X / 4), (short)(point.Y - point.Y / 4), (short)(point.Z - 300));
        Ff7BattleParticlePoint start = VacuumPoint(point, layer);
        if (layer.Resource == 1)
        {
            pass.Emit(new Ff7BattlePrimaryVacuumDraw(1, new(start.X, start.Y, start.Z), age & 1));
        }
        else
        {
            AddRibbonSegment(pass.VacuumSegments(), new(start, VacuumPoint(next, layer), 8), 200);
        }
        return age == 9 ? null : layer with { Age = age + 1, Offset = next };
    }

    private static Ff7BattleParticlePoint VacuumPoint(Ff7BattleParticlePoint point, Ff7BattlePrimaryVacuumLayer layer)
    {
        Vector3 offset = Vector3.Transform(new Vector3(point.X, point.Y, point.Z), layer.Basis.Matrix);
        return new((short)(layer.Origin.X + (short)offset.X), (short)(layer.Origin.Y + (short)offset.Y), (short)(layer.Origin.Z + (short)offset.Z));
    }
}
