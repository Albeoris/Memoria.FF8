using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SkiaSharp;

namespace Memoria.FF8.TitleScene;

/// <summary>Draws the animated title backdrop. Use on the graphics thread before beginning the host SpriteBatch.</summary>
public sealed class TitleSceneRenderer : IDisposable
{
    private const int MaximumSurfaceWidth = 1440;
    private const int MaximumSurfaceHeight = 1080;
    private readonly GraphicsDevice graphicsDevice;
    private readonly SpriteBatch spriteBatch;
    private readonly Texture2D source;
    private readonly PrimaVistaRenderer? ship;
    private readonly CrystalRenderer? crystal;
    private readonly Effect effect;
    private readonly TitleSceneStyle style;
    private readonly Vector2[] meteorTailOffsets = new Vector2[MeteorMotion.TailSampleCount];
    private RenderTarget2D? surface;
    private bool disposed;

    public TitleSceneRenderer(GraphicsDevice graphicsDevice, TitleSceneStyle style = TitleSceneStyle.FinalFantasyVIII)
    {
        ArgumentNullException.ThrowIfNull(graphicsDevice);
        if (graphicsDevice.GraphicsProfile != GraphicsProfile.HiDef)
        {
            throw new NotSupportedException("The title scene requires MonoGame GraphicsProfile.HiDef for its shaders.");
        }

        this.graphicsDevice = graphicsDevice;
        if (!Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(style));
        }

        this.style = style;
        string resource = style switch
        {
            TitleSceneStyle.FinalFantasyVII => "MeteorScene",
            TitleSceneStyle.FinalFantasyIX => "MistScene",
            _ => "TitleScene"
        };
        using var stream = typeof(TitleSceneRenderer).Assembly.GetManifestResourceStream($"Memoria.FF8.TitleScene.{resource}.mgfxo") ?? throw new InvalidOperationException("The embedded title scene effect is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        effect = new Effect(graphicsDevice, buffer.ToArray());
        spriteBatch = new SpriteBatch(graphicsDevice);
        if (style == TitleSceneStyle.FinalFantasyIX)
        {
            // Only the skyline goes to the GPU. The rest of the painting is outside the sprite rectangle.
            Rectangle skyline = new(1168, 48, 504, 488);
            source = LoadArtwork(graphicsDevice, "Alexandria", skyline);
            effect.Parameters["Skyline"].SetValue(new Vector4(skyline.X, skyline.Y, skyline.Width, skyline.Height));
            ship = new PrimaVistaRenderer(graphicsDevice);
            crystal = new CrystalRenderer(graphicsDevice);
        }
        else
        {
            source = new Texture2D(graphicsDevice, 1, 1);
            source.SetData(new[] { Color.White });
        }
    }

