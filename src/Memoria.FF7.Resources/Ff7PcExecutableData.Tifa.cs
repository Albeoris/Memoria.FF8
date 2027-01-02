using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleDolphinAnimation(ImmutableArray<ImmutableArray<Vector3>> Frames, ImmutableArray<Ff7BattleExplosionFace> Faces);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleDolphinAnimation LoadBattleDolphinAnimation(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        Ff7BattleExplosionMesh mesh = ReadExplosionMesh(image.ReadVirtual(0x830A78, 4 + 295 * 8 + 16 + 586 * 20), expectsTextures: false);
        if (mesh.Faces.Length != 586 || mesh.Faces.Any(face => face.Quad))
        {
            throw new InvalidDataException("FFVII Dolphin Blow requires 586 shaded triangles.");
        }
        var frames = ImmutableArray.CreateBuilder<ImmutableArray<Vector3>>(13);
        ReadOnlySpan<byte> table = image.ReadVirtual(0x83B170, frames.Capacity * 4);
        for (int i = 0; i < frames.Capacity; i++)
        {
            uint address = BinaryPrimitives.ReadUInt32LittleEndian(table[(i * 4)..]);
            frames.Add(address == 0x830A7C ? mesh.Vertices : ReadEffectPositions(image.ReadVirtual(address, 295 * 8)));
        }
        return new(frames.MoveToImmutable(), mesh.Faces);
    }
}
