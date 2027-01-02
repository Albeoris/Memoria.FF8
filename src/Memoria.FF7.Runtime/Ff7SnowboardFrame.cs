using System.Numerics;

namespace Memoria.FF7.Runtime;

public enum Ff7SnowboardPhase
{
    Intro,
    Playing,
    Finishing,
    FadeOut,
    Finished
}

/// <summary>Semantic order of the native rider draw table. Terrain and props can use the same model bank.</summary>
public enum Ff7SnowboardRiderPart
{
    Face,
    Board,
    Hip,
    Chest,
    Head,
    LeftArm,
    RightArm,
    LeftHand,
    RightHand,
    LeftThigh,
    RightThigh,
    LeftShin,
    RightShin,
    LeftBoot,
    RightBoot
}

public sealed record Ff7SnowboardModelInstance(int ModelIndex, Matrix4x4 Transform)
{
    public Ff7SnowboardRiderPart? RiderPart { get; init; }
    public int NativePrimitiveKind { get; init; }
    public int DrawArgument { get; init; }
}

public sealed record Ff7SnowboardFrame(long Tick, Ff7SnowboardPhase Phase, Vector3 RiderPositionQ12, Matrix4x4 View, Matrix4x4 Projection, IReadOnlyList<Ff7SnowboardModelInstance> Instances, byte FadeAlpha, int Course, int Segment, int Speed)
{
    public uint? OverlayArgb { get; init; }
}
