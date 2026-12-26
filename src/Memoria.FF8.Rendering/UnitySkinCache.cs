using System.Numerics;
using System.Runtime.CompilerServices;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

/// <summary>For immediate submission. Vertex storage is reused when the next actor shares a model.</summary>
internal sealed class UnitySkinCache
{
    private readonly ConditionalWeakTable<UnityModel, UnitySkin> skins = new();

    public IReadOnlyList<UnityModelPart> Update(UnityModel model, ReadOnlySpan<Matrix4x4> transforms)
    {
        return skins.GetValue(model, static key => new UnitySkin(key)).Update(transforms);
    }
}