    internal static Texture2D LoadArtwork(GraphicsDevice device, string name, Rectangle? region = null)
    {
        using Stream stream = typeof(TitleSceneRenderer).Assembly.GetManifestResourceStream($"Memoria.FF8.TitleScene.{name}.png") ?? throw new InvalidDataException($"Missing title artwork {name}.");
        using SKCodec codec = SKCodec.Create(stream) ?? throw new InvalidDataException($"Invalid title artwork {name}.");
        SKImageInfo info = new(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using SKBitmap decoded = SKBitmap.Decode(codec, info) ?? throw new InvalidDataException($"Could not decode title artwork {name}.");
        if (region is not Rectangle area)
        {
            return UploadTexture(device, decoded);
        }

        using SKBitmap sprite = new(info.WithSize(area.Width, area.Height));
        using SKPixmap pixels = decoded.PeekPixels();
        if (!pixels.ReadPixels(sprite.Info, sprite.GetPixels(), sprite.RowBytes, area.X, area.Y))
        {
            throw new InvalidDataException($"Invalid sprite region for {name}.");
        }
        return UploadTexture(device, sprite);
    }

    private static Texture2D UploadTexture(GraphicsDevice device, SKBitmap bitmap)
    {
        Texture2D texture = new(device, bitmap.Width, bitmap.Height, true, SurfaceFormat.Color);
        SKBitmap? mip = null;
        try
        {
            texture.SetData(0, null, bitmap.Bytes, 0, bitmap.Info.BytesSize);
            for (int level = 1; level < texture.LevelCount; level++)
            {
                SKBitmap previous = mip ?? bitmap;
                SKImageInfo info = previous.Info.WithSize(Math.Max(1, previous.Width / 2), Math.Max(1, previous.Height / 2));
                SKBitmap next = previous.Resize(info, new SKSamplingOptions(SKFilterMode.Linear)) ?? throw new InvalidDataException("Could not generate the title texture mip chain.");
                mip?.Dispose();
                mip = next;
                texture.SetData(level, null, mip.Bytes, 0, info.BytesSize);
            }
            return texture;
        }
        catch
        {
            texture.Dispose();
            throw;
        }
        finally
        {
            mip?.Dispose();
        }
    }

    /// <summary>Selects an authoring view for the FFVII meteor. Ignored by the FFVIII scene.</summary>
    public MeteorLightingPass MeteorLighting { get; set; } = MeteorLightingPass.Full;

    /// <summary>Draws into the current render target. Bounds use the current viewport's local coordinates; time is supplied by the host.</summary>
    public void Draw(Rectangle bounds, double seconds)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }

        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        Vector4 meteorLightWeights = Vector4.One;
        if (style == TitleSceneStyle.FinalFantasyVII)
        {
            meteorLightWeights = MeteorLighting switch
            {
                MeteorLightingPass.Full => Vector4.One,
                MeteorLightingPass.Key => new Vector4(1f, 0f, 0f, 0f),
                MeteorLightingPass.Rim => new Vector4(0f, 1f, 0f, 0f),
                MeteorLightingPass.Fill => new Vector4(0f, 0f, 1f, 0f),
                MeteorLightingPass.KeyAndRim => new Vector4(1f, 1f, 0f, 0f),
                _ => throw new ArgumentOutOfRangeException(nameof(MeteorLighting), MeteorLighting, "Unknown meteor lighting pass.")
            };
        }

        EnsureSurface(bounds.Width, bounds.Height);
        var previousTargets = graphicsDevice.GetRenderTargets();
        var previousViewport = graphicsDevice.Viewport;
        var previousScissor = graphicsDevice.ScissorRectangle;
        var previousBlend = graphicsDevice.BlendState;
        var previousDepth = graphicsDevice.DepthStencilState;
        var previousRasterizer = graphicsDevice.RasterizerState;
        var previousSampler = graphicsDevice.SamplerStates[0];
        var previousTexture = graphicsDevice.Textures[0];
        var targetRestored = false;

