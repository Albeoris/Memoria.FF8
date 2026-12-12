using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public static class FieldActorVisualAsset
{
    public static bool IsModelPath(string path)
    {
        return path.StartsWith("visuals/", StringComparison.OrdinalIgnoreCase) && !path.Contains('\\') && path.Split('/').All(part => part.Length > 0 && part is not ("." or "..") && !part.Contains(':')) &&
            (path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase)) && !path.EndsWith(".springs.glb", StringComparison.OrdinalIgnoreCase);
    }

    public static ResourceKey Key(string field, int objectId, bool springs = false) => new($"field/{field}/visuals/{objectId}{(springs ? ".springs" : "")}.glb");

    public static FieldModel Bind(FieldModel native, byte[] modelBytes, byte[]? springBytes)
    {
        EditableModel visual = ModelAssetExchange.ImportVisual(modelBytes, "field");
        ModelVisualMapping mapping = visual.ImportTarget?.VisualMapping ?? ModelAssetExchange.SuggestVisualMapping(ModelExchange.FromField(native), visual);
        FieldModel bound = FieldVisualRig.Bind(native, visual, mapping.Resolve(visual, native.Bones.Count, native.Animations.Count));
        FieldSpringBoneAsset? springs = springBytes is null
            ? ModelExchange.ReadFieldSpringBoneAsset(modelBytes, visualAuthoringBasis: visual.ImportTarget is null)
            : ModelExchange.ReadFieldSpringBoneAsset(springBytes);
        return springs?.Apply(bound) ?? bound;
    }
}
