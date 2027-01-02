using System.Numerics;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9WorldRenderer
{
    private readonly Dictionary<WorldMaterial, TriangleDetail> details = [];

    private TriangleDetail? Detail(WorldMaterial surface)
    {
        if (surface.Detail is not UnityTexture2D detail || surface.Shader is not ("WorldMap/Terrain" or "WorldMap/TerrainQuicksand"))
        {
            return null;
        }
        if (details.TryGetValue(surface, out TriangleDetail? cached))
        {
            return cached;
        }

        UnityMaterial material = surface.Properties;
        UnityTextureBinding main = material.Textures["_MainTex"];
        UnityTextureBinding second = material.Textures["_DetailTex"];
        float distance = material.Floats["_DetailMinDistance"];
        if (main.Scale.X == 0 || main.Scale.Y == 0 || !float.IsFinite(distance) || distance >= 1)
        {
            throw new InvalidDataException($"Invalid detail projection for {surface.Name}.");
        }

        // Mesh vertices already carry the main layer's transform and a top-left
        // origin. Compose the inverse with the detail transform in that space.
        Vector2 scale = second.Scale / main.Scale;
        Vector2 offset = second.Offset - main.Offset * scale;
        offset.Y = 1 - scale.Y - offset.Y;
        TriangleDetail layer = new(textures.Get(detail), scale, offset, 1 / (1 - distance), 1 - material.Floats["_AlphaDetail"], material.Floats["_Brightness"]) { ProjectedDepth = true, Sampler = detail.Sampler() };
        details.Add(surface, layer);
        return layer;
    }
}
