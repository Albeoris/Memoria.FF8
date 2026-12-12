using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly Dictionary<string, string?> browserVisualSources = new(StringComparer.Ordinal);
    private CatalogVisualPose? browserCatalogPose;
    private ModelPreviewBounds? browserCatalogBounds;

    private bool PrepareCatalogVisualPreview(string target, EditableModel model, string bank = "embedded", ModelMods? providers = null)
    {
        browserCatalogPose = null;
        if (target.StartsWith("field/", StringComparison.Ordinal) || model.ImportTarget?.VisualMapping is null)
        {
            return false;
        }
        ModelCatalogEntry entry = modelCatalog.GetValueOrDefault(target) ?? CatalogEntryForTarget(target);
        CatalogVisualPose pose = modelBrowserAssets!.PrepareCatalogVisualPose(entry, model, bank, providers);
        browserCatalogBounds = ModelPreviewRenderer.Measure(pose.Sample(0, 0, false).SelectMany(part => part));
        browserCatalogPose = pose;
        fieldModelAuthorPreview = null;
        modelBrowser!.SetFieldPreview(pose.FrameCounts.Length, false, slot => $"{target} / {bank} / {slot}", modelBrowser.FieldActionSlot, preservePhase: modelBrowser.AssetsOpen);
        return true;
    }

    private void ConfigureVisualTarget(ModelVisualEditor editor)
    {
        if (editor.Native.Kind == "battle")
        {
            editor.DiscoverBanks = () => modelBrowserAssets!.DiscoverModelAssets(modelBrowserAssets.ModelTargetEntry(editor.Target)).Where(item => item.Kind == ModelAssetDiscoveryKind.Clip && ClipModelTarget(item.Id) == editor.Target).Select(item => item.Bank).Prepend("embedded").Distinct(StringComparer.Ordinal).ToArray();
            editor.ReadBank = bank => ReadImportOriginal(editor.Target, bank, gameplay: true);
        }
        if (world?.Field is not { } field)
        {
            return;
        }
        var actors = world.Events.Actors.Where(actor => $"field/{field.Name}/{actor.RenderModelId}" == editor.Target).ToArray();
        if (actors.Length == 0)
        {
            return;
        }
        Dictionary<int, string> labels = [];
        Add(actors.Select(actor => actor.BaseAnimationId), "model.visual.idle", "Idle");
        Add(actors.Select(actor => actor.WalkAnimationId), "model.visual.walk", "Walk");
        Add(actors.Select(actor => actor.RunAnimationId), "model.visual.run", "Run");
        editor.ActionNames = labels;

        void Add(IEnumerable<int> candidates, string key, string label)
        {
            int[] slots = candidates.Distinct().ToArray();
            if (slots.Length == 1 && (uint)slots[0] < editor.Native.Animations.Count)
            {
                labels.TryAdd(slots[0], LocalizeAuthored(key, label));
            }
        }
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
        if (item.Model.ImportTarget?.VisualMapping is not null)
        {
            return false;
        }
        EditableModel original = ReadImportOriginal(item.Target, "embedded", gameplay: true);
        ModelModReplacement geometry = new(item.Target, item.Model, true, []) { FieldRestRotation = item.Model.ImportTarget?.FieldRestRotation };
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

    private async void ExportBoundModel(ModelBrowserEntry entry, ModelBrowserVariant variant, EditableModel visual)
    {
        if (browserExportCancellation is not null)
        {
            return;
        }
        using CancellationTokenSource cancellation = new();
        browserExportCancellation = cancellation;
        try
        {
            string? path = await ModelBrowserDialogs.ExportAsync(Window.Handle, entry.Id.Replace('/', '_'), globalSettings, LocalizeUiText, cancellation.Token);
            if (path is null)
            {
                return;
            }
            FieldSpringBoneAsset? springs = null;
            if (entry.Id.StartsWith("field/", StringComparison.Ordinal))
            {
                FieldModel original = ReadBrowserImportFieldModel(entry.Id);
                if (variant.Id == "resolved")
                {
                    springs = resourceHost!.ReadSpringAsset(entry.Id, original);
                }
                else
                {
                    var mods = resourceHost!.Mods;
                    var files = mods.ReadInstalledFiles(ModFormat.Memoria).Where(file => file.PackageId.Equals(variant.Id, StringComparison.OrdinalIgnoreCase));
                    ModCatalogSnapshot catalog = new(mods.Catalog.Generation, mods.Catalog.Packages, files);
                    if (!FieldSpringBoneMods.TryPrepare(catalog, out var profiles, out var diagnostics, browserInstalledModelMods.Variants))
                    {
                        throw new InvalidDataException(string.Join("\n", diagnostics.Select(issue => issue.Message)));
                    }
                    springs = profiles.Resolve(entry.Id, original)?.Asset;
                }
            }
            browserExportWork = Task.Run(() =>
            {
                byte[] bytes = ModelExchange.ExportVisualGlb(visual with { NativeClipSource = null }, springs);
                cancellation.Token.ThrowIfCancellationRequested();
                Memoria.FF8.Platform.AtomicFile.WriteAllBytes(path, bytes);
            }, cancellation.Token);
            await browserExportWork;
            modelBrowser?.SetMessage(path);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsModelBrowserError(exception))
        {
            modelBrowser?.SetMessage(exception.Message);
        }
        finally
        {
            browserExportWork = null;
            browserExportCancellation = null;
            keyboard.SuppressHeldNameInput();
            modelBrowserDialogInputDrain = true;
        }
    }

    private void ReimportBrowserVisual(ModelBrowserEntry entry, ModelBrowserVariant variant)
    {
        string? path = BrowserVisualSource(entry.Id);
        if (path is not null && !File.Exists(path))
        {
            modelBrowser?.SetMessage(LocalizeAuthored("model.visual.source-missing", "Source file moved. Select it to update the model."));
            path = null;
        }
        OpenBrowserImport(entry, variant, path, true);
    }
}
