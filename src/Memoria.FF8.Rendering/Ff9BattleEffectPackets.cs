using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleEffectRenderer
{
    private readonly TriangleMaterial[,] passes = ReadPasses(resources);

    private static TriangleMaterial[,] ReadPasses(Ff9Resources resources)
    {
        string[] groups = ["SFX_OPA_G", "SFX_ADD_G", "SFX_SUB_G"];
        TriangleMaterial[,] materials = new TriangleMaterial[groups.Length, 2];
        for (int i = 0; i < groups.Length; i++)
        {
            materials[i, 0] = UnityRenderState.From(resources.ReadShaderPass(groups[i])).Material;
            materials[i, 1] = UnityRenderState.From(resources.ReadShaderPass(groups[i] + "T")).Material;
        }
        return materials;
    }

    private readonly record struct Primitive(int Offset, Vector2 Origin, float Depth);

    private enum Sampling
    {
        Default,
        Point,
        Sprite,
        Display
    }

    private readonly record struct BatchKey(int Layer, EffectPageKey Page, Sampling Sampling);

    private sealed class DrawBatch
    {
        public int Page;
        public readonly List<Primitive> Items = [];
    }

    private readonly List<DrawBatch> pool = [];
    private readonly Dictionary<BatchKey, DrawBatch> draws = [];
    private readonly List<DrawBatch>[] layers = Enumerable.Range(0, 12).Select(_ => new List<DrawBatch>()).ToArray();

    // A material is created at its first occurrence within a drawing area. Subsequent
    // polygons with the same page and palette append to it, even across other draws.
    // The blend weight belongs to that material, while shade modulation is per polygon.
    private void Enqueue(BattleDrawPacket packet, int page, Primitive primitive, BattleEffectStyle style)
    {
        int layer = Layer(packet, page, style);
        Sampling sampling = packet.ScreenCopy ? Sampling.Display : packet.PointSample ? Sampling.Point : packet.Textured && !packet.Polygon ? Sampling.Sprite : Sampling.Default;
        BatchKey key = new(layer, packet.Textured ? EffectPageKey.FromPacket(page, packet.Palette) : default, sampling);
        if (!draws.TryGetValue(key, out DrawBatch? batch))
        {
            if (pool.Count == draws.Count)
            {
                pool.Add(new DrawBatch());
            }
            batch = pool[draws.Count];
            batch.Page = page;
            batch.Items.Clear();
            draws.Add(key, batch);
            layers[layer].Add(batch);
        }
        batch.Items.Add(primitive);
    }

    private void ResetDraws()
    {
        draws.Clear();
        foreach (List<DrawBatch> layer in layers)
        {
            layer.Clear();
        }
    }

    private void FlushPrimitives(ITriangleRenderer renderer, Ff9BattleEffectFrame frame, int image, float scale, ScreenSample? screen, CapturedPage? generated, TargetState? state, IReadOnlyDictionary<EffectPageKey, EffectTexture>? pages, BattleEffectStyle style, bool writing)
    {
        Ff9BattleEffectMemory memory = frame.ImageSources is { } sources && image < sources.Count ? sources[image].Memory : frame.Memory;
        foreach (List<DrawBatch> layer in layers)
        {
            foreach (DrawBatch batch in layer)
            {
                BattleDrawPacket first = new(frame.Packets.AsSpan(batch.Items[0].Offset));
                BatchMaterial material = ResolveMaterial(memory, first, batch.Page, screen, generated, state, pages, style, writing);
                foreach (Primitive item in batch.Items)
                {
                    BattleDrawPacket packet = new(frame.Packets.AsSpan(item.Offset));
                    DrawPrimitive(renderer, packet, item.Origin, scale, item.Depth, material);
                }
            }
        }
        ResetDraws();
    }

    private static int Layer(BattleDrawPacket packet, int page, BattleEffectStyle style)
    {
        bool semi = packet.SemiTransparent;
        bool subtract = semi && (page >> 5 & 3) == 2;
        int order;
        if (subtract)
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

        int group = packet.Line ? 3 : !packet.Textured ? 0 : semi && !subtract && packet.PointSample ? 1 : 2;
        return order * 4 + group;
    }

    // The effect vertex program places the screen plane 20 units beyond the
    // current near plane. The ordering table supplies the remaining distance.
    // Model and packet fragments share the same reciprocal camera-space depth.
    internal static float PacketDepth(float near, int distance)
    {
        return near / Math.Clamp(near + 20 + distance, near, 65535);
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
        int page = frame.InitialPage;
        int image = 0;
        int primitive = 0;
        bool inArea = false;
        int write = 0;
        CapturedPage? generated = state?.Previous;
        Vector2 offset = default;
        ResetDraws();
        while (!packets.IsEmpty)
        {
            BattleDrawPacket packet = new(packets);
            int length = packet.Length;
            packets = packets[length..];
            int command = packet.Code;
            if (command == 0xE1)
            {
                page = packet.Page(page);
                continue;
            }

            if (command == 0xE5)
            {
                offset = packet.Position;
                continue;
            }
            if (command == 0xE7)
            {
                FlushPrimitives(renderer, frame, image, scale, sample, generated, state, pages, style, writing);
                if (frame.ImageSources is { } sources && image < sources.Count && sources[image].UntilOffset == frame.Packets.Length - packets.Length - length)
                {
                    image++;
                }
                continue;
            }
            if (command == 0xE4)
            {
                FlushPrimitives(renderer, frame, image, scale, sample, generated, state, pages, style, writing);
                bool opening = packet.OpensArea;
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
            if (command >= 0xE0)
            {
                continue;
            }
            int distance = frame.Depths[primitive++];
            if (writing != inArea)
            {
                continue;
            }

            int texturePage = packet.Page(page);
            float depth = writing ? 0 : PacketDepth(frame.Camera[12], distance);
            Primitive draw = new(frame.Packets.Length - packets.Length - length, origin + offset * scale, depth);
            Enqueue(packet, texturePage, draw, style);
        }
        if (inArea)
        {
            throw new InvalidDataException("Unclosed battle effect drawing area.");
        }
        FlushPrimitives(renderer, frame, image, scale, sample, generated, state, pages, style, writing);
    }

    private readonly record struct BatchMaterial(TriangleMaterial Surface, Vector2 Size, Vector2 Offset, float Strength, float ShadedStrength);

    private BatchMaterial ResolveMaterial(Ff9BattleEffectMemory memory, BattleDrawPacket packet, int texturePage, ScreenSample? screen, CapturedPage? generated, TargetState? state, IReadOnlyDictionary<EffectPageKey, EffectTexture>? pages, BattleEffectStyle style, bool writing)
    {
        bool copy = packet.ScreenCopy;
        bool textured = packet.Textured;
        int palette = packet.Palette;
        bool semi = packet.SemiTransparent;
        int abr = texturePage >> 5 & 3;
        int alpha = semi ? resources.BattleEffectAlpha[abr] : 128;
        bool feedback = textured && BattleDrawPacket.IsDisplay(texturePage);
        Vector2 uvSize = new(256);
        Vector2 uvOffset = default;
        PixelImage? target = null;
        CapturedPage? capture = null;
        EffectPageKey key = EffectPageKey.FromPacket(texturePage, palette);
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
            // The copied image is top-down. Ordinary polygons already use
            // that orientation, while full-screen quads supply bottom-up V.
            uvSize = new Vector2(320, copy ? -240 : 240);
            uvOffset.Y = copy ? -240 : -0.5f;
        }
        else if (textured && (texturePage & 0x180) == 0x100)
        {
            int pageX = (texturePage & 15) * 64;
            if (state?.Request is { } ground && (texturePage & 31) == ((ground.X >> 6) | (ground.Y >> 8 << 4)))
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
        int pass = !semi ? 0 : abr == 2 ? 2 : 1;
        TriangleMaterial statePass = passes[pass, textured ? 1 : 0];
        PixelImage? image = capture != null ? capture.Image : target ?? (textured ? Texture(memory, texturePage, palette) : null);
        TriangleSampler sampler = packet.PointSample ? TriangleSampler.PointClamp : TriangleSampler.LinearClamp;
        float cutoff = !semi && textured ? style.Threshold : 0;
        // Generated RGB565 pages have no depth attachment. Their opaque pass
        // must not occlude later draws that sample the same page.
        TriangleMaterial material = statePass with
        {
            Texture = image,
            Framebuffer = capture?.Texture,
            DepthComparison = writing ? TriangleDepthComparison.Always : statePass.DepthComparison,
            DepthWrite = !writing && statePass.DepthWrite,
            MinimumAlpha = cutoff,
            Sampler = sampler
        };
        float strength = style.Intensity * alpha / (255f * 255f);
        float shaded = style.Intensity * Math.Min(255, alpha * 2) / (255f * 255f);
        return new BatchMaterial(material, uvSize, uvOffset, strength, shaded);
    }

    private static void DrawPrimitive(ITriangleRenderer renderer, BattleDrawPacket packet, Vector2 start, float scale, float depth, in BatchMaterial material)
    {
        Span<TriangleVertex> vertices = stackalloc TriangleVertex[4];
        bool textured = packet.Textured;
        float strength = textured && !packet.ScreenCopy && (packet.Code & 1) == 0 ? material.ShadedStrength : material.Strength;
        int count;
        if (packet.Polygon)
        {
            count = packet.PolygonSize;
            for (int vertex = 0; vertex < count; vertex++)
            {
                Vector4 color = new(packet.Color(vertex) * strength, 1);
                Vector2 position = packet.PolygonPosition(vertex);
                Vector2 uv = textured ? packet.PolygonTexel(vertex) : default;
                if (packet.ScreenCopy)
                {
                    // This transform belongs to the primitive, before the
                    // texture binding applies its own scale and translation.
                    uv.X += (packet.Page(0) & 31) == 0 ? 0 : 128;
                    uv.Y = 240 - uv.Y;
                }
                if (textured)
                {
                    uv += new Vector2(0.5f);
                }
                vertices[vertex] = new TriangleVertex(start + position * scale, depth, 1, (uv + material.Offset) / material.Size, color);
            }
        }
        else if (packet.Line)
        {
            Vector2 a = start + packet.Position * scale;
            Vector2 b = start + packet.LineEnd * scale;
            if (a == b)
            {
                return;
            }

            Vector4 first = new(packet.Color() * strength, 1);
            Vector4 last = new(packet.Color(1) * strength, 1);
            Vector2 normal = Vector2.Normalize(new Vector2(a.Y - b.Y, b.X - a.X)) * 0.5f;
            count = 4;
            vertices[0] = new TriangleVertex(a - normal, depth, 1, default, first);
            vertices[1] = new TriangleVertex(a + normal, depth, 1, default, first);
            vertices[2] = new TriangleVertex(b - normal, depth, 1, default, last);
            vertices[3] = new TriangleVertex(b + normal, depth, 1, default, last);
        }
        else
        {
            count = 4;
            Vector4 color = new(packet.Color() * strength, 1);
            Vector2 corner = packet.Position;
            Vector2 texel = packet.SpriteOrigin;
            Vector2 size = packet.SpriteSize;
            for (int vertex = 0; vertex < 4; vertex++)
            {
                Vector2 side = new(vertex & 1, vertex >> 1);
                Vector2 uv = (texel + new Vector2(0.5f) + side * (size - Vector2.One) + material.Offset) / material.Size;
                vertices[vertex] = new TriangleVertex(start + (corner + side * size) * scale, depth, 1, uv, color);
            }
        }

        renderer.Draw(vertices[0], vertices[1], vertices[2], material.Surface);
        if (count == 4)
        {
            renderer.Draw(vertices[2], vertices[1], vertices[3], material.Surface);
        }
    }
}
