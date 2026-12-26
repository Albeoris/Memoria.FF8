using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleEffectRenderer
{
    private void DrawPackets(ITriangleRenderer renderer, Ff9BattleEffectFrame frame, Vector2 origin, float scale, TargetState? state, bool writing)
    {
        ReadOnlySpan<byte> packets = frame.Packets;
        int page = 0;
        bool inArea = false;
        int write = 0;
        PixelImage? generated = state?.Previous;
        Vector2 offset = default;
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

            if (command == 0xE5)
            {
                offset = Point(packet[8..]);
                continue;
            }
            if (command == 0xE4)
            {
                bool opening = Word(packet, 10) != 0;
                if (opening)
                {
                    if (inArea)
                    {
                        throw new InvalidDataException("Nested battle effect drawing areas.");
                    }
                    offset -= new Vector2(TargetX, TargetY);
                }
                else if (inArea)
                {
                    if (writing)
                    {
                        state!.Writes.Add(ReadTarget(renderer, generated: true));
                    }
                    generated = state!.Writes[write++];
                }
                inArea = opening;
                continue;
            }
            if (writing != inArea || command is 0xE2 or 0xE3 or 0xE6)
            {
                continue;
            }

            // The PC stream distinguishes screen-copy and ordinary textured quads.
            bool copy = (command & 0xFC) is 0x44 or 0x48;
            command = (command & 0xFC) switch
            {
                0x48 => 0x3C | (command & 3),
                0x44 or 0x4C => 0x2C | (command & 3),
                _ => command
            };
            bool textured = (command & 4) != 0;
            int palette = 0;
            int count;
            int texturePage = textured ? TexturePage(packet, page) : page;
            bool feedback = textured && IsScreenPage(texturePage);
            Vector2 uvSize = new(256);
            Vector2 uvOffset = default;
            PixelImage? target = null;
            if (feedback)
            {
                target = (writing ? pending : source)?.Image ?? throw new NotSupportedException("The selected effect has no captured scene to sample.");
                uvSize = new Vector2(320, 240);
            }
            else if (textured && (texturePage & 0x180) == 0x100)
            {
                int pageX = (texturePage & 15) * 64;
                int pageY = (texturePage & 16) * 16;
                if (frame.Screen is { } display && (uint)(pageX - display.X) < display.Width && (uint)(pageY - display.Y) < display.Height)
                {
                    target = state?.DisplayCopy?.Image ?? throw new NotSupportedException("The selected effect has no display copy to sample.");
                    uvOffset = new Vector2(display.SourceX + pageX - display.X, display.SourceY + pageY - display.Y);
                    uvSize = new Vector2(320, 220);
                }
                else if (state?.Request is { } ground && (texturePage & 31) == ((ground.X >> 6) | (ground.Y >> 8 << 4)))
                {
                    target = state.Ground;
                }
                else if (generated != null)
                {
                    target = generated;
                    uvOffset.X = pageX - TargetX;
                    uvSize.X = TargetWidth;
                }
            }
            Vector2 start = origin + offset * scale;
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
                        if (copy && feedback && (texturePage & 31) != 0)
                        {
                            uv.X += 128;
                        }
                        at += 4;
                    }
                    vertices[vertex] = new TriangleVertex(start + position * scale, 0, 1, (uv + uvOffset) / uvSize, color);
                }
            }
            else if ((command & 0xFC) is 0x40 or 0x50)
            {
                bool shaded = (command & 16) != 0;
                Vector2 a = start + Point(packet[8..]) * scale;
                Vector2 b = start + Point(packet[(shaded ? 16 : 12)..]) * scale;
                if (a == b)
                {
                    continue;
                }

                Vector4 first = Color(packet[4..], command);
                Vector4 last = shaded ? Color(packet[12..], command) : first;
                Vector2 normal = Vector2.Normalize(new Vector2(a.Y - b.Y, b.X - a.X)) * 0.5f;
                count = 4;
                vertices[0] = new TriangleVertex(a - normal, 0, 1, default, first);
                vertices[1] = new TriangleVertex(a + normal, 0, 1, default, first);
                vertices[2] = new TriangleVertex(b - normal, 0, 1, default, last);
                vertices[3] = new TriangleVertex(b + normal, 0, 1, default, last);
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
                    vertices[vertex] = new TriangleVertex(start + (corner + delta) * scale, 0, 1, (texel + delta + uvOffset) / uvSize, color);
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
            TriangleMaterial material = target != null
                ? new TriangleMaterial(target, blend, TriangleDepthComparison.Always, false, Sampler: feedback ? TriangleSampler.LinearClamp : TriangleSampler.PointClamp)
                : new TriangleMaterial(textured ? frame.Memory.Texture(texturePage, palette) : null, blend, TriangleDepthComparison.Always, false);
            renderer.Draw(vertices[0], vertices[1], vertices[2], material);
            if (count == 4)
            {
                renderer.Draw(vertices[2], vertices[1], vertices[3], material);
            }
        }
        if (inArea)
        {
            throw new InvalidDataException("Unclosed battle effect drawing area.");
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
