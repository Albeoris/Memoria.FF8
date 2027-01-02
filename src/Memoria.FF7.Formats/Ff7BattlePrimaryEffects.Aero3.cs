using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleAeroField(int Controllers, int Strength, bool Stopped, IReadOnlyList<Ff7BattleRibbonSegment> Segments);
public sealed record Ff7BattlePrimaryAero3Controller(int Target, Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAero3Spiral(Ff7BattleParticlePoint Center, short Angle, short Radius, short Growth) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAero3Draw(ImmutableArray<Ff7BattleRibbonSegment> Segments, int Strength) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private sealed partial class PrimaryPass
    {
        private List<Ff7BattleRibbonSegment>? aeroSegments;

        public List<Ff7BattleRibbonSegment> AeroSegments()
        {
            if (aeroSegments is null)
            {
                Ff7BattleAeroField field = Aero ?? throw new InvalidDataException("FFVII Aero3 lost its shared ribbons.");
                aeroSegments = new(Math.Min(200, field.Segments.Count + 16));
                aeroSegments.AddRange(field.Segments);
                Aero = field with { Segments = aeroSegments.AsReadOnly() };
            }
            return aeroSegments;
        }
    }

    public static Ff7BattlePrimaryState ScheduleAero3(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null) { Aero = new(BitOperations.PopCount(targets), 16, false, []) };
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Aero3, targets, 4) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeAero3Target(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Vector3 point = context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Aero3 requires the target joint.");
        pass.Allocate(new Ff7BattlePrimaryAero3Controller(target, Ff7BattleBraverPoint.At(point)) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(163, target, 64));
    }

    private static Ff7BattlePrimaryCallback? ExecuteAero3(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryAero3Spiral spiral)
        {
            return AdvanceAeroSpiral(spiral, pass);
        }

        Ff7BattlePrimaryAero3Controller controller = (Ff7BattlePrimaryAero3Controller)callback;
        int age = controller.Age;
        List<Ff7BattleRibbonSegment> rows = pass.AeroSegments();
        Ff7BattleAeroField field = pass.Aero!;
        if (rows.Count != 0)
        {
            pass.Emit(new Ff7BattlePrimaryAero3Draw([.. rows], field.Strength));
            AgeRibbonSegments(rows);
        }
        if (age < 16 && (age & 1) == 0)
        {
            ReadOnlySpan<byte> heights = [0, 8, 4, 2, 6, 1, 3, 5];
            int height = heights[age >> 1] << 7;
            int sine = Ff7BattleSearchScopeEffect.Sine(height * 2);
            Func<int> random = WaveRandom(pass);
            Ff7BattleBraverPoint point = controller.Position;
            Ff7BattleParticlePoint center = new(point.X, (short)(point.Y + height + random() % 100 - 562), point.Z);
            short radius = (short)(200 + (sine * 600 >> 12));
            short growth = (short)(5 + (sine * 5 >> 12));
            pass.Allocate(new Ff7BattlePrimaryAero3Spiral(center, (short)(random() & 4095), radius, growth) { Owner = controller.Owner });
        }
        if (age == 50)
        {
            pass.Contact(controller.Target);
        }
        if (age > 44)
        {
            int remaining = field.Controllers - (age == 59 ? 1 : 0);
            pass.Aero = remaining == 0 ? null : field with { Controllers = remaining, Strength = field.Strength - 1, Stopped = field.Stopped || age == 59 };
        }
        return age == 59 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryAero3Spiral? AdvanceAeroSpiral(Ff7BattlePrimaryAero3Spiral spiral, PrimaryPass pass)
    {
        if (pass.Aero is null)
        {
            return null;
        }
        List<Ff7BattleRibbonSegment> rows = pass.AeroSegments();
        short angle = spiral.Angle;
        short radius = spiral.Radius;
        Ff7BattleParticlePoint previous = AeroPoint(spiral.Center, angle, radius);
        for (int i = 0; i < 2; i++)
        {
            angle = unchecked((short)(angle + 256));
            radius += spiral.Growth;
            Ff7BattleParticlePoint next = AeroPoint(spiral.Center, angle, radius);
            AddRibbonSegment(rows, new(next, previous, 8, (byte)(1 - i)), 200);
            previous = next;
        }
        return pass.Aero.Stopped ? null : spiral with { Age = spiral.Age + 1, Angle = angle, Radius = radius };
    }

    private static Ff7BattleParticlePoint AeroPoint(Ff7BattleParticlePoint center, int angle, int radius)
    {
        return new((short)(center.X + (WaveCosine(angle) * radius >> 12)), center.Y, (short)(center.Z + (Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12)));
    }
}
