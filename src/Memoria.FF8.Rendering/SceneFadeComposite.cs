using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public static class SceneFadeComposite
{
    internal static void Draw(ITriangleRenderer renderer, FieldFadeSample? fade, int width, int height, Vector4? clipRectangle = null)
    {
        if (fade is null || fade.Mode == NativeFadeDrawMode.None)
        {
            return;
        }
        TriangleBlend blend = fade.Mode switch
        {
            NativeFadeDrawMode.Add => TriangleBlend.Add,
            NativeFadeDrawMode.Subtract => TriangleBlend.Subtract,
            _ => TriangleBlend.Replace
        };
        Vector4 color = fade.Mode == NativeFadeDrawMode.Black ? new Vector4(0, 0, 0, 1) : new Vector4(fade.Color / 255, 1);
        TriangleMaterial material = new(null, blend, TriangleDepthComparison.Always, false) { ClipRectangle = clipRectangle };
        TrianglePrimitives.Quad(renderer, Vector2.Zero, new Vector2(width, height), 0, color, material, Vector2.One);
    }

    public static void Apply(byte[] rgba, NativeFadeDraw draw, int width = 0, PixelBounds? bounds = null)
    {
        Apply(rgba, FieldFadeSample.FromNative(draw), width, bounds);
    }

    public static void Apply(byte[] rgba, FieldFadeSample draw, int width = 0, PixelBounds? bounds = null)
    {
        draw.Validate();
        int start = bounds is PixelBounds clip ? (clip.Y * width + clip.X) * 4 : 0;
        int rowBytes = bounds is PixelBounds area ? area.Width * 4 : rgba.Length;
        int rows = bounds?.Height ?? 1;
        int stride = bounds.HasValue ? width * 4 : rgba.Length;
        if (draw.Mode == NativeFadeDrawMode.Black)
        {
            for (int row = 0; row < rows; row++)
            {
                int rowStart = start + row * stride;
                for (int offset = rowStart; offset < rowStart + rowBytes; offset += 4)
                {
                    rgba[offset] = 0;
                    rgba[offset + 1] = 0;
                    rgba[offset + 2] = 0;
                }
            }
            return;
        }
        Vector3 additive = draw.Mode == NativeFadeDrawMode.Add ? draw.Color : Vector3.Zero;
        Vector3 subtractive = draw.Mode == NativeFadeDrawMode.Subtract ? draw.Color : Vector3.Zero;
        if (additive == Vector3.Zero && subtractive == Vector3.Zero)
        {
            return;
        }
        Span<byte> red = stackalloc byte[256];
        Span<byte> green = stackalloc byte[256];
        Span<byte> blue = stackalloc byte[256];
        for (int value = 0; value < 256; value++)
        {
            red[value] = (byte)Math.Clamp(MathF.Round(value + additive.X - subtractive.X), 0, 255);
            green[value] = (byte)Math.Clamp(MathF.Round(value + additive.Y - subtractive.Y), 0, 255);
            blue[value] = (byte)Math.Clamp(MathF.Round(value + additive.Z - subtractive.Z), 0, 255);
        }
        for (int row = 0; row < rows; row++)
        {
            int rowStart = start + row * stride;
            for (int offset = rowStart; offset < rowStart + rowBytes; offset += 4)
            {
                rgba[offset] = red[rgba[offset]];
                rgba[offset + 1] = green[rgba[offset + 1]];
                rgba[offset + 2] = blue[rgba[offset + 2]];
            }
        }
    }
}
