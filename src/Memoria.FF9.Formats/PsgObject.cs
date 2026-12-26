using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Formats;

public readonly record struct PsgSurface(ushort Page, ushort Palette, Vector2 UvOffset);

/// <summary>Single-part effect object. The optional SO prefix holds local page bindings and UV shifts.</summary>
public sealed record PsgObject(PsgModel Model, PsgSurface[] Surfaces, bool UsesTextureList)
{
    internal static bool Matches(ReadOnlySpan<byte> data)
    {
        return data.StartsWith("so"u8) || data.Length >= 20 && data[2] == 1 && data[3] == 1 &&
            BinaryPrimitives.ReadInt32LittleEndian(data[12..]) == 20 && BinaryPrimitives.ReadInt32LittleEndian(data[16..]) == 24;
    }

    public static PsgObject Read(ReadOnlyMemory<byte> data)
    {
        int start = 0;
        bool textured = false;
        PsgSurface[] surfaces = [];
        if (data.Span.StartsWith("so"u8))
        {
            if (data.Length < 8)
            {
                throw new InvalidDataException("Truncated SO model header.");
            }
            start = Word(4);
            int uv = Word(6);
            if (Word(2) > 1 || start < 8 || start % 8 != 0 || start > data.Length || uv != 8 + (start - 8) / 2)
            {
                throw new InvalidDataException("Invalid SO texture directory.");
            }

            textured = Word(2) != 0;
            surfaces = new PsgSurface[(start - 8) / 8];
            for (int i = 0; i < surfaces.Length; i++)
            {
                int offset = 4 * i;
                surfaces[i] = new PsgSurface(Word(8 + offset), Word(10 + offset), new Vector2(Word(uv + offset), Word(uv + offset + 2)));
            }
        }
        PsgModel model = PsgModel.Read(data[start..]);
        if (model.Length != data.Length - start)
        {
            throw new InvalidDataException("Effect object has trailing geometry.");
        }
        if (start != 0 && model.Meshes.Any(mesh => mesh.Faces.Any(face => face.Texture >= surfaces.Length)))
        {
            throw new InvalidDataException("SO texture index outside its directory.");
        }
        return new PsgObject(model, surfaces, textured);

        ushort Word(int index) => BinaryPrimitives.ReadUInt16LittleEndian(data.Span[index..]);
    }
}
