using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SkiaSharp;
using Color = Microsoft.Xna.Framework.Color;
using Geometry = SkiaSharp.SKPath;
using Matrix = Microsoft.Xna.Framework.Matrix;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace Memoria.FF8.TitleScene;

/// <summary>
/// The supplied silver crest traced into contour paths, with system font outlines.
/// Contours become GPU triangles once; no image asset is loaded at runtime.
/// </summary>
public sealed partial class TitleArtworkRenderer : IDisposable
{
    private const string DefaultWordmark = "FINAL FANTASY VIII";
    private const string Ff7Wordmark = "FINAL FANTASY VII";
    private const string Ff9Wordmark = "FINAL FANTASY IX";
    private const float DesignWidth = 1600f;
    private const float DesignHeight = 900f;
    private readonly GraphicsDevice graphicsDevice;
    private readonly TitleSceneStyle style;
    private readonly BasicEffect effect;
    private readonly VertexBuffer? metalBuffer;
    private readonly VertexBuffer? glintBuffer;
    private VertexBuffer? wordmarkBuffer;
    private readonly VertexBuffer wordmarkGlintBuffer;
    private readonly VertexBuffer[] sheenBuffers;
    private readonly int[] sheenPrimitiveCounts;
    private readonly int metalPrimitiveCount;
    private readonly int glintPrimitiveCount;
    private int wordmarkPrimitiveCount;
    private readonly int wordmarkGlintPrimitiveCount;
    private string? requestedWordmark;
    private string? renderedWordmark;
    private RenderTarget2D? artworkSurface;
    private SpriteBatch? artworkBatch;
    private bool disposed;

    public TitleArtworkRenderer(GraphicsDevice graphicsDevice, TitleSceneStyle style = TitleSceneStyle.FinalFantasyVIII, string? wordmark = null)
    {
        ArgumentNullException.ThrowIfNull(graphicsDevice);
        if (!Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(style), style, "Unknown title scene style.");
        }
        this.graphicsDevice = graphicsDevice;
        this.style = style;
        effect = new BasicEffect(graphicsDevice)
        {
            VertexColorEnabled = true,
            TextureEnabled = false,
            LightingEnabled = false
        };

