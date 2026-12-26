using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public readonly record struct WorldSoundSource(int X, int Z, int Selector)
{
    public int Distance(Vector3 actor)
    {
        int dx = ((int)actor.X >> 8) - (X >> 8);
        int dz = ((int)actor.Z >> 8) - (Z >> 8);
        return (int)MathF.Sqrt(dx * dx + dz * dz);
    }
}

public sealed record WorldLandmarks(Vector3 Windmill, Vector3 Twister, Vector3 Core, Vector3 Storm, IReadOnlyList<WorldSoundSource> Sources, IReadOnlyList<int> Music, WorldTreeOcclusion Tree)
{
    public int Track(int request, int scenario, int disc)
    {
        int index = request switch
        {
            0 when disc == 4 => 3,
            0 when scenario is >= 9600 and < 9890 => 4,
            0 when scenario is >= 9890 and < 9910 => 5,
            _ => request
        };
        return Music[index];
    }
}

public enum WorldEffect
{
    Windmill,
    Core,
    Twister,
    Spiral0,
    Spiral1,
    Spiral2,
    Black,
    Sphere1,
    Sphere2,
    Arch,
    Thunder1,
    Thunder2
}

public sealed record WorldEffectModel(UnityModelPart Mesh, UnityShaderPass Pass);

public sealed partial class WorldResources
{
    private readonly Dictionary<WorldEffect, WorldEffectModel> effects = [];

    public WorldEffectModel EffectModel(WorldEffect effect)
    {
        if (effects.TryGetValue(effect, out WorldEffectModel? model))
        {
            return model;
        }

        string path = Root + "prefabs/effects/kworldpackeffect" + effect.ToString().ToLowerInvariant() + ".prefab";
        if (!archive.Assets.TryGetValue(path, out UnityObject? source))
        {
            throw new InvalidDataException($"Missing world landmark {effect}.");
        }
        IReadOnlyList<UnityModelPart> parts = UnityModel.Read(archive, source).Pose();
        if (parts.Count != 1 || parts[0].Texture == null || parts[0].Material?.Properties is not UnityMaterial material ||
            material.Shader.FileId != 0 || !archive.Objects.TryGetValue(material.Shader.PathId, out UnityObject? shader))
        {
            throw new InvalidDataException($"Invalid world landmark {effect}.");
        }
        model = new WorldEffectModel(parts[0], UnityShaderPass.Read(archive.ReadShader(shader)));
        effects.Add(effect, model);
        return model;
    }
}
