using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Selected native stage operands. The host clock owns the number of stage callbacks.</summary>
public sealed record NativeBattleStageMotion(
    [property: JsonRequired] int SkyRotationShift,
    [property: JsonRequired] int TextureFrameShift,
    [property: JsonRequired] int ShakePhaseBit,
    [property: JsonRequired] int PulseAngleStep,
    [property: JsonRequired] int ColorTransitionTicks,
    [property: JsonRequired] int ColorTransitionShift,
    [property: JsonRequired] int WindDurationUnit,
    [property: JsonRequired] int WindCameraAngleStep,
    [property: JsonRequired] int VertexSineScale,
    [property: JsonRequired] int VertexBias)
{
    internal const int MaximumColorTransitionTicks = 40;
    public static NativeBattleStageMotion Original { get; } = new(3, 3, 0, 128, 5, 12, 30, 8, 4, 0x4000);
    internal int ShakePhaseMask => 1 << ShakePhaseBit;

    public void Validate()
    {
        if (SkyRotationShift is < 0 or > 12 || TextureFrameShift is < 0 or > 7 || ShakePhaseBit is < 0 or > 8 || PulseAngleStep is < 1 or > 4096 ||
            ColorTransitionTicks is < 1 or > MaximumColorTransitionTicks || ColorTransitionShift is < 0 or > 12 || (ColorTransitionTicks << ColorTransitionShift) != (5 << 12) ||
            WindDurationUnit is < 1 or > 1024 || WindCameraAngleStep is < 1 or > 4096 || VertexSineScale is < 1 or > 64 || VertexBias is < 0 or > ushort.MaxValue)
        {
            throw new InvalidDataException("Native stage motion requires bounded angle, clock and deformation operands and a complete color transition.");
        }
    }

    internal int ColorFraction(int counter) => (counter << ColorTransitionShift) / 5;

    internal void ValidateColorCounters(int fade, int pulse, int strips)
    {
        if (fade < 0 || fade > ColorTransitionTicks || pulse < 0 || pulse > ColorTransitionTicks || strips < 0 || strips > ColorTransitionTicks)
        {
            throw new InvalidDataException("Native stage color counters leave their selected transition range.");
        }
    }
}
