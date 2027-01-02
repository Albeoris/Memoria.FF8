using Microsoft.Xna.Framework;

namespace Memoria.FF8.TitleScene;

/// <summary>Travelling mist beneath the airship, in design pixels at a frame height of 941.</summary>
public static class PrimaVistaMotion
{
    internal const float SwellLength = 1280f;
    internal const float RippleLength = 740f;

    /// <summary>Samples the displacement down the screen at a horizontal offset from the ship's centre.</summary>
    public static float WaveHeight(float x, double seconds)
    {
        Vector4 coefficients = WaveCoefficients(seconds);
        (float swellSin, float swellCos) = MathF.SinCos(MathF.Tau * x / SwellLength);
        (float rippleSin, float rippleCos) = MathF.SinCos(MathF.Tau * x / RippleLength);
        return Vector4.Dot(coefficients, new Vector4(swellCos, swellSin, rippleCos, rippleSin));
    }

    // Expand sin(time + position) so the foreground shader shares the ship's phases.
    internal static Vector4 WaveCoefficients(double seconds)
    {
        (double swellSin, double swellCos) = Math.SinCos(Math.Tau * (seconds % 7.6 / 7.6));
        (double rippleSin, double rippleCos) = Math.SinCos(Math.Tau * (seconds % 4.7 / 4.7) + 1.6);
        return new Vector4((float)(8 * swellSin), (float)(8 * swellCos), (float)(2 * rippleSin), (float)(2 * rippleCos));
    }
}
