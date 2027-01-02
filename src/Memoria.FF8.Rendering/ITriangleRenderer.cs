using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Rendering;

/// <summary>Screen-space geometry. Depth and color interpolate affinely; only UV uses ReciprocalW.</summary>
public readonly record struct TriangleVertex(Vector2 Position, float Depth, float ReciprocalW, Vector2 Uv, Vector4 Color)
{
    /// <summary>Optional screen-space rectangle and source texel rectangle for point-sampled atlas quads.</summary>
    public Vector4 TextureScreenRectangle { get; init; }
    public Vector4 TextureTexelRectangle { get; init; }
    /// <summary>Optional field attributes, interpolated using ReciprocalW by the lit field path.</summary>
    public Vector3 WorldPosition { get; init; }
    public Vector3 WorldNormal { get; init; }
}
public enum TriangleBlend
{
    Replace,
    Alpha,
    Add,
    AlphaAdd,
    HalfAdd,
    Subtract,
    QuarterAdd,
    SourceAlphaBoth,
    Screen,
    AlphaSubtract,
    PremultipliedAlpha,
    OneSourceAlpha
}
public enum TriangleDepthComparison
{
    Always,
    Less,
    LessEqual,
    Greater,
    GreaterEqual,
    Equal
}
public enum TriangleSampler
{
    PointClamp,
    PointWrap,
    LinearClamp,
    LinearWrap,
    CutoutLinearClamp,
    AlphaWeightedLinearClamp,
    LinearLegacyClamp,
    BilinearClamp,
    BilinearWrap
}
public enum TriangleDepthMapping
{
    Normalized,
    Positive
}

public enum SceneAlphaCoverage
{
    Legacy,
    Opaque,
    Mask,
    OpaqueCore,
    Fractional,
    Blend
}

/// <summary>Detail over the base UVs. The near-field weight is saturate(Range / cameraZ).
/// Luminance detail instead modulates the base brightness at any distance.</summary>
public sealed record TriangleDetail(PixelImage Texture, Vector2 Scale, Vector2 Offset, float Range, float Strength, float Brightness)
{
    public TriangleSampler Sampler { get; init; } = TriangleSampler.LinearWrap;
    public bool Luminance { get; init; }
    /// <summary>Use the perspective-correct interpolation of (1 - vertex depth) instead of reciprocal W.</summary>
    public bool ProjectedDepth { get; init; }
}

/// <summary>Fog density rises linearly below a horizontal plane. The camera height is relative to that plane.
/// VerticalAxis projects a camera-space ray onto world height, including camera roll. A positive radial range adds a second fade.</summary>
public sealed record TriangleFogProfile(float FocalLength, Vector3 VerticalAxis, float CameraHeight, float HeightDensity, Vector2 RadialRange = default);

public readonly record struct TriangleMaterial(PixelImage? Texture, TriangleBlend Blend = TriangleBlend.Replace, TriangleDepthComparison DepthComparison = TriangleDepthComparison.LessEqual, bool DepthWrite = true, float MinimumAlpha = 1f / 255, TriangleSampler Sampler = TriangleSampler.PointWrap)
{
    /// <summary>A device-local copy of a previous draw, mutually exclusive with Texture.</summary>
    public IFramebufferTexture? Framebuffer { get; init; }
    public TriangleDetail? Detail { get; init; }
    public bool DynamicTexture { get; init; }
    public bool TextureSelectsAlpha { get; init; } = true;
    public float MaximumAlpha { get; init; } = 1;
    public float AlphaMultiplier { get; init; } = 1;
    public bool PremultiplyAlpha { get; init; }
    /// <summary>Add vertex RGB relative to neutral gray instead of multiplying the texture.</summary>
    public bool SignedAdd { get; init; }
    /// <summary>Discard a fragment when every RGB channel weighted by its alpha is below this threshold.</summary>
    public float MinimumCoveredColor { get; init; }
    public float ActorOpacity { get; init; } = 1;
    public bool ActorOpacityReplacesAlpha { get; init; }
    public bool ColorWrite { get; init; } = true;
    public bool PreserveTargetAlpha { get; init; } = true;
    public bool CompositeTargetAlpha { get; init; }
    public bool PerspectiveDepth { get; init; }
    /// <summary>Keep texture interpolation inside covered primitives at multisampled edges without moving the depth evaluation point.</summary>
    public bool CentroidTextureSampling { get; init; }
    public Vector4? ClipRectangle { get; init; }
    public TriangleDepthMapping DepthMapping { get; init; }
    public float DepthScale { get; init; } = 1f / 65536;
    public Vector3 FogColor { get; init; }
    public TriangleFogProfile? FogProfile { get; init; }
    public float FogStart { get; init; }
    public float FogEnd { get; init; }
    public float MinimumReciprocalW { get; init; }
    public FieldLightingPass FieldLighting { get; init; }
    public SceneColorGrade ColorGrade { get; init; }
    public SceneDirectionalLighting SceneSun { get; init; }
    public SceneAlphaCoverage SceneCoverage { get; init; }
    public FieldSceneSampler SceneSampler { get; init; }
    public byte? NativeAlternatePaletteShift { get; init; }
}

