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

public enum WorldFogRange
{
    None,
    Scene,
    Actor
}

public sealed record WorldEffectModel(UnityModelPart Mesh, UnityShaderPass Pass)
{
    public WorldFogRange RadialFog { get; init; }

    internal static WorldEffectModel Read(UnityModelPart mesh, UnityShader shader)
    {
        UnityShaderLayout layout = UnityShaderLayout.Read(shader);
        if (layout.SubShaders.Count == 0)
        {
            throw new NotSupportedException($"World effect shader '{layout.Name}' requires a fallback.");
        }
        UnityShaderPassLayout pass = layout.SubShaders[0].Passes[0];
        // The global fog pass applies separately. Each vertex program can also
        // supply a radial fade from either the scene or the actor distances.
        WorldFogRange[] ranges = pass.DecodePrograms().Where(program => program.Source.Stage == "vp").Select(ReadFogRange).Distinct().ToArray();
        if (ranges.Length != 1)
        {
            throw new NotSupportedException($"World effect shader '{layout.Name}' has no common vertex fog range.");
        }
        return new WorldEffectModel(mesh, pass.State) { RadialFog = ranges[0] };
    }

    private static WorldFogRange ReadFogRange(UnityDecodedProgram program)
    {
        HashSet<string> parameters = program.Bindings.Select(binding => binding.Name).ToHashSet(StringComparer.Ordinal);
        return (parameters.Contains("unity_FogStart"), parameters.Contains("unity_FogEnd"), parameters.Contains("_FogStartDistance"), parameters.Contains("_FogEndDistance")) switch
        {
            (false, false, false, false) => WorldFogRange.None,
            (true, true, false, false) => WorldFogRange.Scene,
            (false, false, true, true) => WorldFogRange.Actor,
            _ => throw new NotSupportedException("Ambiguous world effect vertex fog distances.")
        };
    }
}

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
        model = WorldEffectModel.Read(parts[0], archive.ReadShader(shader));
        effects.Add(effect, model);
        return model;
    }
}
