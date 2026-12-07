using System.Numerics;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class BattleFrameRecorder : ITriangleRenderer, ILineRenderer, IFramebufferCaptureRenderer, IBattlePcFramebufferCaptureRenderer, IBattlePcFramebufferTailRenderer
{
    internal const int MaximumDraws = 24576;
    private const int MaximumMaterials = 2048;
    private const int MaximumExtendedDraws = 2048;
    private readonly Draw[] rows = new Draw[MaximumDraws];
    private readonly ExtendedDraw[] extended = new ExtendedDraw[MaximumExtendedDraws];
    private readonly TriangleMaterial[] materials = new TriangleMaterial[MaximumMaterials];
    private readonly Dictionary<TriangleMaterial, int> materialIndices = new();
    private PixelBounds size;
    private Vector4 clear;
    private float clearDepth;
    private int materialCount;
    private int extendedCount;
    private int lastMaterial = -1;
    private bool begun;
    private bool complete;
    private bool rejected;

    public bool SupportsNativePointAlternatePalette { get; }
    internal int DrawCount { get; private set; }
    internal int MaterialCount => materialCount;
    internal int ExtendedCount => extendedCount;

    internal BattleFrameRecorder(bool supportsNativePointAlternatePalette)
    {
        SupportsNativePointAlternatePalette = supportsNativePointAlternatePalette;
    }

    internal bool IsComplete => complete;

    internal void Reset()
    {
        begun = false;
        complete = false;
        rejected = false;
        DrawCount = 0;
        materialIndices.Clear();
        Array.Clear(materials, 0, materialCount);
        materialCount = 0;
        extendedCount = 0;
        lastMaterial = -1;
    }

    public void Begin(int width, int height, Vector4 clearColor, float depth = 1)
    {
        if (begun)
        {
            throw Reject("The renderer opened another target inside one scene.");
        }
        begun = true;
        size = new(0, 0, width, height);
        clear = clearColor;
        clearDepth = depth;
    }

    void ITriangleRenderer.Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
    {
        Append(a, b, c, material, false);
    }

    public void DrawLine(in TriangleVertex a, in TriangleVertex b, in TriangleMaterial material)
    {
        Append(a, b, default, material, true);
    }

    private void Append(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material, bool line)
    {
        if (!begun || complete || rejected || DrawCount >= rows.Length)
        {
            throw Reject("The ordered draw stream exceeded its recording bounds.");
        }
        if (material.DynamicTexture)
        {
            throw Reject("The scene requires a dynamic texture transfer.", requiresLiveDevice: true);
        }
        Vector4 tint = material.ColorGrade.LinearTint is { } applied ? new(applied, 1) : default;
        int materialIndex = Material(material with { ColorGrade = material.ColorGrade with { LinearTint = null } });
        int extendedIndex = -1;
        if (HasExtendedVertex(a) || HasExtendedVertex(b) || !line && HasExtendedVertex(c))
        {
            if (extendedCount == extended.Length)
            {
                throw Reject("The ordered draw stream exceeded its extended vertex capacity.");
            }
            extendedIndex = extendedCount++;
            extended[extendedIndex] = new(a, b, c);
        }
        rows[DrawCount++] = new(new(a), new(b), new(c), tint, materialIndex, extendedIndex, line);
    }

    private int Material(in TriangleMaterial material)
    {
        if (lastMaterial >= 0 && materials[lastMaterial] == material)
        {
            return lastMaterial;
        }
        if (!materialIndices.TryGetValue(material, out int index))
        {
            if (material.Texture is { } texture && TextureRegionUpdates.Find(texture) is not null)
            {
                throw Reject("The scene requires a mutable texture source.", requiresLiveDevice: true);
            }
            if (materialCount == materials.Length)
            {
                throw Reject("The frame exceeded its material record capacity.");
            }
            index = materialCount++;
            materials[index] = material;
            materialIndices.Add(material, index);
        }
        lastMaterial = index;
        return index;
    }

    private static bool HasExtendedVertex(in TriangleVertex vertex)
    {
        return vertex.TextureScreenRectangle != default || vertex.TextureTexelRectangle != default || vertex.WorldPosition != default || vertex.WorldNormal != default;
    }

    public void End()
    {
        complete = begun && !rejected;
    }

    internal void Replay(ITriangleRenderer target, ILineRenderer lines)
    {
        if (!IsComplete)
        {
            throw new BattleFrameRecordingUnavailableException("The published frame has no completed ordered draw stream.");
        }
        target.Begin(size.Width, size.Height, clear, clearDepth);
        foreach (ref readonly Draw draw in rows.AsSpan(0, DrawCount))
        {
            TriangleMaterial material = materials[draw.Material];
            if (draw.LinearTint.W != 0)
            {
                Vector3 tint = new(draw.LinearTint.X, draw.LinearTint.Y, draw.LinearTint.Z);
                material = material with { ColorGrade = material.ColorGrade with { LinearTint = tint } };
            }
            if (draw.ExtendedIndex >= 0)
            {
                ref readonly ExtendedDraw vertices = ref extended[draw.ExtendedIndex];
                if (draw.Line)
                {
                    lines.DrawLine(vertices.A, vertices.B, material);
                }
                else
                {
                    target.Draw(vertices.A, vertices.B, vertices.C, material);
                }
            }
            else if (draw.Line)
            {
                lines.DrawLine(draw.A.Unpack(), draw.B.Unpack(), material);
            }
            else
            {
                target.Draw(draw.A.Unpack(), draw.B.Unpack(), draw.C.Unpack(), material);
            }
        }
        target.End();
    }

    public bool TryCaptureArgb(out uint[] pixels) => throw Reject("Scene recording requires a live framebuffer capture.", requiresLiveDevice: true);
    public NativeBattlePcFramebufferCaptureState CaptureBattlePcFramebuffer(NativeBattlePcFramebufferCaptureState previous, NativeBattlePcFramebufferCaptureProfile profile, NativeBattlePcRenderViewport viewport) => throw Reject("Scene recording requires native framebuffer feedback.", requiresLiveDevice: true);
    public INativeBattlePcFramebufferCaptureSource? TryDrawBattlePcFramebufferTail(INativeBattlePcFramebufferCaptureSource? previous, NativeBattlePcFramebufferCaptureProfile profile, NativeBattlePcRenderViewport viewport, ReadOnlySpan<TriangleVertex> vertices, TriangleBlend blend, uint diffuseArgb) => throw Reject("Scene recording requires native framebuffer tail submission.", requiresLiveDevice: true);

    private BattleFrameRecordingUnavailableException Reject(string reason, bool requiresLiveDevice = false)
    {
        complete = false;
        rejected = true;
        return new(reason, requiresLiveDevice);
    }

    private readonly record struct Draw(ScreenVertex A, ScreenVertex B, ScreenVertex C, Vector4 LinearTint, int Material, int ExtendedIndex, bool Line);
    private readonly record struct ExtendedDraw(TriangleVertex A, TriangleVertex B, TriangleVertex C);

    private readonly record struct ScreenVertex(Vector2 Position, float Depth, float ReciprocalW, Vector2 Uv, Vector4 Color)
    {
        internal ScreenVertex(in TriangleVertex vertex) : this(vertex.Position, vertex.Depth, vertex.ReciprocalW, vertex.Uv, vertex.Color) { }

        internal TriangleVertex Unpack() => new(Position, Depth, ReciprocalW, Uv, Color);
    }
}

internal sealed class BattleFrameRecordingUnavailableException(string message, bool requiresLiveDevice = false) : InvalidOperationException(message)
{
    internal bool RequiresLiveDevice { get; } = requiresLiveDevice;
}