/// <summary>A scene's ordered triangle stream, independent of its raster backend.</summary>
public interface ITriangleRenderer
{
    bool SupportsNativePointAlternatePalette => false;
    void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1);
    void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material);
    void End();
}

/// <summary>Ordered screen-space line segments using the same material and depth state as triangles.</summary>
public interface ILineRenderer
{
    void DrawLine(in TriangleVertex a, in TriangleVertex b, in TriangleMaterial material);
}

/// <summary>Optional exact native PC feedback sampling in the active scene.</summary>
public interface IBattlePcFramebufferCaptureRenderer
{
    NativeBattlePcFramebufferCaptureState CaptureBattlePcFramebuffer(NativeBattlePcFramebufferCaptureState previous, NativeBattlePcFramebufferCaptureProfile profile, NativeBattlePcRenderViewport viewport);
}

/// <summary>Retained PC capture pixels that can be materialized for CPU inspection.</summary>
public interface INativeBattlePcFramebufferCaptureSource
{
    NativeBattlePcFramebufferCaptureState ReadPixels(NativeBattlePcFramebufferCaptureState previous);
}

/// <summary>Optional presentation of the PC framebuffer feedback quad on the raster device.</summary>
public interface IBattlePcFramebufferTailRenderer
{
    INativeBattlePcFramebufferCaptureSource? TryDrawBattlePcFramebufferTail(INativeBattlePcFramebufferCaptureSource? previous, NativeBattlePcFramebufferCaptureProfile profile, NativeBattlePcRenderViewport viewport, ReadOnlySpan<TriangleVertex> vertices, TriangleBlend blend, uint diffuseArgb);
}

/// <summary>A retained screen texture. The caller owns its lifetime through the last submission that samples it.</summary>
public interface IFramebufferTexture : IDisposable
{
    int Width { get; }
    int Height { get; }
}

public enum FramebufferFormat
{
    Rgba32,
    Rgb24,
    Rgb565
}

/// <summary>Samples pixel centres on the rendering device without a round trip through system memory.</summary>
public interface IFramebufferTextureRenderer
{
    IFramebufferTexture CreateFramebufferTexture(int width, int height);
    void CaptureTexture(PixelBounds source, IFramebufferTexture destination, FramebufferFormat format = FramebufferFormat.Rgba32, bool flipY = false);
}

/// <summary>Optional readback of the active scene after pending triangles have been submitted.</summary>
public interface IFramebufferCaptureRenderer
{
    bool TryCaptureArgb(out uint[] pixels);

    bool TryCaptureArgb(int sourceWidth, int sourceHeight, PixelBounds sourceBounds, int destinationWidth, int destinationHeight, out uint[] pixels)
    {
        ValidateCaptureBounds(sourceWidth, sourceHeight, sourceBounds, destinationWidth, destinationHeight);
        if (!TryCaptureArgb(out uint[] source))
        {
            pixels = [];
            return false;
        }
        pixels = SampleArgbCentres(source, sourceWidth, sourceHeight, sourceBounds, destinationWidth, destinationHeight);
        return true;
    }

    static void ValidateCaptureBounds(int sourceWidth, int sourceHeight, PixelBounds sourceBounds, int destinationWidth, int destinationHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || destinationWidth <= 0 || destinationHeight <= 0 || sourceBounds.X < 0 || sourceBounds.Y < 0 || sourceBounds.Width <= 0 || sourceBounds.Height <= 0 || sourceBounds.X > sourceWidth - sourceBounds.Width || sourceBounds.Y > sourceHeight - sourceBounds.Height)
        {
            throw new InvalidDataException("Framebuffer centre capture requires positive dimensions and a complete crop inside its source raster.");
        }
        _ = checked(sourceWidth * sourceHeight);
        _ = checked(destinationWidth * destinationHeight);
    }

    static uint[] SampleArgbCentres(ReadOnlySpan<uint> source, int sourceWidth, int sourceHeight, PixelBounds sourceBounds, int destinationWidth, int destinationHeight)
    {
        ValidateCaptureBounds(sourceWidth, sourceHeight, sourceBounds, destinationWidth, destinationHeight);
        if (source.Length != checked(sourceWidth * sourceHeight))
        {
            throw new InvalidDataException("Framebuffer centre capture requires the complete current source raster.");
        }
        uint[] pixels = new uint[checked(destinationWidth * destinationHeight)];
        for (int y = 0; y < destinationHeight; y++)
        {
            int sourceY = sourceBounds.Y + Math.Min(sourceBounds.Height - 1, (int)(((long)y * 2 + 1) * sourceBounds.Height / (2L * destinationHeight)));
            for (int x = 0; x < destinationWidth; x++)
            {
                int sourceX = sourceBounds.X + Math.Min(sourceBounds.Width - 1, (int)(((long)x * 2 + 1) * sourceBounds.Width / (2L * destinationWidth)));
                pixels[y * destinationWidth + x] = source[sourceY * sourceWidth + sourceX];
            }
        }
        return pixels;
    }
}
