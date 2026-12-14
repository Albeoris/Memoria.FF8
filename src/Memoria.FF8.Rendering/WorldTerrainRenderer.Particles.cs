using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class WorldTerrainRenderer
{
    private readonly Dictionary<(byte Red, byte Green, byte Blue), PixelImage> forestTileTextures = [];

    private readonly List<(WorldForestParticleFrame Frame, int Order)> forestDrawOrder = [];
    private readonly List<ForestPacket> forestTransparency = [];

    private readonly record struct ForestPacket(ScreenVertex A, ScreenVertex B, ScreenVertex C, ScreenVertex D, PixelImage Texture, TriangleBlend Blend, int Depth, int Order);

    private void DrawForest(NativeWorldForestState forest, IReadOnlyList<WorldForestParticleFrame>? presentation, WorldCamera camera)
    {
        forest.Validate();
        if (!forest.Particles.Any(static particle => particle.Visible))
        {
            return;
        }
        try
        {
            PrepareForestDrawOrder(forest, presentation);
            DrawForestPackets(camera);
        }
        finally
        {
            forestDrawOrder.Clear();
            forestTransparency.Clear();
        }
    }

    private void PrepareForestDrawOrder(NativeWorldForestState forest, IReadOnlyList<WorldForestParticleFrame>? presentation)
    {
        if (presentation is not null)
        {
            for (int index = 0; index < presentation.Count; index++)
            {
                forestDrawOrder.Add((presentation[index], index));
            }
        }
        else
        {
            foreach (NativeWorldForestParticle particle in forest.Particles)
            {
                if (particle.Visible)
                {
                    forestDrawOrder.Add((new(particle, new(particle.X, particle.NativeY, -particle.GraphicsZ), Matrix4x4.Identity, particle.Scale, false), forestDrawOrder.Count));
                }
            }
        }
        forestDrawOrder.Sort(static (left, right) =>
        {
            int slot = right.Frame.Particle.Slot.CompareTo(left.Frame.Particle.Slot);
            return slot != 0 ? slot : left.Order.CompareTo(right.Order);
        });
    }

    private void DrawForestPackets(WorldCamera camera)
    {
        NativeWorldPathProjectionCertificate? projection = camera.ParticleProjection;
        Span<short> inverse = stackalloc short[9];
        Vector3 translation = default;
        int nativeFocal;
        if (camera.Orbit is not null)
        {
            WorldOrbitProjection.ParticleView(camera.ScriptedFrame!.Value, inverse);
            nativeFocal = (int)MathF.Round(112 / MathF.Tan(camera.FieldOfView / 2));
        }
        else
        {
            if (projection is null)
            {
                throw new NotSupportedException("World particle drawing requires its retained native camera projection certificate.");
            }
            if (!projection.TryWriteViewRotation(inverse))
            {
                throw new NotSupportedException("World particle drawing requires a unique native view matrix.");
            }
            NativeWorldPathPosition nativeTranslation = projection.ViewTranslation ?? throw new NotSupportedException("World particle drawing requires a unique native view translation.");
            translation = new(nativeTranslation.X, nativeTranslation.Y, nativeTranslation.Z);
            nativeFocal = projection.Camera.FootState?.ProjectionDistance ?? 1024;
        }
        Span<short> rotation = stackalloc short[9];
        foreach ((WorldForestParticleFrame visual, _) in forestDrawOrder)
        {
            NativeWorldForestParticle particle = visual.Particle;
            NativeWorldForestEffect effect = assets.ForestTables.GetEffect(particle.Type);
            Vector3 anchor;
            if (camera.Orbit is not null)
            {
                anchor = Vector3.Zero;
                translation = WorldOrbitProjection.ParticleCenter(camera.ScriptedFrame!.Value, visual.Position);
                if (translation.Z <= 0)
                {
                    continue;
                }
            }
            else
            {
                Vector3 sourcePosition = visual.PreviousParticle is null ? visual.Position : new Vector3(particle.X, particle.NativeY, -particle.GraphicsZ);
                NativeWorldPathPosition source = new((int)MathF.Round(sourcePosition.X), (int)MathF.Round(sourcePosition.Y), (int)MathF.Round(-sourcePosition.Z));
                NativeWorldPathNodeProjection node = projection!.ProjectNode(source) ?? throw new NotSupportedException(projection.UnsupportedReason ?? "World particle anchor projection is unsupported.");
                if (!node.Visible)
                {
                    continue;
                }
                anchor = new(node.Words.X, node.Words.Y, node.Words.Z);
            }
            var centerProjection = NativeWorldParticleMath.Project(NativeWorldParticleMath.Transform(inverse, anchor) + translation, nativeFocal);
            int scale = camera.Orbit is not null ? (int)MathF.Round(visual.Scale) : particle.Scale;
            int halfSize = unchecked(scale * effect.HalfSize) >> 13;
            if (effect.DrawMode == 1)
            {
                DrawNativeForestTile(centerProjection, halfSize, effect, PreviousParticleQuad(camera, visual, particle, effect), camera.ParticleProjectionBlend);
                continue;
            }
            int frame = Math.Clamp(particle.Age / effect.FrameDuration, 0, effect.Frames - 1);
            PixelImage texture = assets.GetForestTexture(particle.Type, frame);
            if (camera.Orbit is not null && visual.Interpolated)
            {
                // System.Numerics uses row vectors. Particle packets use column vectors.
                for (int row = 0; row < 3; row++)
                {
                    for (int column = 0; column < 3; column++)
                    {
                        rotation[3 * row + column] = (short)MathF.Round(visual.Rotation[column, row] * 4096);
                    }
                }
            }
            else
            {
                NativeWorldParticleMath.WriteRotation(particle.RotationX, particle.Yaw, particle.Roll, rotation);
            }
            var projected = NativeWorldParticleMath.ProjectQuad(inverse, translation, anchor, rotation, halfSize, effect.DrawMode, nativeFocal);
            int ordering = NativeWorldParticleMath.OrderingDepth(projected[0].Depth, projected[1].Depth, projected[2].Depth, projected[3].Depth, effect.DrawMode);
            if (ordering < 0)
            {
                continue;
            }
            float reciprocal = NativeWorldParticleMath.OrderingReciprocal(ordering);
            Vector4 tint = new(effect.Red / 128f, effect.Green / 128f, effect.Blue / 128f, 1);
            var previousProjected = PreviousParticleQuad(camera, visual, particle, effect);
            Vector2 end = new((texture.Width - 1f) / texture.Width, (texture.Height - 1f) / texture.Height);
            float fraction = camera.ParticleProjectionBlend;
            ScreenVertex a = ParticleVertex(projected[0].X, projected[0].Y, 0, previousProjected, fraction, Vector2.Zero, tint, reciprocal);
            ScreenVertex b = ParticleVertex(projected[1].X, projected[1].Y, 1, previousProjected, fraction, new Vector2(end.X, 0), tint, reciprocal);
            ScreenVertex c = ParticleVertex(projected[2].X, projected[2].Y, 2, previousProjected, fraction, new Vector2(0, end.Y), tint, reciprocal);
            ScreenVertex d = ParticleVertex(projected[3].X, projected[3].Y, 3, previousProjected, fraction, end, tint, reciprocal);
            TriangleBlend blend = effect.BlendMode switch
            {
                0 => TriangleBlend.HalfAdd,
                1 => TriangleBlend.Add,
                2 => TriangleBlend.Subtract,
                3 => TriangleBlend.QuarterAdd,
                _ => throw new InvalidDataException("Invalid native world particle blend.")
            };
            ForestPacket packet = new(a, b, c, d, texture, blend, ordering, forestTransparency.Count);
            DrawForestPacket(packet, stp: false);
            forestTransparency.Add(packet);
        }
        forestTransparency.Sort(static (left, right) =>
        {
            int depth = right.Depth.CompareTo(left.Depth);
            return depth != 0 ? depth : left.Order.CompareTo(right.Order);
        });
        foreach (ForestPacket packet in forestTransparency)
        {
            DrawForestPacket(packet, stp: true);
        }
    }

    private void DrawForestPacket(in ForestPacket packet, bool stp)
    {
        DrawNativeWorldParticleTriangle(packet.A, packet.B, packet.C, packet.Texture, packet.Blend, stp);
        DrawNativeWorldParticleTriangle(packet.C, packet.B, packet.D, packet.Texture, packet.Blend, stp);
    }

    private static NativeWorldParticleQuad? PreviousParticleQuad(WorldCamera camera, WorldForestParticleFrame visual, NativeWorldForestParticle current, NativeWorldForestEffect effect)
    {
        if (camera.PreviousParticleProjection is not { } projection || camera.ParticleProjectionBlend >= 1)
        {
            return null;
        }
        NativeWorldForestParticle particle = visual.PreviousParticle ?? current;
        NativeWorldPathNodeProjection node = projection.ProjectNode(new NativeWorldPathPosition(particle.X, particle.NativeY, particle.GraphicsZ)) ?? throw new NotSupportedException(projection.UnsupportedReason);
        if (!node.Visible)
        {
            return null;
        }
        Span<short> view = stackalloc short[9];
        if (!projection.TryWriteViewRotation(view))
        {
            throw new NotSupportedException("Previous particle camera has no unique native matrix.");
        }
        NativeWorldPathPosition translation = projection.ViewTranslation ?? throw new NotSupportedException("Previous particle camera has no unique native translation.");
        Vector3 anchor = new(node.Words.X, node.Words.Y, node.Words.Z);
        Span<short> rotation = stackalloc short[9];
        NativeWorldParticleMath.WriteRotation(particle.RotationX, particle.Yaw, particle.Roll, rotation);
        int halfSize = unchecked(particle.Scale * effect.HalfSize) >> 13;
        return NativeWorldParticleMath.ProjectQuad(view, new Vector3(translation.X, translation.Y, translation.Z), anchor, rotation, halfSize, effect.DrawMode, projection.Camera.FootState?.ProjectionDistance ?? 1024);
    }

    private void DrawNativeWorldParticleTriangle(ScreenVertex a, ScreenVertex b, ScreenVertex c, PixelImage texture, TriangleBlend blend, bool stp)
    {
        if (TriangleRenderer is not null)
        {
            DrawGpuTriangle(a, b, c, texture, stp, blend, stp);
            DrawnTriangles++;
        }
        else
        {
            rasterTriangles.Add(new(a, b, c, texture, stp, blend, stp));
        }
    }

    private void DrawNativeForestTile((int X, int Y, int Depth) center, int halfSize, NativeWorldForestEffect effect, NativeWorldParticleQuad? previous, float blend)
    {
        int ordering = center.Depth >> 3;
        if ((center.Depth >> 2) > 8191)
        {
            return;
        }
        short size = unchecked((short)(2 * halfSize));
        if (size == 0)
        {
            size = 8;
        }
        float reciprocal = NativeWorldParticleMath.OrderingReciprocal(ordering);
        ScreenVertex a = ParticleVertex(center.X - halfSize, center.Y - halfSize, 0, previous, blend, Vector2.Zero, null, reciprocal);
        ScreenVertex b = ParticleVertex(center.X - halfSize + size, center.Y - halfSize, 1, previous, blend, Vector2.Zero, null, reciprocal);
        ScreenVertex c = ParticleVertex(center.X - halfSize, center.Y - halfSize + size, 2, previous, blend, Vector2.Zero, null, reciprocal);
        ScreenVertex d = ParticleVertex(center.X - halfSize + size, center.Y - halfSize + size, 3, previous, blend, Vector2.Zero, null, reciprocal);
        // The native effect table owns these immutable solid colors.
        var color = (effect.Red, effect.Green, effect.Blue);
        if (!forestTileTextures.TryGetValue(color, out PixelImage? texture))
        {
            texture = new PixelImage(1, 1, [new Rgba32(effect.Red, effect.Green, effect.Blue)]);
            forestTileTextures.Add(color, texture);
        }
        if (TriangleRenderer is not null)
        {
            DrawGpuTriangle(a, b, c, texture, false);
            DrawGpuTriangle(c, b, d, texture, false);
            DrawnTriangles += 2;
        }
        else
        {
            rasterTriangles.Add(new(a, b, c, texture, false));
            rasterTriangles.Add(new(c, b, d, texture, false));
        }
    }

    private ScreenVertex ParticleVertex(int x, int y, int index, in NativeWorldParticleQuad? previous, float fraction, Vector2 uv, Vector4? tint, float reciprocal)
    {
        Vector2 point = new(x, y);
        if (previous is { } old)
        {
            point = Vector2.Lerp(new Vector2(old[index].X, old[index].Y), point, fraction);
        }
        return new ScreenVertex(ParticleScreenX(point.X), point.Y * Height / 1792f, 1, uv, tint, reciprocal);
    }

    // Native coordinates have eight subpixels per logical pixel. Match the
    // models' height-based focal scale and center the wider world viewport.
    private float ParticleScreenX(float nativeX) => Width / 2f + (nativeX - 1280) * Height / 1792f;
}
