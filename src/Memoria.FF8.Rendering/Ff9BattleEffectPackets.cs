using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleEffectRenderer
{
    private static void DrawPackets(ITriangleRenderer renderer, Ff9BattleEffectFrame frame, Vector2 origin, float scale)
    {
        ReadOnlySpan<byte> packets = frame.Packets;
        int page = 0;
        Span<TriangleVertex> vertices = stackalloc TriangleVertex[4];
        while (!packets.IsEmpty)
        {
            int length = (packets[3] + 1) * 4;
            ReadOnlySpan<byte> packet = packets[..length];
            packets = packets[length..];
            int command = packet[7];
            if (command == 0xE1)
            {
                page = Word(packet, 4);
                continue;
            }

            // The PC stream also has flat and Gouraud billboard versions of textured quads.
            command = (command & 0xFC) switch
            {
                0x48 => 0x3C | (command & 3),
                0x4C => 0x2C | (command & 3),
                _ => command
            };
            bool textured = (command & 4) != 0;
            int palette = 0;
            int count;
            int texturePage = page;
            if ((command & 0xE0) == 0x20)
            {
                count = (command & 8) == 0 ? 3 : 4;
                int at = 4;
                Vector4 color = default;
                for (int vertex = 0; vertex < count; vertex++)
                {
                    if (vertex == 0 || (command & 16) != 0)
                    {
                        color = Color(packet[at..], command);
                        at += 4;
                    }

                    Vector2 position = Point(packet[at..]);
                    at += 4;
                    Vector2 uv = default;
                    if (textured)
                    {
                        uv = new Vector2(packet[at] + 0.5f, packet[at + 1] + 0.5f);
                        if (vertex == 0)
                        {
                            palette = Word(packet, at + 2);
                        }
                        if (vertex == 1)
                        {
                            texturePage = Word(packet, at + 2);
                        }
                        at += 4;
                    }
                    vertices[vertex] = new TriangleVertex(origin + position * scale, 0, 1, uv / 256, color);
                }
            }
            else if ((command & 0xE0) == 0x60)
            {
                count = 4;
                Vector4 color = Color(packet[4..], command);
                Vector2 corner = Point(packet[8..]);
                Vector2 texel = default;
                if (textured)
                {
                    texel = new Vector2(packet[12], packet[13]);
                    palette = Word(packet, 14);
                }
                Vector2 size = (command & 24) switch
                {
                    0 => Point(packet[(textured ? 16 : 12)..]),
                    8 => Vector2.One,
                    16 => new Vector2(8),
                    _ => new Vector2(16)
                };
                for (int vertex = 0; vertex < 4; vertex++)
                {
                    Vector2 delta = new((vertex & 1) * size.X, (vertex >> 1) * size.Y);
                    vertices[vertex] = new TriangleVertex(origin + (corner + delta) * scale, 0, 1, (texel + delta) / 256, color);
                }
            }
            else
            {
                throw new NotSupportedException($"Unsupported battle effect primitive 0x{command:X2}.");
            }

            TriangleBlend blend = (command & 2) == 0 ? TriangleBlend.Replace : (texturePage >> 5 & 3) switch
            {
                0 => TriangleBlend.HalfAdd,
                1 => TriangleBlend.Add,
                2 => TriangleBlend.Subtract,
                _ => TriangleBlend.QuarterAdd
            };
            TriangleMaterial material = new(textured ? frame.Memory.Texture(texturePage, palette) : null, blend, TriangleDepthComparison.Always, false);
            renderer.Draw(vertices[0], vertices[1], vertices[2], material);
            if (count == 4)
            {
                renderer.Draw(vertices[2], vertices[1], vertices[3], material);
            }
        }
    }

    private static Vector2 Point(ReadOnlySpan<byte> bytes)
    {
        return new Vector2(BinaryPrimitives.ReadInt16LittleEndian(bytes), BinaryPrimitives.ReadInt16LittleEndian(bytes[2..]));
    }

    private static int Word(ReadOnlySpan<byte> bytes, int offset)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
    }

    private static Vector4 Color(ReadOnlySpan<byte> bytes, int command)
    {
        if ((command & 5) == 5)
        {
            return Vector4.One;
        }
        float scale = (command & 4) == 0 ? 1f / 255 : 1f / 128;
        return new Vector4(bytes[0] * scale, bytes[1] * scale, bytes[2] * scale, 1);
    }
}