        List<VertexPositionColor> metal = [];
        List<VertexPositionColor> glints = [];
        if (style == TitleSceneStyle.FinalFantasyVIII)
        {
            using Geometry crest = BuildCrest(metal, glints);
            metalBuffer = CreateBuffer(metal);
            glintBuffer = CreateBuffer(glints);
            metalPrimitiveCount = metal.Count / 3;
            glintPrimitiveCount = glints.Count / 3;
            (sheenBuffers, sheenPrimitiveCounts) = BuildSheen(crest);
        }
        else
        {
            sheenBuffers = [];
            sheenPrimitiveCounts = [];
        }
        glints.Clear();
        if (style == TitleSceneStyle.FinalFantasyIX)
        {
            AddStroke(glints, "M 92,558 L 1508,558", 0.8, new Color(236, 187, 105, 166));
        }
        else
        {
            AddStroke(glints, style == TitleSceneStyle.FinalFantasyVII ? "M 128,568 L 1472,568" : "M 128,530 L 1472,530", 0.55, new Color(188, 207, 224, 95));
        }
        wordmarkGlintBuffer = CreateBuffer(glints);
        wordmarkGlintPrimitiveCount = glints.Count / 3;
        SetWordmark(wordmark);
    }

    /// <summary>Applies the localized FFVIII wordmark using the original vector materials.</summary>
    public void SetWordmark(string? wordmark)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        string fallback = style switch
        {
            TitleSceneStyle.FinalFantasyVII => Ff7Wordmark,
            TitleSceneStyle.FinalFantasyIX => Ff9Wordmark,
            _ => DefaultWordmark
        };
        string requested = style != TitleSceneStyle.FinalFantasyVIII || string.IsNullOrWhiteSpace(wordmark) ? fallback : wordmark;
        if (requested == requestedWordmark)
        {
            return;
        }

        using SKTypeface typeface = SKTypeface.FromFamilyName("Times New Roman");
        using SKFont font = new(typeface, 120);
        string accepted = SupportsWordmark(font, requested) ? requested : fallback;
        if (accepted != renderedWordmark)
        {
            List<VertexPositionColor> metal = [];
            BuildWordmark(metal, style, font, accepted);
            VertexBuffer replacement = CreateBuffer(metal);
            wordmarkBuffer?.Dispose();
            wordmarkBuffer = replacement;
            wordmarkPrimitiveCount = metal.Count / 3;
            renderedWordmark = accepted;
        }
        requestedWordmark = requested;
    }

    /// <summary>Draws the artwork, optionally preserving multisample coverage when drawing onto a single-sample backbuffer.</summary>
    public void Draw(Rectangle bounds, double seconds, int backBufferArtworkSamples = 0)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        if (backBufferArtworkSamples > graphicsDevice.PresentationParameters.MultiSampleCount && graphicsDevice.GetRenderTargets().Length == 0)
        {
            graphicsDevice.Adapter.QueryRenderTargetFormat(graphicsDevice.GraphicsProfile, SurfaceFormat.Color, DepthFormat.None, backBufferArtworkSamples, out _, out _, out int samples);
            if (samples > graphicsDevice.PresentationParameters.MultiSampleCount)
            {
                DrawMultisampled(bounds, seconds, samples);
                return;
            }
        }

        DrawArtwork(bounds, seconds);
    }

    private void DrawMultisampled(Rectangle bounds, double seconds, int samples)
    {
        Viewport previousViewport = graphicsDevice.Viewport;
        Rectangle previousScissor = graphicsDevice.ScissorRectangle;
        BlendState previousBlend = graphicsDevice.BlendState;
        DepthStencilState previousDepth = graphicsDevice.DepthStencilState;
        RasterizerState previousRasterizer = graphicsDevice.RasterizerState;
        SamplerState previousSampler = graphicsDevice.SamplerStates[0];
        Texture? previousTexture = graphicsDevice.Textures[0];
        if (artworkSurface is null || artworkSurface.Width != previousViewport.Width || artworkSurface.Height != previousViewport.Height || artworkSurface.MultiSampleCount != samples)
        {
            artworkSurface?.Dispose();
            artworkSurface = new RenderTarget2D(graphicsDevice, previousViewport.Width, previousViewport.Height, false, SurfaceFormat.Color, DepthFormat.None, samples, RenderTargetUsage.DiscardContents);
        }
        artworkBatch ??= new SpriteBatch(graphicsDevice);
        bool targetRestored = false;
        try
        {
            graphicsDevice.SetRenderTarget(artworkSurface);
            graphicsDevice.Clear(Color.Transparent);
            DrawArtwork(bounds, seconds);
            RestoreBackBuffer();
            targetRestored = true;
            graphicsDevice.Viewport = previousViewport;
            graphicsDevice.ScissorRectangle = previousScissor;
            // AlphaBlend accumulates premultiplied artwork and coverage over transparent samples.
            artworkBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            artworkBatch.Draw(artworkSurface, new Rectangle(0, 0, previousViewport.Width, previousViewport.Height), Color.White);
            artworkBatch.End();
        }
        finally
        {
            if (!targetRestored)
            {
                RestoreBackBuffer();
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

    private void RestoreBackBuffer()
    {
        PresentationParameters presentation = graphicsDevice.PresentationParameters;
        RenderTargetUsage previousUsage = presentation.RenderTargetUsage;
        try
        {
            // The backdrop was already drawn before this transparent artwork layer.
            presentation.RenderTargetUsage = RenderTargetUsage.PreserveContents;
            graphicsDevice.SetRenderTarget(null);
        }
        finally
        {
            presentation.RenderTargetUsage = previousUsage;
        }
    }

    private void DrawArtwork(Rectangle bounds, double seconds)
    {
        BlendState previousBlend = graphicsDevice.BlendState;
        DepthStencilState previousDepth = graphicsDevice.DepthStencilState;
        RasterizerState previousRasterizer = graphicsDevice.RasterizerState;
        SamplerState previousSampler = graphicsDevice.SamplerStates[0];
        try
        {
            graphicsDevice.BlendState = BlendState.AlphaBlend;
            graphicsDevice.DepthStencilState = DepthStencilState.None;
            graphicsDevice.RasterizerState = RasterizerState.CullNone;
            float crestScale = Math.Min(bounds.Height / DesignHeight, bounds.Width * 0.6f / 300f);
            effect.World = Matrix.CreateScale(crestScale, crestScale, 1f) * Matrix.CreateTranslation(bounds.Center.X - 800f * crestScale, bounds.Y + bounds.Height * 0.08f - 72f * crestScale, 0f);
            effect.View = Matrix.Identity;
            effect.Projection = Matrix.CreateOrthographicOffCenter(0f, graphicsDevice.Viewport.Width, graphicsDevice.Viewport.Height, 0f, -1f, 1f);
            float light = (float)TitleSceneAnimation.LightIntensity(seconds);
            float pulse = Math.Clamp((light - 0.78f) / 0.44f, 0f, 1f);
            effect.DiffuseColor = new Vector3(0.94f + pulse * 0.06f);
            effect.Alpha = 1f;
            DrawBuffer(metalBuffer, metalPrimitiveCount);
            effect.DiffuseColor = Vector3.One;
            effect.Alpha = 0.26f + pulse * 0.24f;
            DrawBuffer(glintBuffer, glintPrimitiveCount);
            float sheenCenter = (float)(TitleSceneAnimation.MotionSeconds(seconds) / 16.0 % 1.0) * sheenBuffers.Length;
            for (int index = 0; index < sheenBuffers.Length; index++)
            {
                float distance = MathF.Abs(index - sheenCenter);
                distance = Math.Min(distance, sheenBuffers.Length - distance);
                float alpha = (MathF.Exp(-distance * distance * 0.16f) * 0.07f + MathF.Exp(-distance * distance * 0.65f) * 0.11f) * (0.7f + pulse * 0.8f);
                if (alpha > 0.004f)
                {
                    effect.Alpha = alpha;
                    DrawBuffer(sheenBuffers[index], sheenPrimitiveCounts[index]);
                }
            }

            float wordmarkScale = Math.Min(bounds.Width / DesignWidth, bounds.Height / DesignHeight);
            float wordmarkTop = style == TitleSceneStyle.FinalFantasyIX ? 522f : 469f;
            effect.World = Matrix.CreateScale(wordmarkScale, wordmarkScale, 1f) * Matrix.CreateTranslation(bounds.Center.X - 800f * wordmarkScale, bounds.Y + bounds.Height * (wordmarkTop / DesignHeight) - 469f * wordmarkScale, 0f);
            effect.DiffuseColor = new Vector3(0.96f + pulse * 0.04f);
            effect.Alpha = 1f;
            DrawBuffer(wordmarkBuffer, wordmarkPrimitiveCount);
            effect.DiffuseColor = Vector3.One;
            effect.Alpha = 0.29f + pulse * 0.22f;
            DrawBuffer(wordmarkGlintBuffer, wordmarkGlintPrimitiveCount);
        }
        finally
        {
            graphicsDevice.BlendState = previousBlend;
            graphicsDevice.DepthStencilState = previousDepth;
            graphicsDevice.RasterizerState = previousRasterizer;
            graphicsDevice.SamplerStates[0] = previousSampler;
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        artworkSurface?.Dispose();
        artworkBatch?.Dispose();
        metalBuffer?.Dispose();
        glintBuffer?.Dispose();
        wordmarkBuffer?.Dispose();
        wordmarkGlintBuffer.Dispose();
        foreach (VertexBuffer buffer in sheenBuffers)
        {
            buffer.Dispose();
        }

        effect.Dispose();
    }

    private VertexBuffer CreateBuffer(List<VertexPositionColor> vertices)
    {
        VertexBuffer buffer = new(graphicsDevice, VertexPositionColor.VertexDeclaration, vertices.Count, BufferUsage.WriteOnly);
        buffer.SetData(vertices.ToArray());
        return buffer;
    }

    private void DrawBuffer(VertexBuffer? buffer, int primitiveCount)
    {
        if (buffer is null || primitiveCount == 0)
        {
            return;
        }

        graphicsDevice.SetVertexBuffer(buffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            graphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, primitiveCount);
        }
    }

    private static Geometry BuildCrest(List<VertexPositionColor> metal, List<VertexPositionColor> glints)
    {
        using Stream stream = typeof(TitleArtworkRenderer).Assembly.GetManifestResourceStream("Memoria.FF8.TitleScene.SilverCrest.contours.json") ?? throw new InvalidOperationException("The embedded silver crest vector contours are missing.");
        using JsonDocument document = JsonDocument.Parse(stream);
        JsonElement root = document.RootElement;
        Geometry silhouette = ReadContours(root.GetProperty("silhouette"));
        AddGeometry(metal, silhouette, _ => new Color(16, 17, 19));
        foreach (JsonElement layer in root.GetProperty("layers").EnumerateArray())
        {
            int value = layer.GetProperty("value").GetInt32();
            Color silver = new((byte)Math.Max(0, value - 3), (byte)Math.Max(0, value - 1), (byte)value);
            using Geometry contours = ReadContours(layer.GetProperty("contours"));
            AddGeometry(metal, contours, _ => silver);
        }

        // Retain one very fine vector edge light, separate from the travelling sheen.
        using Geometry edgeLight = Stroke(silhouette, 0.22f);
        AddGeometry(glints, edgeLight, _ => new Color(230, 235, 242, 80));
        return silhouette;
    }

    private (VertexBuffer[] Buffers, int[] PrimitiveCounts) BuildSheen(Geometry crest)
    {
        List<VertexBuffer> buffers = [];
        List<int> primitiveCounts = [];
        for (int index = 0; index < 28; index++)
        {
            double left = 720 + index * 12;
            double right = left + 12;
            using Geometry slice = Geometry.ParseSvgPathData(FormattableString.Invariant($"M {left - 20},50 L {right - 20},50 L {right - 200},500 L {left - 200},500 Z"));
            using Geometry intersection = crest.Op(slice, SKPathOp.Intersect) ?? throw new InvalidOperationException("Cannot intersect the title sheen geometry.");
            List<VertexPositionColor> vertices = [];
            AddGeometry(vertices, intersection, _ => new Color(255, 255, 255));
            if (vertices.Count > 0)
            {
                buffers.Add(CreateBuffer(vertices));
                primitiveCounts.Add(vertices.Count / 3);
            }
        }

        return (buffers.ToArray(), primitiveCounts.ToArray());
    }

    private static bool SupportsWordmark(SKFont font, string wordmark)
    {
        if (wordmark.Length > 64)
        {
            return false;
        }
        foreach (Rune rune in wordmark.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                continue;
            }
            ushort glyph = font.GetGlyph(rune.Value);
            using Geometry? outline = glyph != 0 ? font.GetGlyphPath(glyph) : null;
            if (outline is null || outline.IsEmpty)
            {
                return false;
            }
        }
        return true;
    }

    private static void BuildWordmark(List<VertexPositionColor> metal, TitleSceneStyle style, SKFont font, string wordmark)
    {
        const double wordmarkWidth = 1344;
        const double minimumTracking = 3;
        using Geometry capital = font.GetTextPath("H");
        SKRect capBounds = capital.Bounds;
        float capHeight = style switch
        {
            TitleSceneStyle.FinalFantasyVII => 90f,
            TitleSceneStyle.FinalFantasyIX => 71f,
            _ => 50f
        };
        double scale = (double)capHeight / capBounds.Height;
        double horizontalScale = style switch
        {
            TitleSceneStyle.FinalFantasyVII => scale * 0.65,
            TitleSceneStyle.FinalFantasyIX => scale * 0.74,
            _ => scale
        };
        List<(Geometry Outline, double GapWeight)> glyphs = [];
        double naturalWidth = 0;
        double gapWeight = 0;
        bool wordSpace = false;
        int wordIndex = 0;
        foreach (Rune character in wordmark.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(character))
            {
                if (!wordSpace && glyphs.Count > 0)
                {
                    wordIndex++;
                }
                wordSpace = true;
                continue;
            }

            Geometry glyph = font.GetTextPath(character.ToString());
            double precedingGap = glyphs.Count == 0 ? 0 : wordSpace ? 2.4 : wordIndex == 2 && style != TitleSceneStyle.FinalFantasyIX ? 0.2 : 1.0;
            glyphs.Add((glyph, precedingGap));
            naturalWidth += glyph.Bounds.Width * horizontalScale;
            gapWeight += precedingGap;
            wordSpace = false;
        }

        double widthBudget = wordmarkWidth - minimumTracking * gapWeight;
        if (naturalWidth > widthBudget)
        {
            horizontalScale *= widthBudget / naturalWidth;
            naturalWidth = widthBudget;
        }
        double tracking = gapWeight > 0 ? (wordmarkWidth - naturalWidth) / gapWeight : 0;
        double cursor = gapWeight > 0 ? 128 : (DesignWidth - naturalWidth) / 2;
        using Geometry outline = new() { FillType = SKPathFillType.EvenOdd };
        foreach ((Geometry glyph, double precedingGap) in glyphs)
        {
            cursor += tracking * precedingGap;
            SKRect glyphBounds = glyph.Bounds;
            glyph.Transform(new SKMatrix((float)horizontalScale, 0, (float)(cursor - glyphBounds.Left * horizontalScale), 0, (float)scale, (float)(469 - capBounds.Top * scale), 0, 0, 1));
            outline.AddPath(glyph);
            glyph.Dispose();
            cursor += glyphBounds.Width * horizontalScale;
        }
        using Geometry shadow = new(outline);
        shadow.Transform(SKMatrix.CreateTranslation(0, 2.2f));
        using Geometry shadowStroke = Stroke(shadow, 2.7f);
        using Geometry outlineStroke = Stroke(outline, 1.1f);
        AddGeometry(metal, shadowStroke, _ => new Color(12, 18, 27, 155));
        AddGeometry(metal, outlineStroke, point => Silver(point, 0.77f));
        AddGeometry(metal, outline, point =>
        {
            float position = Math.Clamp(((float)point.Y - 469f) / capHeight, 0f, 1f);
            float brightness = 0.98f - position * 0.23f + MathF.Exp(-MathF.Pow((position - 0.51f) * 19f, 2f)) * 0.11f;
            return new Color(brightness, Math.Min(1f, brightness + 0.015f), Math.Min(1f, brightness + 0.025f));
        });
    }

    private static void AddStroke(List<VertexPositionColor> vertices, string path, double width, Color color)
    {
        using Geometry source = Geometry.ParseSvgPathData(path);
        using Geometry stroke = Stroke(source, (float)width);
        AddGeometry(vertices, stroke, _ => color);
    }

    private static Color Silver(VectorPoint point, float brightness)
    {
        float diagonal = (float)(point.X * 0.65 + point.Y * 0.43);
        float band = 0.47f + MathF.Sin(diagonal * 0.048f) * 0.29f + MathF.Pow(Math.Max(0f, MathF.Sin(diagonal * 0.048f + 0.8f)), 16f) * 0.33f;
        float value = Math.Clamp(band * brightness + 0.12f, 0.11f, 1f);
        return new Color(value * 0.94f, value * 0.975f, Math.Min(1f, value + 0.025f));
    }

    private static void AddGeometry(List<VertexPositionColor> vertices, Geometry geometry, Func<VectorPoint, Color> color, double sampleWidth = double.MaxValue)
    {
        List<Edge> edges = [];
        SortedSet<double> rows = [];
        foreach (VectorPoint[] contour in Flatten(geometry))
        {
            for (int index = 1; index < contour.Length; index++)
            {
                AddEdge(contour[index - 1], contour[index]);
            }
            if (contour.Length > 1)
            {
                AddEdge(contour[^1], contour[0]);
            }
        }

        double[] rowPositions = rows.ToArray();
        List<Edge> crossings = [];
        for (int row = 0; row < rowPositions.Length - 1; row++)
        {
            double top = rowPositions[row];
            double bottom = rowPositions[row + 1];
            if (bottom - top < 0.000001)
            {
                continue;
            }

            double middle = (top + bottom) * 0.5;
            crossings.Clear();
            foreach (Edge edge in edges)
            {
                if (middle > edge.Top && middle < edge.Bottom)
                {
                    crossings.Add(edge);
                }
            }

            crossings.Sort((left, right) => left.XAt(middle).CompareTo(right.XAt(middle)));
            for (int crossing = 0; crossing + 1 < crossings.Count; crossing += 2)
            {
                Edge left = crossings[crossing];
                Edge right = crossings[crossing + 1];
                int columns = Math.Max(1, (int)Math.Ceiling((right.XAt(middle) - left.XAt(middle)) / sampleWidth));
                for (int column = 0; column < columns; column++)
                {
                    double firstFraction = (double)column / columns;
                    double secondFraction = (double)(column + 1) / columns;
                    VectorPoint upperLeft = new(left.XAt(top) + (right.XAt(top) - left.XAt(top)) * firstFraction, top);
                    VectorPoint upperRight = new(left.XAt(top) + (right.XAt(top) - left.XAt(top)) * secondFraction, top);
                    VectorPoint lowerLeft = new(left.XAt(bottom) + (right.XAt(bottom) - left.XAt(bottom)) * firstFraction, bottom);
                    VectorPoint lowerRight = new(left.XAt(bottom) + (right.XAt(bottom) - left.XAt(bottom)) * secondFraction, bottom);
                    AddTriangle(upperLeft, upperRight, lowerLeft);
                    AddTriangle(lowerLeft, upperRight, lowerRight);
                }
            }
        }

        void AddEdge(VectorPoint first, VectorPoint second)
        {
            if (Math.Abs(first.Y - second.Y) < 0.000001)
            {
                return;
            }

            edges.Add(new Edge(first, second));
            rows.Add(first.Y);
            rows.Add(second.Y);
        }

        void AddTriangle(VectorPoint first, VectorPoint second, VectorPoint third)
        {
            vertices.Add(new VertexPositionColor(new Vector3((float)first.X, (float)first.Y, 0), Premultiply(color(first))));
            vertices.Add(new VertexPositionColor(new Vector3((float)second.X, (float)second.Y, 0), Premultiply(color(second))));
            vertices.Add(new VertexPositionColor(new Vector3((float)third.X, (float)third.Y, 0), Premultiply(color(third))));
        }
    }

    private static Geometry Stroke(Geometry source, float width)
    {
        using SKPaint paint = new() { Style = SKPaintStyle.Stroke, StrokeWidth = width };
        Geometry result = new();
        paint.GetFillPath(source, result);
        return result;
    }

    private readonly record struct VectorPoint(double X, double Y);

    private static IEnumerable<VectorPoint[]> Flatten(Geometry path)
    {
        // Preserve authored straight edges exactly. Curves are subdivided to a
        // fixed design-space tolerance before the existing scanline triangulator.
        using SKPath.Iterator iterator = path.CreateIterator(false);
        SKPoint[] points = new SKPoint[4];
        List<VectorPoint> contour = [];
        SKPathVerb verb;
        while ((verb = iterator.Next(points)) != SKPathVerb.Done)
        {
            switch (verb)
            {
                case SKPathVerb.Move:
                    if (contour.Count > 0)
                    {
                        yield return contour.ToArray();
                        contour.Clear();
                    }
                    contour.Add(new(points[0].X, points[0].Y));
                    break;
                case SKPathVerb.Line:
                    contour.Add(new(points[1].X, points[1].Y));
                    break;
                case SKPathVerb.Quad:
                case SKPathVerb.Conic:
                case SKPathVerb.Cubic:
                    double weight = verb == SKPathVerb.Conic ? iterator.ConicWeight() : 1;
                    VectorPoint Evaluate(double t)
                    {
                        double u = 1 - t;
                        if (verb == SKPathVerb.Cubic)
                        {
                            return new(u * u * u * points[0].X + 3 * u * u * t * points[1].X + 3 * u * t * t * points[2].X + t * t * t * points[3].X, u * u * u * points[0].Y + 3 * u * u * t * points[1].Y + 3 * u * t * t * points[2].Y + t * t * t * points[3].Y);
                        }
                        double denominator = u * u + 2 * weight * u * t + t * t;
                        return new((u * u * points[0].X + 2 * weight * u * t * points[1].X + t * t * points[2].X) / denominator, (u * u * points[0].Y + 2 * weight * u * t * points[1].Y + t * t * points[2].Y) / denominator);
                    }
                    void Subdivide(double from, double to, VectorPoint first, VectorPoint last, int depth)
                    {
                        double middle = (from + to) / 2;
                        VectorPoint midpoint = Evaluate(middle);
                        VectorPoint quarter = Evaluate((from * 3 + to) / 4);
                        VectorPoint thirdQuarter = Evaluate((from + to * 3) / 4);
                        double Error(VectorPoint point, double fraction) => Math.Max(Math.Abs(point.X - (first.X + (last.X - first.X) * fraction)), Math.Abs(point.Y - (first.Y + (last.Y - first.Y) * fraction)));
                        if (depth < 16 && Math.Max(Error(midpoint, 0.5), Math.Max(Error(quarter, 0.25), Error(thirdQuarter, 0.75))) > 0.08)
                        {
                            Subdivide(from, middle, first, midpoint, depth + 1);
                            Subdivide(middle, to, midpoint, last, depth + 1);
                        }
                        else
                        {
                            contour.Add(last);
                        }
                    }
                    Subdivide(0, 1, Evaluate(0), Evaluate(1), 0);
                    break;
            }
        }
        if (contour.Count > 0)
        {
            yield return contour.ToArray();
        }
    }

    private static Color Premultiply(Color color)
    {
        return Color.FromNonPremultiplied(color.R, color.G, color.B, color.A);
    }

    private readonly record struct Edge(VectorPoint First, VectorPoint Second)
    {
        public double Top => Math.Min(First.Y, Second.Y);
        public double Bottom => Math.Max(First.Y, Second.Y);

        public double XAt(double y)
        {
            return First.X + (Second.X - First.X) * ((y - First.Y) / (Second.Y - First.Y));
        }
    }
}
