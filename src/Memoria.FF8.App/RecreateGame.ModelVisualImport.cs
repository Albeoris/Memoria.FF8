using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly Dictionary<string, string?> browserVisualSources = new(StringComparer.Ordinal);
    private CatalogVisualPose? browserCatalogPose;
    private ModelPreviewBounds? browserCatalogBounds;

    private bool PrepareCatalogVisualPreview(string target, EditableModel model)
    {
        browserCatalogPose = null;
        if (target.StartsWith("field/", StringComparison.Ordinal) || model.ImportTarget?.VisualMapping is null)
        {
            return false;
        }
        ModelCatalogEntry entry = modelCatalog.GetValueOrDefault(target) ?? CatalogEntryForTarget(target);
        CatalogVisualPose pose = modelBrowserAssets!.PrepareCatalogVisualPose(entry, model);
        browserCatalogBounds = ModelPreviewRenderer.Measure(pose.Sample(0, 0, false).SelectMany(part => part));
        browserCatalogPose = pose;
        fieldModelAuthorPreview = null;
        modelBrowser!.SetFieldPreview(pose.FrameCounts.Length, false, slot => $"{target} / embedded / {slot}", modelBrowser.FieldActionSlot, preservePhase: modelBrowser.AssetsOpen);
        return true;
    }

    private string? BrowserVisualSource(string target)
    {
        if (!browserVisualSources.TryGetValue(target, out string? source))
        {
            source = ModelVisualSource.Read(globalSettings, target)?.Source;
            browserVisualSources[target] = source;
        }
        return source;
    }

    private bool RequiresVisualBinding(ModelAssetObject item)
    {
        if (item.Model.ImportTarget is not null)
        {
            return false;
        }
        EditableModel original = ReadImportOriginal(item.Target, "embedded", gameplay: true);
        ModelModReplacement geometry = new(item.Target, item.Model, true, []);
        try
        {
            _ = ModelMods.Preview(original, geometry);
            return false;
        }
        catch (Exception exception) when (IsModelBrowserError(exception))
        {
            if (item.Target.StartsWith("field/", StringComparison.Ordinal))
            {
                try
                {
                    _ = ModelMods.Preview(original, geometry with { FieldRestRotation = ModelImportTarget.LocalRotationDelta });
                    return false;
                }
                catch (Exception adjusted) when (IsModelBrowserError(adjusted))
                {
                    return true;
                }
            }
            return true;
        }
    }

    private bool HasRememberedVisualMapping(string target, string source) => ModelVisualSource.Read(globalSettings, target, source) is not null;

    private ModelVisualMapping ReadVisualMapping(string target, string path, EditableModel native, EditableModel visual)
    {
        ModelVisualSource? previous = ModelVisualSource.Read(globalSettings, target, path);
        return previous?.Mapping ?? visual.ImportTarget?.VisualMapping ?? ModelAssetExchange.SuggestVisualMapping(native, visual);
    }

    internal static ModelModInstallPlan PackageVisualPlan(ModelModInstallPlan plan, string target, string source)
    {
        string name = Path.GetFileNameWithoutExtension(source);
        if (!FieldActorVisualAsset.IsModelPath($"visuals/{name}.glb"))
        {
            throw new InvalidDataException("Choose a model filename suitable for a package-local asset.");
        }
        return new(plan.Files.Select(file => file.RelativePath == $"models/{target}.geometry.glb" ? file with { RelativePath = $"visuals/{name}.glb" }
            : file.RelativePath == $"models/{target}.springs.glb" ? file with { RelativePath = $"visuals/{name}.springs.glb" }
            : throw new InvalidDataException("A package-local actor asset includes its geometry and optional springs.")).ToArray());
    }

    private void ReimportBrowserVisual(ModelBrowserEntry entry, ModelBrowserVariant variant)
    {
        string? path = BrowserVisualSource(entry.Id);
        if (path is not null && !File.Exists(path))
        {
            modelBrowser?.SetMessage(path);
            return;
        }
        OpenBrowserImport(entry, variant, path, true);
    }
}
