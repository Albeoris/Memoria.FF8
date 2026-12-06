using System.Numerics;

namespace Memoria.FF8.Runtime;

/// <summary>Corner sampling for one pair of immutable battle geometry endpoints.</summary>
public readonly struct NativeBattlePilotCornerSampler
{
    internal enum Selection : byte
    {
        Earlier,
        Later,
        EarlierCorners,
        Interpolate,
        Sprite
    }

    private readonly NativeBattlePilotGeometryReference first;
    private readonly NativeBattlePilotGeometryReference later;
    private readonly float alpha;
    private readonly Selection selection;
    private readonly NativeBattlePilotSpriteGeometry? earlierSprite;
    private readonly NativeBattlePilotSpriteGeometry? laterSprite;

    internal NativeBattlePilotCornerSampler(NativeBattlePilotGeometryReference earlier, NativeBattlePilotGeometryReference later, float alpha, Selection selection, NativeBattlePilotSpriteGeometry? earlierSprite = null, NativeBattlePilotSpriteGeometry? laterSprite = null)
    {
        first = selection == Selection.Later ? later : earlier;
        this.later = later;
        this.alpha = alpha;
        this.selection = selection;
        this.earlierSprite = earlierSprite;
        this.laterSprite = laterSprite;
    }

    internal bool KeepsEarlierGeometry => selection == Selection.Earlier;
    internal bool KeepsLaterGeometry => selection == Selection.Later;
    public bool IsPrepared => !first.IsEmpty;

    /// <summary>Returns the original vertex selectors when both corners use the same immutable posed topology.</summary>
    public bool TryGetIndexedPose(out NativeBattlePilotPoseSurface earlier, out NativeBattlePilotPoseSurface next, out ReadOnlyMemory<byte> selectors)
    {
        earlier = default;
        next = default;
        selectors = default;
        if (selection != Selection.Interpolate || !first.TryGetPoseSurface(out earlier, out int firstPolygon) ||
            !later.TryGetPoseSurface(out next, out int nextPolygon) || firstPolygon != nextPolygon || !earlier.SharesTopology(next))
        {
            return false;
        }
        selectors = earlier.PolygonVertexSelectors(firstPolygon);
        return true;
    }

    public Vector3 SampleCorner(int corner) => SampleCorner(corner, alpha);

    /// <summary>Sample the same selected endpoints at another interior phase of their interval.</summary>
    public Vector3 SampleCorner(int corner, float phase)
    {
        if (selection == Selection.Interpolate)
        {
            return Vector3.Lerp(first.Corner(corner), later.Corner(corner), phase);
        }
        if (selection == Selection.Sprite)
        {
            NativeBattlePilotSpriteGeometry a = earlierSprite!;
            NativeBattlePilotSpriteGeometry b = laterSprite!;
            Vector3 local = a.LocalCorner(corner);
            return Vector3.Lerp(a.Origin, b.Origin, phase) + local.X * Vector3.Lerp(a.AxisX, b.AxisX, phase) + local.Y * Vector3.Lerp(a.AxisY, b.AxisY, phase) + local.Z * Vector3.Lerp(a.AxisZ, b.AxisZ, phase);
        }
        return first.Corner(corner);
    }
}
