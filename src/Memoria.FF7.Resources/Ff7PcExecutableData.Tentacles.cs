using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleExplosionMesh LoadBattleTentacleSurface(Ff7Installation installation)
    {
        Ff7BattleExplosionMesh mesh = ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x7E0288, 9868));
        if (mesh.Vertices.Length != Ff7BattleTentacleGround.Vertices || mesh.Faces.Length != 370)
        {
            throw new InvalidDataException("FFVII tentacle surface has an invalid vertex or primitive count.");
        }
        return mesh;
    }

    public static Ff7BattleTentacleGround LoadBattleTentacleGround(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        ReadOnlySpan<byte> addresses = image.ReadVirtual(0x7E2A24, 7 * sizeof(uint));
        var frames = ImmutableArray.CreateBuilder<ImmutableArray<Ff7BattleParticlePoint>>(8);
        for (int frame = 0; frame < 8; frame++)
        {
            uint address = frame == 0 ? 0x7E028Cu : BinaryPrimitives.ReadUInt32LittleEndian(addresses[((frame - 1) * 4)..]);
            ReadOnlySpan<byte> rows = image.ReadVirtual(address, Ff7BattleTentacleGround.Vertices * 8);
            var vertices = ImmutableArray.CreateBuilder<Ff7BattleParticlePoint>(Ff7BattleTentacleGround.Vertices);
            for (int offset = 0; offset < rows.Length; offset += 8)
            {
                vertices.Add(new(BinaryPrimitives.ReadInt16LittleEndian(rows[offset..]), BinaryPrimitives.ReadInt16LittleEndian(rows[(offset + 2)..]), BinaryPrimitives.ReadInt16LittleEndian(rows[(offset + 4)..])));
            }
            frames.Add(vertices.MoveToImmutable());
        }
        return new(frames.MoveToImmutable());
    }

    public static ImmutableArray<Ff7BattleExplosionMesh?> LoadBattleTentacles(Ff7Installation installation)
    {
        return ReadBattleEffectBody(File.ReadAllBytes(installation.ResolveDataFile("battle/enemy012.dat")));
    }

    public static ImmutableArray<Ff7BattleExplosionMesh?> ReadBattleEffectBody(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            throw new InvalidDataException("FFVII effect body has no complete model index.");
        }
        int count = BinaryPrimitives.ReadInt32LittleEndian(data);
        int start = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        int end = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        if (count < 2 || count > (data.Length - 4) / 4 || start < count * 4 + 4 || end > data.Length || end - start < 4)
        {
            throw new InvalidDataException("FFVII effect body has an invalid model segment.");
        }
        ReadOnlySpan<byte> model = data[start..end];
        int bones = BinaryPrimitives.ReadInt32LittleEndian(model);
        if (bones is < 1 or > 63 || bones > (model.Length - 12) / 8)
        {
            throw new InvalidDataException("FFVII effect body has an invalid joint table.");
        }
        Ff7BattleExplosionMesh?[] parts = new Ff7BattleExplosionMesh?[bones];
        int limit = model.Length;
        for (int bone = bones - 1; bone >= 0; bone--)
        {
            // The first row is the root. Mesh rows follow the body's numbered joints.
            int offset = BinaryPrimitives.ReadInt32LittleEndian(model[(16 + bone * 8)..]);
            if (offset == 0)
            {
                continue;
            }
            if (offset < bones * 8 + 12 || offset > limit - 20)
            {
                throw new InvalidDataException("FFVII effect body has an invalid joint mesh.");
            }
            int vertexBytes = BinaryPrimitives.ReadInt32LittleEndian(model[offset..]);
            if (vertexBytes < 0 || vertexBytes > limit - offset - 20)
            {
                throw new InvalidDataException("FFVII effect body has an invalid vertex table.");
            }
            int table = offset + 4 + vertexBytes;
            bool textured = BinaryPrimitives.ReadUInt16LittleEndian(model[table..]) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(model[(table + 4)..]) != 0;
            parts[bone] = ReadExplosionMesh(model[offset..limit], textured);
            limit = offset;
        }
        return ImmutableArray.Create(parts);
    }
}
