using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

/// <summary>Consecutive camera offsets in logical pixels. A cut or a native-rate frame supplies a single offset.</summary>
internal readonly record struct FieldCameraMotion(Vector2 Previous, Vector2 Current, float Fraction)
{
    public FieldCameraMotion(Vector2 offset) : this(offset, offset, 1)
    {
    }

    public Vector2 Sample => Vector2.Lerp(Previous, Current, Fraction);
}

/// <summary>Camera corrections in logical pixels and visible horizontal edges in output pixels.</summary>
internal readonly record struct FieldViewport(float PreviousShift, float CurrentShift, float Shift, float Left, float Right)
{
    public static FieldViewport Track(float outputWidth, float origin, float scale, float imageLeft, float imageRight, FieldCameraMotion motion)
    {
        float width = (imageRight - imageLeft) * scale;
        float margin = Math.Max(0, (outputWidth - width) * 0.5f);
        // Constrain the two committed poses before blending. Clamping a blended
        // target instead makes the camera stop partway through a rendered step.
        float previous = Correction(motion.Previous.X);
        float current = Correction(motion.Current.X);
        return new FieldViewport(previous, current, float.Lerp(previous, current, motion.Fraction), margin, outputWidth - margin);

        float Correction(float scroll)
        {
            float left = origin + (imageLeft + scroll) * scale;
            float constrained = width < outputWidth ? margin : Math.Clamp(left, outputWidth - width, 0);
            return (constrained - left) / scale;
        }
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
