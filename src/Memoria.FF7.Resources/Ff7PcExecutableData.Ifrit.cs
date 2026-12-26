using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleIfritGround(Ff7BattleExplosionMesh Surface, Ff7BattleSummonTerrain Terrain)
{
    public Vector3 Position(int index, int frame) => Terrain.Position(index, frame);
}

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleIfritGround LoadBattleIfritGround(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        var surface = ReadExplosionMesh(image.ReadVirtual(0x8B99B0, 4872));
        if (surface.Vertices.Length != 202 || surface.Faces.Length != 171 || surface.Clut != 0x7AC8)
        {
            throw new InvalidDataException("Invalid FFVII Ifrit ground mesh.");
        }
        var terrain = ReadSummonTerrain(image, surface.Vertices, 0x8C02D8, [4, 0, 4, 0, 4, 0, 4, 0, 4, 0, 4, 0, 4, 0, 4, 0, 4, 0]);
        return new(surface, terrain);
    }

    public static Ff7BattleExplosionMesh LoadBattleIfritFlame(Ff7Installation installation)
    {
        var flame = ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x8BE588, 6492));
        if (flame.Vertices.Length != 137 || flame.Faces.Length != 272 || flame.Clut != 0x7A48)
        {
            throw new InvalidDataException("Invalid FFVII Ifrit flame mesh.");
        }
        return flame;
    }

    public static IReadOnlyList<Ff7BattleParticlePoint> LoadBattleIfritFlight(Ff7Installation installation)
    {
        var points = ReadEffectPositions(GetNativeImage(installation).ReadVirtual(0x8BE58C, 137 * 8));
        return points.Select(p => new Ff7BattleParticlePoint((short)p.X, (short)p.Y, (short)p.Z)).ToImmutableArray();
    }
}
