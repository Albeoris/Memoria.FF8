using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

/// <summary>Horizontal placement of the active camera image in output pixels, independent of script coordinates.</summary>
internal readonly record struct FieldViewport(float Shift, float Left, float Right)
{
    public static FieldViewport Place(float outputWidth, float imageLeft, float imageWidth)
    {
        if (imageWidth >= outputWidth)
        {
            float origin = Math.Clamp(imageLeft, outputWidth - imageWidth, 0);
            return new FieldViewport(origin - imageLeft, 0, outputWidth);
        }

        float margin = (outputWidth - imageWidth) * 0.5f;
        return new FieldViewport(margin - imageLeft, margin, outputWidth - margin);
    }

    public static PixelBounds Pixels(Vector4 clip)
    {
        // The field shader admits pixel centres on both edges of the active camera clip.
        int left = (int)MathF.Ceiling(clip.X - 0.5f);
        int top = (int)MathF.Ceiling(clip.Y - 0.5f);
        int right = (int)MathF.Floor(clip.Z + 0.5f);
        int bottom = (int)MathF.Floor(clip.W + 0.5f);
        return new PixelBounds(left, top, right - left, bottom - top);
    }
}