        try
        {
            double time = style switch
            {
                TitleSceneStyle.FinalFantasyVIII => TitleSceneAnimation.MotionSeconds(seconds),
                TitleSceneStyle.FinalFantasyIX => seconds % 1024.0,
                _ => seconds
            };
            effect.Parameters["Time"].SetValue((float)time);
            if (style == TitleSceneStyle.FinalFantasyIX)
            {
                effect.Parameters["Wave"].SetValue(PrimaVistaMotion.WaveCoefficients(seconds));
                effect.Parameters["Frequency"].SetValue(new Vector2(MathF.Tau / PrimaVistaMotion.SwellLength, MathF.Tau / PrimaVistaMotion.RippleLength));
            }
            if (style == TitleSceneStyle.FinalFantasyVIII)
            {
                effect.Parameters["LightIntensity"].SetValue(TitleSceneAnimation.LightIntensity(seconds));
                effect.Parameters["VortexRotation"].SetValue(TitleSceneAnimation.VortexRotation(seconds));
                effect.Parameters["VortexTravel"].SetValue(TitleSceneAnimation.VortexTravel(seconds));
            }
            if (style == TitleSceneStyle.FinalFantasyVII)
            {
                effect.Parameters["MeteorLightWeights"].SetValue(meteorLightWeights);
                MeteorMotionSample motion = MeteorMotion.Sample(seconds);
                effect.Parameters["MeteorHeadOffset"].SetValue(ToFlightOffset(motion.ScreenOffset));
                effect.Parameters["MeteorFlameIntensity"].SetValue(MeteorMotion.SampleFlameIntensity(seconds));
                effect.Parameters["MeteorObjectAxisX"].SetValue(new Vector3(motion.AxisX.X, motion.AxisX.Y, motion.AxisX.Z));
                effect.Parameters["MeteorObjectAxisY"].SetValue(new Vector3(motion.AxisY.X, motion.AxisY.Y, motion.AxisY.Z));
                effect.Parameters["MeteorObjectAxisZ"].SetValue(new Vector3(motion.AxisZ.X, motion.AxisZ.Y, motion.AxisZ.Z));
                Span<System.Numerics.Vector2> tail = stackalloc System.Numerics.Vector2[MeteorMotion.TailSampleCount];
                MeteorMotion.FillTailScreenOffsets(seconds, tail);
                for (int index = 0; index < meteorTailOffsets.Length; index++)
                {
                    meteorTailOffsets[index] = ToFlightOffset(tail[index]);
                }
                effect.Parameters["MeteorTailOffsets"].SetValue(meteorTailOffsets);
            }
            effect.Parameters["Aspect"].SetValue((float)bounds.Width / bounds.Height);
            effect.Parameters["InverseHeight"].SetValue(1.0f / bounds.Height);
            graphicsDevice.SetRenderTarget(surface);
            effect.CurrentTechnique = effect.Techniques["Surface"];
            spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, effect);
            Rectangle surfaceBounds = new(0, 0, surface!.Width, surface.Height);
            spriteBatch.Draw(source, surfaceBounds, Color.White);
            spriteBatch.End();
            ship?.Draw(surfaceBounds, seconds);

            graphicsDevice.SetRenderTargets(previousTargets);
            targetRestored = true;
            graphicsDevice.Viewport = previousViewport;
            effect.CurrentTechnique = effect.Techniques["Composite"];
            spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, effect);
            spriteBatch.Draw(surface, bounds, Color.White);
            spriteBatch.End();
            crystal?.Draw(bounds, seconds);
        }
        finally
        {
            if (!targetRestored)
            {
                graphicsDevice.SetRenderTargets(previousTargets);
            }

            graphicsDevice.Viewport = previousViewport;
            graphicsDevice.ScissorRectangle = previousScissor;
            graphicsDevice.BlendState = previousBlend;
            graphicsDevice.DepthStencilState = previousDepth;
            graphicsDevice.RasterizerState = previousRasterizer;
            graphicsDevice.SamplerStates[0] = previousSampler;
            graphicsDevice.Textures[0] = previousTexture;
        }
    }

    private static Vector2 ToFlightOffset(System.Numerics.Vector2 screenOffset)
    {
        return new(0.94f * screenOffset.X - 0.341f * screenOffset.Y, 0.341f * screenOffset.X + 0.94f * screenOffset.Y);
    }

    private void EnsureSurface(int width, int height)
    {
        int widthCap = style == TitleSceneStyle.FinalFantasyIX ? 1920 : MaximumSurfaceWidth;
        var scale = Math.Min(1.0, Math.Min((double)widthCap / width, (double)MaximumSurfaceHeight / height));
        var targetWidth = Math.Max(1, (int)Math.Ceiling(width * scale));
        var targetHeight = Math.Max(1, (int)Math.Ceiling(height * scale));
        if (surface?.Width == targetWidth && surface.Height == targetHeight)
        {
            return;
        }

        surface?.Dispose();
        surface = new RenderTarget2D(graphicsDevice, targetWidth, targetHeight, false, SurfaceFormat.HalfVector4, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        surface?.Dispose();
        crystal?.Dispose();
        ship?.Dispose();
        source.Dispose();
        spriteBatch.Dispose();
        effect.Dispose();
    }
}
