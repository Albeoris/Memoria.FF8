using System.Collections.Immutable;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleThrowSpearEdge(Ff7BattleParticlePoint First, Ff7BattleParticlePoint Second, byte Brightness);
public sealed record Ff7BattlePrimaryThrowSpearTrailDraw(ImmutableArray<Ff7BattleThrowSpearEdge> Edges) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryResourceProjectile? AdvanceThrowSpear(Ff7BattlePrimaryResourceProjectile shot, PrimaryPass pass)
    {
        int age = shot.Age;
        Ff7BattleBraverPoint direction = ProjectileDirection(shot.Target.Position - shot.Source.Position, out int distance);
        (int frame, int speed, int contact, int fadeStart, int fadeStep) = shot.Style switch
        {
            0 => (Math.Min(age, 10), distance / 10, 11, 22, 512),
            1 => (Math.Min(age, 5), distance / 5, 5, 22, 512),
            2 => (age, distance * 3 / 7, 6, 12, 227),
            _ => throw new InvalidDataException("Invalid FFVII thrown spear style.")
        };
        if (age == contact)
        {
            ProjectileContact(pass, shot, 0x156);
        }

        int dx = speed * direction.X >> 12;
        int dy = speed * direction.Y >> 12;
        int dz = speed * direction.Z >> 12;
        int x = (short)(shot.Source.X + frame * dx);
        int y = (short)(shot.Source.Y + frame * dy);
        int z = (short)(shot.Source.Z + frame * dz);
        if (shot.Style == 0)
        {
            int scale = ProjectileArcScale(shot, direction);
            int previousY = (short)(y - dy + Lift(frame));
            y += Lift(frame + 1);
            direction = Ff7BattleSearchScopeEffect.Normalize(new(x - (short)(x - dx), y - previousY, z - (short)(z - dz)));

            int Lift(int phase) => (-300 * Ff7BattleSearchScopeEffect.Sine(phase * 204) >> 12) * scale;
        }
        Ff7BattleSearchScopeBasis basis = ProjectileAim(direction);
        Ff7BattleGungnirPoint position = new(x + basis.Forward.X * 420 / 4096, y + basis.Forward.Y * 420 / 4096, z + basis.Forward.Z * 420 / 4096);
        EmitProjectile(pass, shot, position, basis, age < fadeStart ? -1 : (age - fadeStart) * fadeStep);
        if (shot.Style == 2 && age < 24)
        {
            EmitSpearTrails(pass, shot, basis, dx, dy, dz);
        }
        return age == ResourceProjectileMaximumAge ? null : shot with { Age = age + 1 };
    }

    private static void EmitSpearTrails(PrimaryPass pass, Ff7BattlePrimaryResourceProjectile shot, Ff7BattleSearchScopeBasis basis, int dx, int dy, int dz)
    {
        // The 24-entry circular buffer reserves one empty slot. The producer appends four
        // quarter steps per update, then discards two additional samples after frame 12.
        int age = shot.Age;
        int count = Math.Min(23, (age + 1) * 4) - Math.Max(0, age - 13) * 2;
        Span<Ff7BattleParticlePoint> centers = stackalloc Ff7BattleParticlePoint[24];
        Ff7BattleParticlePoint latest = At(age + 1);
        for (int i = 0; i < count; i += 4)
        {
            Ff7BattleParticlePoint previous = At(age - i / 4);
            Ff7BattleParticlePoint middle = Half(previous, latest);
            centers[i] = latest;
            centers[i + 1] = Half(middle, latest);
            centers[i + 2] = middle;
            centers[i + 3] = Half(previous, middle);
            latest = previous;
        }

        Ff7BattleParticlePoint head = new((short)(centers[0].X + (-400 * basis.Forward.X >> 12)), (short)(centers[0].Y + (-400 * basis.Forward.Y >> 12)), (short)(centers[0].Z + (-400 * basis.Forward.Z >> 12)));
        int step = 4096 / (count - 1);
        for (int ribbon = 0; ribbon < 2; ribbon++)
        {
            ImmutableArray<Ff7BattleThrowSpearEdge>.Builder edges = ImmutableArray.CreateBuilder<Ff7BattleThrowSpearEdge>(count);
            edges.Add(new(head, head, 4));
            for (int i = 1; i < count; i++)
            {
                int angle = ribbon * 2048 - age * 300 + i * 96;
                int radius = (1 - i) * 32;
                int spread = i * 8;
                int weight = step * (count - 1 - i);
                byte shade = (byte)Math.Round(4 + 124 * weight / 4096.0);
                edges.Add(new(Offset(centers[i], radius, angle + spread), Offset(centers[i], radius, angle - spread), shade));
            }
            pass.Emit(new Ff7BattlePrimaryThrowSpearTrailDraw(edges.MoveToImmutable()));
        }

        Ff7BattleParticlePoint At(int frame) => new((short)(shot.Source.X + frame * dx), (short)(shot.Source.Y + frame * dy), (short)(shot.Source.Z + frame * dz));
        static Ff7BattleParticlePoint Half(Ff7BattleParticlePoint a, Ff7BattleParticlePoint b) => new((short)((a.X + b.X) >> 1), (short)((a.Y + b.Y) >> 1), (short)((a.Z + b.Z) >> 1));

        Ff7BattleParticlePoint Offset(Ff7BattleParticlePoint center, int radius, int angle)
        {
            Ff7BattleParticlePoint up = Ff7BattleEffectMatrix.RotateXyzAxes(new(0, 0, (short)angle)).Up;
            Ff7BattleParticlePoint offset = Ff7BattleEffectMatrix.TransformAxis(new((short)(up.X * radius / 4096), (short)(up.Y * radius / 4096), -400), basis);
            return new((short)(center.X + offset.X), (short)(center.Y + offset.Y), (short)(center.Z + offset.Z));
        }
    }
}
