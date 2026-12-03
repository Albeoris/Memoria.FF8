using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Rendering;

public sealed partial class WorldTerrainRenderer
{
    private PixelImage? gpuSkyTexture;
    private TextureRegionUpdates? gpuSkyUpdates;
    private (Rgba32 Top, Rgba32 Center, Rgba32 Bottom) gpuSkyColors;
    private WorldSkyGradient? gpuSkyGradient;

    private void DrawGpuSky(WorldSky sky, WorldSkyGradient? nativeGradient)
    {
        ITriangleRenderer renderer = TriangleRenderer!;
        var fallbackColors = nativeGradient.HasValue ? default : (sky.Top, sky.Center, sky.Bottom);
        if (gpuSkyTexture is null || gpuSkyColors != fallbackColors || gpuSkyGradient != nativeGradient)
        {
            if (gpuSkyTexture is null)
            {
                gpuSkyTexture = new PixelImage(1, Height);
                gpuSkyUpdates = TextureRegionUpdates.Create(gpuSkyTexture);
            }
            Rgba32[] colors = gpuSkyTexture.Pixels;
            for (int y = 0; y < Height; y++)
            {
                float fraction = y / (float)Math.Max(1, Height - 1);
                Rgba32 first = fraction < 0.5f ? sky.Top : sky.Center;
                Rgba32 second = fraction < 0.5f ? sky.Center : sky.Bottom;
                float blend = fraction < 0.5f ? fraction * 2 : fraction * 2 - 1;
                colors[y] = nativeGradient is WorldSkyGradient gradient ? gradient.Sample((y + 0.5) * WorldSkyProjection.LogicalHeight / Height) : new Rgba32((byte)MathF.Round(first.R + (second.R - first.R) * blend), (byte)MathF.Round(first.G + (second.G - first.G) * blend), (byte)MathF.Round(first.B + (second.B - first.B) * blend), 255);
            }
            gpuSkyUpdates!.PublishFull(gpuSkyTexture);
            gpuSkyColors = fallbackColors;
            gpuSkyGradient = nativeGradient;
        }
        TriangleMaterial material = new(gpuSkyTexture, TriangleBlend.Replace, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp)
        {
            ColorGrade = ColorGrade
        };
        TriangleVertex a = new(Vector2.Zero, 0, 1, Vector2.Zero, Vector4.One);
        TriangleVertex b = new(new Vector2(Width, 0), 0, 1, Vector2.UnitX, Vector4.One);
        TriangleVertex c = new(new Vector2(0, Height), 0, 1, Vector2.UnitY, Vector4.One);
        TriangleVertex d = new(new Vector2(Width, Height), 0, 1, Vector2.One, Vector4.One);
        renderer.Draw(a, b, c, material);
        renderer.Draw(c, b, d, material);
    }

    private void DrawGpuTriangle(ScreenVertex a, ScreenVertex b, ScreenVertex c, PixelImage texture, bool transparent, TriangleBlend? blend = null, bool? nativeParticlePass = null, Vector3 terrainNormal = default)
    {
        static TriangleVertex Convert(ScreenVertex vertex)
        {
            return new TriangleVertex(new Vector2(vertex.X, vertex.Y), vertex.NativeOrderingReciprocal ?? vertex.ReciprocalZ, vertex.ReciprocalZ, vertex.UvOverZ / vertex.ReciprocalZ, vertex.ColorOverZ / vertex.ReciprocalZ ?? Vector4.One);
        }
        TriangleMaterial material = TerrainMaterial(texture, transparent) with { ColorGrade = GradeTerrain(terrainNormal) };
        if (blend is { } mode)
        {
            material = material with { Blend = mode, DepthComparison = mode == TriangleBlend.Subtract ? TriangleDepthComparison.GreaterEqual : TriangleDepthComparison.Greater, DepthWrite = false, FogStart = 0, FogEnd = 0, AlphaMultiplier = 1, ColorGrade = default };
        }
        if (nativeParticlePass is bool stpPass)
        {
            material = material with
            {
                Blend = stpPass ? blend!.Value : TriangleBlend.Replace,
                DepthComparison = TriangleDepthComparison.GreaterEqual,
                DepthWrite = !stpPass,
                MinimumAlpha = stpPass ? 1f / 255 : 0.75f,
                MaximumAlpha = stpPass ? 0.75f : 1,
                FogStart = 0,
                FogEnd = 0,
                AlphaMultiplier = 1
            };
        }
        TriangleRenderer!.Draw(Convert(a), Convert(b), Convert(c), material);
    }

    private Memoria.FF8.Resources.SceneColorGrade GradeTerrain(Vector3 normal)
    {
        float shade = SceneSun.Multiplier(normal);
        return shade == 1 ? ColorGrade : ColorGrade with { LinearTint = (ColorGrade.LinearTint ?? Vector3.One) * shade };
    }

    private TriangleMaterial TerrainMaterial(PixelImage texture, bool transparent)
    {
        return new TriangleMaterial(texture, transparent ? TriangleBlend.Alpha : TriangleBlend.Replace, TriangleDepthComparison.Greater, !transparent, Sampler: TriangleSampler.PointClamp)
        {
            AlphaMultiplier = transparent ? 0.5f : 1,
            DepthMapping = TriangleDepthMapping.Positive,
            DepthScale = 1,
            MinimumReciprocalW = 1 / far,
            FogColor = new Vector3(fog.R, fog.G, fog.B) / 255,
            FogStart = far * 0.6f,
            FogEnd = far,
            ColorGrade = ColorGrade
        };
    }
}
