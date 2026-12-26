using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Resources;

public readonly record struct ArenaSurface(int Object, int Group, int Material);

public sealed record ArenaTextureAnimation(FieldTextureTrack Track, bool Reverse)
{
    public Vector2 PixelOffset(int frame)
    {
        if (Track.Frames.Length != 0)
        {
            return Track.Frames[Track.Sample(frame % Track.Duration)] - Track.Target;
        }
        int rows = unchecked((short)((long)frame * Track.Rate >> 12));
        return new Vector2(0, Reverse ? -rows : rows);
    }
}

public sealed class ArenaProfiles
{
    internal HashSet<int> NativeScale { get; } = [];
    internal Dictionary<(int Arena, string Group, int Material), string> Materials { get; } = [];
    internal Dictionary<(int Arena, int Object), ArenaMotion> Motion { get; } = [];
    internal int ObjectTextures { get; set; }
    internal Dictionary<int, (int Group, int Material)> SecondaryScroll { get; } = [];
    internal (int Arena, int Track) ReversedScroll { get; set; }
    internal float ExpandedScale { get; set; }
    internal (int Arena, int Index, string Shader) SpecialObject { get; set; }

    public float SkyScale(int arena) => NativeScale.Contains(arena) ? 1 : ExpandedScale;

    public ArenaMotion Animation(int arena, int index)
    {
        return Motion.TryGetValue((arena, index), out ArenaMotion? track) ? track : throw new InvalidDataException($"Missing object animation {index} on arena {arena}.");
    }

    public string Shader(int arena, int index, string group, int material, string suffix)
    {
        if (index >= 0 && SpecialObject.Arena == arena && SpecialObject.Index == index)
        {
            return SpecialObject.Shader;
        }
        if (Materials.TryGetValue((arena, group, material), out string? shader))
        {
            return shader;
        }
        return "PSX/BattleMap_" + group + suffix;
    }
}

/// <summary>Local motion descriptors in 12-bit angle units. Spin rates are per second
/// unless a track uses the battle clock.</summary>
public sealed record ArenaMotion(Vector3 Center, float Yaw = 0, float Roll = 0, float YawRate = 0, float RollRate = 0, bool PerFrame = false, bool Inverse = false)
{
    public float WaveRate { get; init; }
    public float WaveScale { get; init; }
    public float WavePhase { get; init; }
    public int RollDivisor { get; init; }
    public int HeightDivisor { get; init; }
    public int PhaseOffset { get; init; }
    public int IntervalMask { get; init; }
    public int HeadingMask { get; init; }
    public int NoiseMask { get; init; }
}
