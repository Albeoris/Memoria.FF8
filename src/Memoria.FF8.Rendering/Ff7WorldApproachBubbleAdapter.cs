using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed record Ff7WorldBubbleVisual(Vector3 Position, int Age);

internal sealed class Ff7WorldApproachBubbleAdapter
{
    private const int TextureX = 0x30;
    private const int TextureWidth = 8;
    private const int TextureHeight = 16;
    private readonly PixelImage image;
    private readonly Vector2 topLeft;
    private readonly Vector2 bottomRight;

    public Ff7WorldApproachBubbleAdapter(PcTexture texture)
    {
        if (texture.Width < TextureX + TextureWidth || texture.Height < TextureHeight)
        {
            throw new InvalidDataException("FFVII world approach bubble requires its original indexed texture.");
        }
        image = Ff7WorldEffectsAdapter.DecodeSpritePalette(texture, 1);
        topLeft = new(TextureX / (float)texture.Width, 0);
        bottomRight = new((TextureX + TextureWidth) / (float)texture.Width, TextureHeight / (float)texture.Height);
    }

    public void Draw(ITriangleRenderer renderer, Ff7WorldView view, Vector3 focus, Ff7WorldBubbleVisual bubble)
    {
        Vector3 position = bubble.Position;
        if (Math.Abs(position.X - focus.X) >= 30000 || Math.Abs(position.Z - focus.Z) >= 30000)
        {
            return;
        }
        Vector3 point = view.ToCamera(position);
        if (point.Z <= 0)
        {
            return;
        }
        float depth = 1 / point.Z;
        float scale = view.Focal * depth;
        float halfSize = 128 * scale;
        Vector2 center = new(view.Width / 2f + point.X * scale, view.Height / 2f + point.Y * scale);
        Vector4 color = new(0, 0, 0, (128 - bubble.Age) / 255f);
        TriangleMaterial material = new(image, TriangleBlend.Alpha, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp)
        {
            DepthMapping = TriangleDepthMapping.Positive,
            DepthScale = 1
        };
        TriangleVertex a = new(center + new Vector2(-halfSize, -halfSize), depth, 1, topLeft, color);
        TriangleVertex b = new(center + new Vector2(halfSize, -halfSize), depth, 1, new(bottomRight.X, topLeft.Y), color);
        TriangleVertex c = new(center + new Vector2(-halfSize, halfSize), depth, 1, new(topLeft.X, bottomRight.Y), color);
        TriangleVertex d = new(center + new Vector2(halfSize, halfSize), depth, 1, bottomRight, color);
        renderer.Draw(a, b, c, material);
        renderer.Draw(b, d, c, material);
    }
}
