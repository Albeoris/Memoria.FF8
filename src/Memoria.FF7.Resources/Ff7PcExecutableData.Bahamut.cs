using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleExplosionMesh ReadBattleSkyMesh(ReadOnlySpan<byte> table)
    {
        if (table.Length < 20)
        {
            throw new InvalidDataException("Truncated FFVII sky mesh.");
        }
        return ReadExplosionMesh(table);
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
