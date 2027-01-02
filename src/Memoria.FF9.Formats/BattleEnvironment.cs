using System.Numerics;

namespace Memoria.FF9.Formats;

/// <summary>Lighting and animation state in an arena's INB header.</summary>
public readonly record struct BattleEnvironment(int Number, int TextureCount, int SkyRotation, bool Fog, int ObjectCount, int UvCount, Vector3 Light, byte Shadow)
{
    public static BattleEnvironment Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16)
        {
            throw new InvalidDataException("Truncated battle environment.");
        }
        int textures = data.I16(2);
        int objects = data.I16(8);
        int coordinates = data.I16(10);
        if (textures < 0 || objects < 0 || coordinates < 0)
        {
            throw new InvalidDataException("Invalid battle animation count.");
        }
        return new BattleEnvironment(data.I16(0), textures, data.I16(4), data.I16(6) != 0, objects, coordinates, new Vector3(data[12], data[13], data[14]), data[15]);
    }
}
