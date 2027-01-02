using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleSkySurface(Ff7BattleExplosionMesh Mesh, ImmutableArray<Vector3> Deltas)
{
    public Vector3 Vertex(int index, int progress)
    {
        Vector3 p = Mesh.Vertices[index];
        Vector3 d = Deltas[index];
        return new(Component(p.X, d.X), Component(p.Y, d.Y), Component(p.Z, d.Z));

        short Component(float origin, float delta) => (short)((int)origin + ((int)delta * progress >> 12));
    }
}

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleSkySurface LoadBattleSkySurface(Ff7Installation installation, bool outer)
    {
        ArgumentNullException.ThrowIfNull(installation);
        string model = installation.ResolveDataFile(outer ? "battle/sky_c.lmd" : "battle/sky_a.lmd");
        string deltas = installation.ResolveDataFile(outer ? "battle/sky_d.ply" : "battle/sky_b.ply");
        return ReadBattleSkySurface(File.ReadAllBytes(model), File.ReadAllBytes(deltas));
    }

    public static Ff7BattleSkySurface ReadBattleSkySurface(ReadOnlySpan<byte> model, ReadOnlySpan<byte> deltas)
    {
        if (model.Length < 20)
        {
            throw new InvalidDataException("Truncated FFVII sky mesh.");
        }
        var mesh = ReadExplosionMesh(model);
        if (deltas.Length != mesh.Vertices.Length * 8)
        {
            throw new InvalidDataException("FFVII sky displacement count does not match the mesh.");
        }
        return new(mesh, ReadEffectPositions(deltas));
    }

    public static Ff7BattleExplosionMesh LoadBattleNeoBahamutGround(Ff7Installation installation)
    {
        var mesh = ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x7F6D90, 4 + 243 * 8 + 16 + 386 * 16 + 48 * 20));
        if (mesh.Vertices.Length != 243 || mesh.Faces.Length != 434)
        {
            throw new InvalidDataException("Invalid Neo Bahamut ground topology.");
        }
        return mesh;
    }

    public static ImmutableArray<Ff7BattleParticlePoint> LoadBattleNeoBahamutRim(Ff7Installation installation)
    {
        var positions = ReadEffectPositions(GetNativeImage(installation).ReadVirtual(0x7F6F1C, 24 * 8));
        return positions.Select(p => new Ff7BattleParticlePoint((short)p.X, (short)p.Y, (short)p.Z)).ToImmutableArray();
    }

    public static ImmutableArray<Vector3> LoadBattleBahamutSky(Ff7Installation installation)
    {
        const int count = 289;
        return ReadEffectPositions(GetNativeImage(installation).ReadVirtual(0x7FBD30, count * 8));
    }
}
