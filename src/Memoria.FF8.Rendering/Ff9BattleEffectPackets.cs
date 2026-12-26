using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleEffectRenderer
{
    private readonly TriangleBlend[,] effectBlends = ReadBlends(resources);

    private static TriangleBlend[,] ReadBlends(Ff9Resources resources)
    {
        string[] groups = ["SFX_OPA_G", "SFX_ADD_G", "SFX_SUB_G"];
        TriangleBlend[,] blends = new TriangleBlend[groups.Length, 2];
        for (int i = 0; i < groups.Length; i++)
        {
            blends[i, 0] = UnityRenderState.From(resources.ReadShaderPass(groups[i])).Material.Blend;
            blends[i, 1] = UnityRenderState.From(resources.ReadShaderPass(groups[i] + "T")).Material.Blend;
        }
        return blends;
    }

    private readonly record struct Primitive(int Offset, int Length, int Page, Vector2 Origin);
    private readonly List<Primitive>[] batches = Enumerable.Range(0, 12).Select(_ => new List<Primitive>()).ToArray();

    // Each draw area has its own blend order. Preserve stream order inside
    // the flat, textured and line groups and flush before sampling a target.
    private void FlushPrimitives(ITriangleRenderer renderer, Ff9BattleEffectFrame frame, float scale, ScreenSample? screen, CapturedPage? generated, TargetState? state, IReadOnlyDictionary<EffectPageKey, EffectTexture>? pages, BattleEffectStyle style)
    {
        foreach (List<Primitive> batch in batches)
        {
            foreach (Primitive item in batch)
            {
                DrawPrimitive(renderer, frame, frame.Packets.AsSpan(item.Offset, item.Length), item.Page, item.Origin, scale, screen, generated, state, pages, style);
            }
            batch.Clear();
        }
    }

    private static int Batch(int code, int abr, BattleEffectStyle style)
    {
        bool semi = (code & 2) != 0;
        int order;
        if (semi && abr == 2)
        {
            order = style.SubtractOrder;
        }
        else
        {
            order = semi == style.AddFirst ? 0 : 1;
            if (order >= style.SubtractOrder)
            {
                order++;
            }
        }
        int group = (code & 0xfc) switch
        {
            0x40 or 0x50 => 3,
            0x4c => 1,
            0x48 => 2,
            _ => (code & 4) == 0 ? 0 : 2
        };
        return order * 4 + group;
    }

    private void DrawPackets(ITriangleRenderer renderer, int effect, Ff9BattleEffectFrame frame, Vector2 origin, float scale, TargetState? state, bool writing)
    {
        ReadOnlySpan<byte> packets = frame.Packets;
        if (!pageBindings.TryGetValue(effect, out IReadOnlyDictionary<EffectPageKey, EffectTexture>? pages))
        {
            pages = resources.ReadEffectTextures(current!.Resources.Id, effect);
            pageBindings.Add(effect, pages);
        }
        if ((uint)effect >= resources.BattleEffectStyles.Length)
        {
            throw new InvalidDataException($"Missing presentation parameters for effect {effect}.");
        }
        BattleEffectStyle style = resources.BattleEffectStyles[effect];
        if (!style.SubtractKeys.IsEmpty)
        {
            style = style with { SubtractOrder = style.SubtractOrderAt(frame.NativeFrame) };
        }
        ScreenSample? sample = style.Transfer == EffectImageTransfer.Capture ? state?.Snapshot : writing ? pending : source;
        int page = 0;
        bool inArea = false;
        int write = 0;
        CapturedPage? generated = state?.Previous;
        Vector2 offset = default;
        foreach (List<Primitive> batch in batches)
        {
            batch.Clear();
        }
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
                FlushPrimitives(renderer, frame, scale, sample, generated, state, pages, style);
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

            int texturePage = (command & 4) != 0 || (command & 0xFC) == 0x48 ? TexturePage(packet, page) : page;
            int group = Batch(command, texturePage >> 5 & 3, style);
            batches[group].Add(new Primitive(frame.Packets.Length - packets.Length - length, length, texturePage, origin + offset * scale));
        }
        if (inArea)
        {
            throw new InvalidDataException("Unclosed battle effect drawing area.");
        }
        FlushPrimitives(renderer, frame, scale, sample, generated, state, pages, style);
    }

    private void DrawPrimitive(ITriangleRenderer renderer, Ff9BattleEffectFrame frame, ReadOnlySpan<byte> packet, int texturePage, Vector2 start, float scale, ScreenSample? screen, CapturedPage? generated, TargetState? state, IReadOnlyDictionary<EffectPageKey, EffectTexture>? pages, BattleEffectStyle style)
    {
        Span<TriangleVertex> vertices = stackalloc TriangleVertex[4];
        int command = packet[7];
        bool point = (command & 0xFC) == 0x4C;
        // The PC stream distinguishes screen-copy and ordinary textured quads.
        bool copy = (command & 0xFC) is 0x44 or 0x48;
        command = (command & 0xFC) switch
        {
            0x48 => 0x3C | (command & 3),
            0x44 or 0x4C => 0x2C | (command & 3),
            _ => command
        };
        bool textured = (command & 4) != 0;
        int palette = textured ? Word(packet, 14) : 0;
        bool semi = (command & 2) != 0;
        int abr = texturePage >> 5 & 3;
        int alpha = semi ? resources.BattleEffectAlpha[abr] : 128;
        if (textured && !copy && (command & 1) == 0)
        {
            alpha = Math.Min(255, alpha * 2);
        }
        float strength = style.Intensity * alpha / (255f * 255f);
        int count;
        bool feedback = textured && IsScreenPage(texturePage);
        Vector2 uvSize = new(256);
        Vector2 uvOffset = default;
        PixelImage? target = null;
        CapturedPage? capture = null;
        EffectPageKey key = PageKey(texturePage, palette);
        if (textured && pages != null && pages.TryGetValue(key, out EffectTexture? binding))
        {
            target = boundTextures.Get(binding.Image);
            // Unity samples bottom-up. The binding replaces the default half-texel Y
            // adjustment and selects a band within the top-down decoded replacement.
            uvOffset.Y = binding.OriginY - binding.Height - 0.5f;
            uvSize.Y = -binding.Height;
        }
        else if (feedback)
        {
            capture = screen?.Page ?? throw new NotSupportedException("The selected effect has no captured scene to sample.");
            uvSize = new Vector2(320, 240);
            uvOffset.Y = copy ? -1 : -0.5f;
        }
        else if (textured && (texturePage & 0x180) == 0x100)
        {
            int pageX = (texturePage & 15) * 64;
            int pageY = (texturePage & 16) * 16;
            if (frame.Screen is { } display && (uint)(pageX - display.X) < display.Width && (uint)(pageY - display.Y) < display.Height)
            {
                capture = state?.DisplayCopy?.Page ?? throw new NotSupportedException("The selected effect has no display copy to sample.");
                uvOffset = new Vector2(display.SourceX + pageX - display.X, display.SourceY + pageY - display.Y);
                uvSize = new Vector2(320, 220);
            }
            else if (state?.Request is { } ground && (texturePage & 31) == ((ground.X >> 6) | (ground.Y >> 8 << 4)))
            {
                capture = state.Ground;
            }
            else if (generated != null)
            {
                capture = generated;
                uvOffset.X = pageX - TargetX;
                uvSize.X = TargetWidth;
            }
            else if (style.Screen is { } redirected && key == redirected.Key)
            {
                capture = screen?.Page ?? throw new NotSupportedException("Missing the preceding battle image for a mapped screen page.");
                uvOffset = redirected.Origin - new Vector2(0.5f, redirected.Size.Y + 0.5f);
                uvSize = new Vector2(redirected.Size.X, -redirected.Size.Y);
            }
        }
        if ((command & 0xE0) == 0x20)
        {
            count = (command & 8) == 0 ? 3 : 4;
            int at = 4;
            Vector4 color = default;
            for (int vertex = 0; vertex < count; vertex++)
            {
                if (vertex == 0 || (command & 16) != 0)
                {
                    color = Color(packet[at..], strength);
                    at += 4;
                }

                Vector2 position = Point(packet[at..]);
                at += 4;
                Vector2 uv = default;
                if (textured)
                {
                    uv = new Vector2(packet[at] + 0.5f, packet[at + 1] + 0.5f);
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
                return;
            }

            Vector4 first = Color(packet[4..], strength);
            Vector4 last = shaded ? Color(packet[12..], strength) : first;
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
            Vector4 color = Color(packet[4..], strength);
            Vector2 corner = Point(packet[8..]);
            Vector2 texel = default;
            if (textured)
            {
                texel = new Vector2(packet[12], packet[13]);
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
                Vector2 side = new(vertex & 1, vertex >> 1);
                Vector2 uv = (texel + new Vector2(0.5f) + side * (size - Vector2.One) + uvOffset) / uvSize;
                vertices[vertex] = new TriangleVertex(start + (corner + side * size) * scale, 0, 1, uv, color);
            }
        }
        else
        {
            throw new NotSupportedException($"Unsupported battle effect primitive 0x{command:X2}.");
        }

        int pass = !semi ? 0 : abr == 2 ? 2 : 1;
        TriangleBlend blend = effectBlends[pass, textured ? 1 : 0];
        PixelImage? image = capture != null ? capture.Image : target ?? (textured ? frame.Memory.Texture(texturePage, palette) : null);
        TriangleSampler sampler = point ? TriangleSampler.PointClamp : TriangleSampler.LinearClamp;
        float cutoff = !semi && textured ? style.Threshold : 0;
        TriangleMaterial material = new(image, blend, TriangleDepthComparison.Always, false, cutoff, sampler) { Framebuffer = capture?.Texture };
        renderer.Draw(vertices[0], vertices[1], vertices[2], material);
        if (count == 4)
        {
            renderer.Draw(vertices[2], vertices[1], vertices[3], material);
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

    private static Vector4 Color(ReadOnlySpan<byte> bytes, float scale)
    {
        return new Vector4(bytes[0] * scale, bytes[1] * scale, bytes[2] * scale, 1);
    }
}
