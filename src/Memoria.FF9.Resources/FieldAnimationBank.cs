using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

/// <summary>Bind the field's asset references once. Timing and posing share the same lazily decoded clips.</summary>
public sealed class FieldAnimationBank
{
    private readonly Ff9Resources resources;
    private readonly Dictionary<int, int> models = [];
    private readonly Dictionary<int, UnityModel> geometry = [];
    private readonly Dictionary<string, (UnityObject Asset, UnityAnimationClip? Clip)> motions = new(StringComparer.Ordinal);

    internal FieldAnimationBank(Ff9Resources resources, FieldAnimationManifest manifest)
    {
        this.resources = resources;
        GeometryCatalog geometry = resources.Catalog.Geometry;
        foreach (string model in manifest.Bindings.Keys)
        {
            models.Add(geometry.LogicalId(model), geometry.Resolve(model));
        }
        foreach (string clip in manifest.Clips)
        {
            motions.Add(clip, (resources.AnimationAsset(clip), null));
        }
    }

    public int ModelFile(int logicalId)
    {
        return models.TryGetValue(logicalId, out int file) ? file : resources.Catalog.Geometry.Resolve(logicalId);
    }

    public UnityModel ReadModel(int logicalId)
    {
        int file = ModelFile(logicalId);
        if (!geometry.TryGetValue(file, out UnityModel? model))
        {
            geometry.Add(file, model = resources.ReadModel(file));
        }
        return model;
    }

    public UnityAnimationClip Read(int id)
    {
        string name = resources.AnimationName(id);
        if (!motions.TryGetValue(name, out var motion))
        {
            // Script-spawned actors can also request motions outside the field's preload list.
            motion = (resources.AnimationAsset(name), null);
        }
        if (motion.Clip == null)
        {
            motion.Clip = UnityAnimationClip.Read(resources.Bundle(5), motion.Asset);
            motions[name] = motion;
        }
        return motion.Clip;
    }
}
