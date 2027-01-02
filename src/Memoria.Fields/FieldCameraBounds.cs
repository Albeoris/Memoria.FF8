using System.Numerics;

namespace Memoria.Fields;

/// <summary>Limits of the camera centre in the field's own projected coordinates.</summary>
public readonly record struct FieldCameraBounds(int MinX, int MaxX, int MinY, int MaxY)
{
    public static FieldCameraBounds FromImage(int left, int right, int lowY, int highY, int halfWidth, int halfHeight)
    {
        return new FieldCameraBounds(left + halfWidth, right - halfWidth, lowY + halfHeight, highY - halfHeight);
    }

    public Vector2 Midpoint => new((MinX + MaxX) / 2, (MinY + MaxY) / 2);

    public Vector2 Follow(Vector2 focus, bool unlocked)
    {
        return unlocked ? focus : Vector2.Clamp(focus, new Vector2(MinX, MinY), new Vector2(MaxX, MaxY));
    }

    public (short X, short Y) Follow(short x, short y)
    {
        // VII and VIII assign signed words after each comparison. The lower limit
        // wins when the image is narrower than the native window.
        return (FollowAxis(x, MinX, MaxX), FollowAxis(y, MinY, MaxY));
    }

    private static short FollowAxis(short value, int minimum, int maximum)
    {
        short capped = unchecked((short)Math.Min(value, maximum));
        return unchecked((short)Math.Max(capped, minimum));
    }
}
