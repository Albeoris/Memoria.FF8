using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private const string BrowserSpringComponent = "spring-bones";
    private readonly Dictionary<string, string> browserImportRestRotation = new(StringComparer.Ordinal);
    private FieldSpringBoneAsset? browserImportSpring;
    private string? browserImportSpringTarget;
    private readonly Dictionary<string, EditableModel> browserImportOriginals = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Target, string Bank, bool RetainedMetadata), string> browserImportFingerprints = [];
    private readonly List<Func<string>> browserImportWarnings = [];

    private string? browserVisualSource;

    private async void OpenBrowserImport(ModelBrowserEntry entry, ModelBrowserVariant variant, string? source = null, bool independent = false)
    {
        try
        {
            string? path = source ?? await ModelBrowserDialogs.ImportAsync(Window.Handle, globalSettings, LocalizeUiText);
            if (path is null)
            {
                return;
            }
            if (new FileInfo(path).Length > 256 * 1024 * 1024)
            {
                throw new InvalidDataException("The GLB must be no larger than 256 MiB.");
            }
            byte[] bytes = File.ReadAllBytes(path);
            FieldSpringBoneAsset? springAsset = null;
            string? springError = null;
            try
            {
                springAsset = ModelExchange.ReadFieldSpringBoneAsset(bytes);
            }
            catch (Exception exception) when (IsModelBrowserError(exception))
            {
                springError = exception.Message;
            }
            ModelAssetImportInventory inventory = new([], [], []);
            string? modelError = null;
            ModelVisualEditor? visualEditor = null;
            SingleVisualTarget? single = null;
            browserImportOriginals.Clear();
            try
            {
                if (springAsset?.HasModelContent != false)
                {
                    single = ModelAssetExchange.InspectSingleVisualTarget(bytes);
                    bool standalone = single is not null && (single.ModelId is null || independent || single.HasVisualBinding || single.HasUnmappedActions || single.HasMorphTargets || HasRememberedVisualMapping(single.ModelId, path));
                    if (!standalone)
                    {
                        try
                        {
                            inventory = InspectBrowserModelImport(bytes);
                            standalone = single is not null && inventory.Objects.Count == 1 && RequiresVisualBinding(inventory.Objects[0]);
                        }
                        catch (Exception exception) when (single is not null && IsModelBrowserError(exception))
                        {
                            standalone = true;
                        }
                    }
                    if (standalone)
                    {
                        string target = single?.ModelId ?? entry.Id;
                        EditableModel native = ReadImportOriginal(target, "embedded", gameplay: true);
                        EditableModel visual = ModelAssetExchange.ImportVisual(bytes, native.Kind, out IReadOnlyList<string> visualWarnings);
                        if (target.StartsWith("field/", StringComparison.Ordinal) && springAsset is not null)
                        {
                            springAsset = ModelExchange.ReadFieldSpringBoneAsset(bytes, visualAuthoringBasis: visual.ImportTarget is null);
                        }
                        ModelVisualMapping mapping = ReadVisualMapping(target, path, native, visual);
                        visualEditor = new(target, native, visual, mapping);
                        if (independent && !visualEditor.Expanded)
                        {
                            visualEditor.ToggleExpanded();
                        }
                        inventory = new([new(target, "visual", "", target, visual)], [], visualWarnings);
                    }
                    else if (inventory.Objects.Count == 1 && inventory.Objects[0].Model.ImportTarget?.VisualMapping is { } stored)
                    {
                        ModelAssetObject geometry = inventory.Objects[0];
                        visualEditor = new(geometry.Target, ReadImportOriginal(geometry.Target, "embedded", gameplay: true), geometry.Model, stored);
                    }
                    else if (inventory.Objects.Count == 0)
                    {
                        ValidateSingleUnidentifiedModelMapping(bytes);
                        if (await ModelBrowserDialogs.ConfirmAsync(Window.Handle, FormatAuthored("model.import.map-identity", "The GLB has no preserved logical model identity. Explicitly map its single model and clip slots to {0}?", entry.Id), LocalizeAuthored("model.import.map-target", "Map GLB target"), LocalizeAuthored("model.import.use-target-question", "Use this target?"), LocalizeUiText))
                        {
                            EditableModel original = ReadBrowserModel(entry, variant);
                            ModelExchangeImportResult mapped = ModelExchange.ImportGlb(bytes, original, allowBoneCountChange: true);
                            EditableModel model = mapped.Model;
                            ModelAssetObject item = new(entry.Id, "mapped", "", entry.Id, model with { Animations = [] }, model.Meshes.Count != 0);
                            ModelAssetClip[] clips = model.Animations.Select((animation, index) => new ModelAssetClip(ModelAssetDiscoveryBindings.ClipTarget(entry.Id, "embedded", index), entry.Id, entry.Id, "mapped/" + index, "mapped", "", animation, animation.Channels.Select(channel => channel.Times.Length).DefaultIfEmpty(1).Max(), 1f / original.NativeFramesPerSecond)).ToArray();
                            inventory = new([item], clips, mapped.Warnings) { Edition = resourceHost!.Resources.Source.Edition.ToString() };
                        }
                        else if (springAsset is null && springError is null)
                        {
                            return;
                        }
                    }
                }
            }
            catch (Exception exception) when (IsModelBrowserError(exception))
            {
                modelError = exception.Message;
            }
            browserAssetReader?.Dispose();
            browserAssetReader = null;
            browserAssetsComplete = true;
            browserImportOriginals.Clear();
            browserImportFingerprints.Clear();
            browserImportWarnings.Clear();
            browserImportRestRotation.Clear();
            browserImportWarnings.AddRange(inventory.Warnings.Select(warning => (Func<string>)(() => warning)));
            browserImport = inventory;
            modelPreviewIdentity = entry.Id + "\0" + variant.Id;
            try
            {
                modelPreview = ReadBrowserModel(entry, variant);
            }
            catch (Exception exception) when (IsModelBrowserError(exception))
            {
                modelPreview = null;
            }
            browserAssemblyIdentity = null;
            fieldModelAuthorPreview = null;
            modelBrowser!.SetFieldPreview(0, false);
            modelBrowser.ResetAssets();
            if (visualEditor is not null && ModelVisualSource.Read(globalSettings, visualEditor.Target, path)?.PackageAsset == true)
            {
                visualEditor.TogglePackageAsset();
            }
            if (visualEditor is not null)
            {
                ConfigureVisualTarget(visualEditor);
            }
            modelBrowser.VisualEditor = visualEditor;
            if (visualEditor is null && single is not null)
            {
                modelBrowser.EditImportedVisual = () => OpenBrowserImport(entry, variant, path, independent: true);
            }
            browserVisualSource = visualEditor is null ? null : path;
            modelBrowser.SetAssetTab(false);
            browserImportSpring = springAsset;
            browserImportSpringTarget = ResolveBrowserSpringTarget(springAsset, inventory, entry.Id);
            if (springAsset is not null && browserImportSpringTarget is null)
            {
                springError = LocalizeAuthored("model.import.spring-ambiguous", "This assembly has several model targets. Export one rig or supply an exact spring destination.");
            }
            if (!inventory.Objects.Any(item => item.GeometrySelected))
            {
                AddUnavailableImportRow("missing-geometry", false, "model.import.geometry", "Geometry", modelError);
            }
            if (inventory.Clips.Count == 0 && visualEditor is null)
            {
                AddUnavailableImportRow("missing-clips", true, "model.import.clips", "Clips", modelError);
            }
            foreach (ModelAssetObject item in inventory.Objects.Where(item => item.GeometrySelected))
            {
                if (visualEditor?.Target == item.Target)
                {
                    modelBrowser.AddAsset(new("object:" + item.Target, Path.GetFileName(path), item.Target, false) { RigId = item.Target, ReadDetail = () => visualEditor.Error ?? item.Target });
                }
                else
                {
                    AddImportRow("object:" + item.Target, item.Model.Name, item.AlternativeGroup ?? "Objects", false, item.Target, "embedded", item.Model, fingerprint: item.Fingerprint, readGroup: () => item.AlternativeGroup ?? LocalizeAuthored("model.group.objects", "Objects"));
                }
            }
            if (springAsset is not null || springError is not null)
            {
                AddSpringImportRow(browserImportSpringTarget, springAsset, springError);
            }
            else if (entry.Id.StartsWith("field/", StringComparison.Ordinal))
            {
                AddUnavailableImportRow(BrowserSpringComponent, false, "model.import.spring-bones", "Spring Bones", null);
            }
            foreach (ModelAssetClip clip in inventory.Clips)
            {
                ParseClipAddress(clip.Target, out string target, out string bank, out int slot);
                ModelAssetObject owner = inventory.Objects.Single(item => item.Target == clip.ModelTarget);
                AddImportRow(clip.Target, clip.Animation.Name, clip.GroupId, true, target, bank, owner.Model, slot, clip.Fingerprint, clip.Animation);
            }
            foreach (string warning in inventory.Warnings.Where(warning => warning.Contains("mapping", StringComparison.OrdinalIgnoreCase)))
            {
                modelBrowser.AddAsset(new("unmapped:" + warning, "Needs mapping", "Unresolved content", false, false, warning, false) { ReadName = () => LocalizeAuthored("model.import.needs-mapping", "Needs mapping"), ReadGroup = () => LocalizeAuthored("model.import.unresolved-content", "Unresolved content") });
            }
            modelBrowser.SetDiscoveryStatus(() => LocalizeAuthored("model-browser.import.inventory", "Review geometry, clips, and Spring Bones before installing"));
            modelBrowser.OpenAssetPanel(CompleteBrowserImport, importing: true);
            modelBrowser.SetHints(() => LocalizeAuthored("model-browser.import.hints", "LMB / MMB: orbit / Shift-drag: pan / RMB: roll + zoom / Wheel: zoom\nTab: preview / list / Space: checkbox / Unchecked leaves unchanged / Back: cancel"));
        }
        catch (Exception exception) when (IsModelBrowserError(exception))
        {
            modelBrowser?.SetMessage(exception.Message);
        }
        finally
        {
            keyboard.SuppressHeldNameInput();
            modelBrowserDialogInputDrain = true;
        }
    }

    private void AddSpringImportRow(string? target, FieldSpringBoneAsset? asset, string? error)
    {
        string? requiredGeometry = null;
        if (error is null)
        {
            try
            {
                if (target is null || !target.StartsWith("field/", StringComparison.OrdinalIgnoreCase) || !ModelMods.IsModelId(target))
                {
                    throw new NotSupportedException("Select an exact field model entry for Spring Bones.");
                }
                FieldModel original = ReadBrowserImportFieldModel(target);
                FieldModel installed = resourceHost!.ModelMods.Apply(target, original);
                string geometryId = "object:" + target;
                bool hasGeometry = modelBrowser!.Assets.Any(row => row.Id == geometryId && row.Supported);
                if (SpringImportNeedsGeometry(asset!, installed, hasGeometry ? LoadDraftGeometry : null))
                {
                    requiredGeometry = geometryId;
                }

                FieldModel LoadDraftGeometry()
                {
                    ModelAssetObject geometry = browserImport!.Objects.Single(item => item.Target == target && item.GeometrySelected);
                    // Spring joint identities depend on the imported hierarchy and can be checked before the author maps actions.
                    ModelVisualMapping? springRig = modelBrowser!.VisualEditor is null ? null : new([], [], true);
                    ModelModReplacement draft = new(target, geometry.Model, true, []) { FieldRestRotation = browserImportRestRotation.GetValueOrDefault(target), VisualMapping = springRig };
                    return resourceHost.ModelMods.WithDraft(ModelModInstaller.Plan([draft])).Apply(target, original);
                }
            }
            catch (Exception exception) when (IsModelBrowserError(exception))
            {
                error = exception.Message;
            }
        }
        modelBrowser!.AddAsset(new(BrowserSpringComponent, "Spring Bones", "Spring Bones", false, error is null, error ?? "", error is null && (requiredGeometry is null || modelBrowser.SelectedAssets.Contains(requiredGeometry)))
        {
            RigId = target,
            IsSpring = true,
            RequiredGeometry = requiredGeometry,
            ReadName = () => LocalizeAuthored("model.import.spring-bones", "Spring Bones"),
            ReadGroup = () => LocalizeAuthored("model.import.spring-bones", "Spring Bones"),
            ReadDetail = () => error is not null
                ? FormatAuthored("model.import.unsupported", "Unsupported: {0} ? {1}", target, error)
                : requiredGeometry is null
                    ? FormatAuthored("model.import.spring-scope", "{0} ? This field entry only", target)
                    : FormatAuthored("model.import.spring-geometry", "{0} · These springs require the imported geometry.", target)
        });
    }

    internal static bool SpringImportNeedsGeometry(FieldSpringBoneAsset asset, FieldModel installed, Func<FieldModel>? loadGeometry)
    {
        IReadOnlyList<FieldSpringBoneJoint> joints;
        bool requiresGeometry = false;
        try
        {
            joints = asset.Bind(installed);
        }
        catch (Exception exception) when (IsModelBrowserError(exception) && loadGeometry is not null)
        {
            joints = asset.Bind(loadGeometry());
            requiresGeometry = true;
        }
        if (joints.Count == 0)
        {
            throw new NotSupportedException("Add a spring chain with at least one simulated joint and a descendant endpoint.");
        }
        return requiresGeometry;
    }

    private void AddUnavailableImportRow(string id, bool clip, string key, string name, string? error)
    {
        modelBrowser!.AddAsset(new(id, name, name, clip, false, error ?? "", false)
        {
            ReadName = () => LocalizeAuthored(key, name),
            ReadGroup = () => LocalizeAuthored(key, name),
            ReadDetail = () => error ?? LocalizeAuthored("model.import.component-absent", "This file has no mapped component of this type.")
        });
    }

    private FieldModel ReadBrowserImportFieldModel(string target)
    {
        ModelCatalogEntry entry = modelCatalog.GetValueOrDefault(target) ?? CatalogEntryForTarget(target);
        return modelBrowserAssets!.LoadCatalogFieldModel(entry);
    }

    internal static ModelAssetImportInventory InspectBrowserModelImport(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 256 * 1024 * 1024)
        {
            throw new InvalidDataException("The GLB must be no larger than 256 MiB.");
        }
        // Export edition records the provider; each selected target validates its retained rig and native clip contract.
        return ModelAssetExchange.InspectGlb(bytes);
    }

    internal static string? ResolveBrowserSpringTarget(FieldSpringBoneAsset? asset, ModelAssetImportInventory inventory, string selectedTarget)
    {
        if (asset?.Destination is { } destination)
        {
            return destination.ModelId;
        }
        if (inventory.Objects.Count == 1)
        {
            return inventory.Objects[0].Target;
        }
        if (asset is null || inventory.Objects.Count == 0)
        {
            return selectedTarget;
        }

        // Linked exports can retain other field addresses for the same rig after their clips are removed.
        ModelAssetObject[] geometry = inventory.Objects.Where(item => item.GeometrySelected).Take(2).ToArray();
        if (geometry.Length != 1)
        {
            return null;
        }
        ModelAssetObject owner = geometry[0];
        if (inventory.Objects.Any(item => item.RigId != owner.RigId) || inventory.Clips.Any(clip => clip.ModelTarget != owner.Target))
        {
            return null;
        }
        if (asset.Springs.Springs.Any(chain => chain.Joints.Any(joint => !UsesRig(joint.Node)) || chain.Center is int center && !UsesRig(center)) ||
            asset.Springs.Colliders.Any(collider => !UsesRig(collider.Node)) ||
            asset.SurfaceCenter is int surfaceCenter && !UsesRig(surfaceCenter))
        {
            return null;
        }
        return owner.Target;

        bool UsesRig(int index)
        {
            for (int node = index; node >= 0; node = asset.Nodes[node].Parent)
            {
                if (asset.Nodes[node].RigId is { } rig)
                {
                    return rig == owner.RigId;
                }
            }
            return false;
        }
    }

    internal static void ValidateSingleUnidentifiedModelMapping(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 20 || System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 0x46546C67 || System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes[16..]) != 0x4E4F534A)
        {
            throw new InvalidDataException("The GLB has no valid JSON directory for explicit mapping.");
        }
        int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]);
        if (length < 0 || length > bytes.Length - 20)
        {
            throw new InvalidDataException("The GLB JSON directory exceeds its container.");
        }
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(bytes.Slice(20, length).ToArray());
        System.Text.Json.JsonElement root = document.RootElement;
        int objects = root.TryGetProperty("nodes", out System.Text.Json.JsonElement nodes) ? nodes.EnumerateArray().Count(node => node.TryGetProperty("mesh", out _)) : 0;
        int skins = root.TryGetProperty("skins", out System.Text.Json.JsonElement skinArray) ? skinArray.GetArrayLength() : 0;
        if (objects > 1 || skins > 1 || objects == 0 && skins != 1)
        {
            throw new NotSupportedException("Several objects or rigs have no logical model identities. Restore their Memoria identities or export one model for explicit mapping; mapping the entire assembly to the selected catalog model is unsupported.");
        }
    }

    private void AddImportRow(string id, string name, string group, bool clip, string target, string bank, EditableModel imported, int slot = -1, string fingerprint = "", EditableAnimation? animation = null, Func<string>? readGroup = null)
    {
        string status = "Matched: " + target + (clip ? $" / {bank} / {slot}" : " / geometry");
        Func<string> readStatus = () => FormatAuthored("model.import.matched", "Matched: {0}{1}", target, clip ? $" / {bank} / {slot}" : LocalizeAuthored("model.import.geometry-suffix", " / geometry"));
        bool supported = true;
        bool explicitGeometry = false;
        bool dependentClip = false;
        try
        {
            EditableModel? stock = target.StartsWith("field/", StringComparison.Ordinal) ? ModelExchange.FromField(ReadBrowserImportFieldModel(target)) : null;
            EditableModel original = !clip && stock is not null ? stock : ReadImportOriginal(target, bank);
            int before = original.Bones.Count(bone => bone.IsJoint);
            int after = imported.Bones.Count(bone => bone.IsJoint);
            EditableModel reviewed = ModelMods.Preview(original, new(target, imported, !clip, clip && animation is not null ? [new(bank, slot, animation)] : []), stock);
            if (!clip && reviewed.ImportTarget?.Version == 3)
            {
                readStatus = () => FormatAuthored("model.import.extended-field-joints", "{0} · {1} native joints matched, {2} additional joints", target, before, after - before);
            }
            else if (before != after)
            {
                browserImportWarnings.Add(() => FormatAuthored("model.import.joint-count-changed", "{0}: native joint count changed from {1} to {2}.", target, before, after));
            }
            if (fingerprint.Length != 0 && !ReadImportSourceFingerprint(target, bank, original, fingerprint).Equals(fingerprint, StringComparison.OrdinalIgnoreCase))
            {
                browserImportWarnings.Add(() => FormatAuthored("model.import.source-revision", "{0} / {1}: source revision differs from the exported provider; retained target content is resolved from the current mod stack.", target, bank));
                status = "Warning: source revision differs · " + target;
                readStatus = () => FormatAuthored("model.import.revision-warning", "Warning: source revision differs · {0}", target);
            }
            if (clip && animation is not null && animation.Channels.Any(channel => channel.Interpolation != "LINEAR" || channel.Times.Any(time => MathF.Abs(time * original.NativeFramesPerSecond - MathF.Round(time * original.NativeFramesPerSecond)) > 0.0001f)))
            {
                browserImportWarnings.Add(() => FormatAuthored("model.import.frame-sampling", "{0} / {1} / {2}: edited interpolation or keys between native frames will be sampled on the native frame grid; between-frame curves are not preserved by the native clip format.", target, bank, slot));
            }
            if (clip && (uint)slot >= original.Animations.Count)
            {
                throw new NotSupportedException("The selected native clip slot does not exist. Adding gameplay slots is unsupported.");
            }
        }
        catch (Exception exception) when (IsModelBrowserError(exception))
        {
            supported = false;
            status = "Unsupported: " + target + " ? " + exception.Message;
            readStatus = () => FormatAuthored("model.import.unsupported", "Unsupported: {0} ? {1}", target, exception.Message);
            if (target.StartsWith("field/", StringComparison.Ordinal) && TryReviewEditedFieldRig(target, bank, imported, clip, slot, animation))
            {
                supported = true;
                explicitGeometry = !clip;
                dependentClip = clip;
                readStatus = () => clip
                    ? FormatAuthored("model.import.clip-edited-rig", "{0} / {1} / {2} ? Select the edited geometry to use this clip. {3}", target, bank, slot, exception.Message)
                    : FormatAuthored("model.import.edited-rig-review", "{0} ? Select to keep these rest rotations and apply stock joint-local motion to slots without a replacement. {1}", target, exception.Message);
            }
        }
        modelBrowser!.AddAsset(new(id, name, group, clip, supported, status, supported && !explicitGeometry && !dependentClip)
        {
            RigId = target,
            ReadName = explicitGeometry ? () => FormatAuthored("model.import.edited-geometry", "{0} ? Edited rest rotations", name) : null,
            ReadGroup = readGroup,
            RequiresExplicitSelection = explicitGeometry || dependentClip,
            RequiredGeometry = dependentClip ? "object:" + target : null,
            ReadDetail = () => FormatAuthored("model.import.target-scope", "{0} ? Scope: all consumers of this exact target", readStatus())
        });
    }

    private bool TryReviewEditedFieldRig(string target, string bank, EditableModel imported, bool clip, int slot, EditableAnimation? animation)
    {
        if (bank != "embedded" || browserImport?.Objects.SingleOrDefault(item => item.Target == target && item.GeometrySelected) is not { } geometry)
        {
            return false;
        }
        try
        {
            EditableModel stock = ModelExchange.FromField(ReadBrowserImportFieldModel(target));
            ModelModClipReplacement[] clips = clip && animation is not null ? [new(bank, slot, animation) { AuthoredBones = imported.Bones }] : [];
            if (clip && !browserImportRestRotation.ContainsKey(target))
            {
                return ModelMods.Preview(stock, new(target, geometry.Model, true, clips)).ImportTarget?.Version == 3;
            }
            _ = ModelMods.Preview(stock, new(target, geometry.Model, true, clips) { FieldRestRotation = ModelImportTarget.LocalRotationDelta });
            if (!clip)
            {
                browserImportRestRotation[target] = ModelImportTarget.LocalRotationDelta;
            }
            return !clip || browserImportRestRotation.ContainsKey(target);
        }
        catch (Exception exception) when (IsModelBrowserError(exception))
        {
            return false;
        }
    }

    private string ReadImportSourceFingerprint(string target, string bank, EditableModel original, string fingerprint)
    {
        bool retainedMetadata = fingerprint.StartsWith(RetainedModelFingerprintPrefix, StringComparison.OrdinalIgnoreCase);
        var key = (target, bank, retainedMetadata);
        if (!browserImportFingerprints.TryGetValue(key, out string? current))
        {
            if (!retainedMetadata && bank == "embedded" && target.StartsWith("field/", StringComparison.Ordinal))
            {
                ModelCatalogEntry entry = modelCatalog.GetValueOrDefault(target) ?? CatalogEntryForTarget(target);
                original = resourceHost!.ModelMods.Resolve(target, modelBrowserAssets!.LoadCatalogModel(entry));
            }
            current = BrowserSourceFingerprint(original, retainedMetadata);
            browserImportFingerprints.Add(key, current);
        }
        return current;
    }

    private EditableModel ReadImportOriginal(string target, string bank, bool gameplay = false)
    {
        string key = target + "/" + bank + (gameplay ? "/native" : "");
        if (browserImportOriginals.TryGetValue(key, out EditableModel? model))
        {
            return model;
        }
        if (!ModelMods.IsModelId(target))
        {
            throw new NotSupportedException("The logical target is unavailable and needs explicit catalog mapping.");
        }
        ModelCatalogEntry entry = modelCatalog.GetValueOrDefault(target) ?? CatalogEntryForTarget(target);
        if (bank == "embedded")
        {
            model = modelBrowserAssets!.LoadCatalogModelForExchange(entry);
        }
        else
        {
            ModelAssetDiscoveryItem? item = null;
            string? diagnostic = null;
            foreach (ModelAssetDiscoveryItem candidate in modelBrowserAssets!.DiscoverModelAssets(entry))
            {
                if (candidate.Kind == ModelAssetDiscoveryKind.Clip && candidate.Bank == bank && ClipModelTarget(candidate.Id) == target)
                {
                    item = candidate;
                    break;
                }
                if (candidate.Kind == ModelAssetDiscoveryKind.Diagnostic && candidate.Id == entry.Id + "/diagnostic/" + bank)
                {
                    diagnostic = candidate.Error;
                }
            }
            if (item is null)
            {
                throw new NotSupportedException(diagnostic ?? "No loader binds this external bank to the target.");
            }
            model = item.Load!();
        }
        EditableModel resolved = resourceHost!.ModelMods.Resolve(target, model, bank: bank);
        if (gameplay && resolved.ImportTarget?.VisualMapping is not null)
        {
            model = resolved.NativeClipSource ?? model;
        }
        else if (!gameplay || resolved.Bones.Count == model.Bones.Count)
        {
            model = resolved;
        }
        browserImportOriginals.Add(key, model);
        return model;
    }

    private ModelCatalogEntry CatalogEntryForTarget(string target) => modelBrowserAssets!.ModelTargetEntry(target);

    private static void ParseClipAddress(string address, out string target, out string bank, out int slot)
    {
        target = ClipModelTarget(address);
        string suffix = address[(target.Length + 7)..];
        int separator = suffix.LastIndexOf('/');
        if (separator < 1 || !int.TryParse(suffix[(separator + 1)..], out slot) || slot < 0)
        {
            throw new InvalidDataException("The clip replacement address is invalid.");
        }
        bank = suffix[..separator];
        if (!ModelMods.IsBank(bank))
        {
            throw new InvalidDataException("The clip bank address is unsupported.");
        }
    }

    private ModelAssetSelection BrowserImportSelection(bool preview)
    {
        ModelAssetImportInventory inventory = browserImport!;
        List<ModelAssetObject> objects = [];
        List<ModelAssetClip> clips = [];
        string? activeAlternative = inventory.Objects.FirstOrDefault(item => "object:" + item.Target == modelBrowser!.ActiveObject && item.AlternativeGroup is not null)?.Target ?? inventory.Objects.FirstOrDefault(item => item.AlternativeGroup is not null)?.Target;
        string? activeGroup = inventory.Clips.FirstOrDefault(clip => clip.Target == modelBrowser!.ActiveClip)?.GroupId;
        foreach (ModelAssetObject item in inventory.Objects)
        {
            if (preview && item.AlternativeGroup is not null && item.Target != activeAlternative)
            {
                continue;
            }
            bool geometry = modelBrowser!.SelectedAssets.Contains("object:" + item.Target);
            ModelAssetClip[] chosen = inventory.Clips.Where(clip => clip.ModelTarget == item.Target && (modelBrowser.SelectedAssets.Contains(clip.Target) || preview && modelBrowser.Assets.Any(row => row.Id == clip.Target && row.Supported)) && (!preview || activeGroup is null || clip.GroupId == activeGroup)).ToArray();
            if (!geometry && chosen.Length == 0)
            {
                continue;
            }
            if (!preview)
            {
                objects.Add(item with { GeometrySelected = geometry });
                clips.AddRange(chosen);
                continue;
            }
            EditableModel original = ReadImportOriginal(item.Target, "embedded");
            string? policy = geometry ? browserImportRestRotation.GetValueOrDefault(item.Target) : null;
            if (geometry && item.Target.StartsWith("field/", StringComparison.Ordinal))
            {
                original = ModelExchange.FromField(ReadBrowserImportFieldModel(item.Target));
            }
            EditableModel model = geometry ? ModelMods.Preview(original, new(item.Target, item.Model, true, []) { FieldRestRotation = policy, PreserveNativeParts = PreservedImportParts(inventory.Objects, item), VisualMapping = modelBrowser.VisualEditor?.Mapping }) : original;
            objects.Add(item with { Model = model, GeometrySelected = model.Meshes.Count != 0 });
            foreach (ModelAssetClip clip in chosen)
            {
                ParseClipAddress(clip.Target, out _, out string bank, out int slot);
                EditableModel current = ReadImportOriginal(item.Target, bank);
                bool selected = modelBrowser.SelectedAssets.Contains(clip.Target);
                EditableModel aligned = selected
                    ? policy is not null || geometry && model.ImportTarget?.Version == 3
                        ? ModelMods.Preview(original, new(item.Target, item.Model, true, [new(bank, slot, clip.Animation)]) { FieldRestRotation = policy })
                        : ModelMods.Preview(current, new(item.Target, item.Model, false, [new(bank, slot, clip.Animation)]))
                    : current;
                clips.Add(clip with { Animation = aligned.Animations[slot], SecondsPerFrame = 1f / current.NativeFramesPerSecond, NativeFrameCount = (int)MathF.Round(aligned.Animations[slot].Duration * current.NativeFramesPerSecond) + 1 });
            }
        }
        return new(objects, clips) { Edition = inventory.Edition };
    }

    private IReadOnlyList<int> PreservedImportParts(IEnumerable<ModelAssetObject> objects, ModelAssetObject owner)
    {
        return objects.Where(item => item.Target != owner.Target && item.RigId == owner.RigId && item.GeometrySelected && modelBrowser!.SelectedAssets.Contains("object:" + item.Target) && item.ReplacedPart?.StartsWith("mesh/", StringComparison.Ordinal) == true).Select(item => int.TryParse(item.ReplacedPart![5..], out int part) && part is >= 0 and < 256 ? part : throw new InvalidDataException("Invalid native replacement part.")).Distinct().ToArray();
    }

    private async void CompleteBrowserImport()
    {
        try
        {
            ModelAssetSelection selection = BrowserImportSelection(preview: false);
            List<string> warnings = [.. browserImportWarnings.Select(read => read())];
            var (replacements, springs) = PrepareBrowserImport(selection, warnings);
            if (replacements.Count == 0 && springs.Count == 0)
            {
                throw new InvalidDataException(LocalizeAuthored("model.import.selection-required", "Select at least one available component."));
            }
            ModelModInstallPlan plan = ModelModInstaller.Plan(replacements, springs);
            ModelMods candidate = resourceHost!.ModelMods.WithDraft(plan);
            foreach (ModelModReplacement visual in replacements.Where(item => item.VisualMapping is not null && !item.ModelId.StartsWith("field/", StringComparison.Ordinal)))
            {
                modelBrowserAssets!.ValidateVisualTarget(modelBrowserAssets.ModelTargetEntry(visual.ModelId), candidate, visual.VisualMapping!);
            }
            foreach (string target in replacements.Select(item => item.ModelId).Concat(springs.Select(item => item.ModelId)).Distinct(StringComparer.Ordinal).Where(target => target.StartsWith("field/", StringComparison.Ordinal)))
            {
                _ = ResolveBrowserDraftField(target, candidate, springs);
            }
            if (warnings.Count != 0 && !await ModelBrowserDialogs.ConfirmAsync(Window.Handle, string.Join("\n", warnings.Distinct()), localizeText: LocalizeUiText))
            {
                return;
            }
            if (modelBrowser!.VisualEditor is { PackageAsset: true } asset)
            {
                if (browserVisualSource is null || !modelBrowser.SelectedAssets.Contains("object:" + asset.Target))
                {
                    throw new InvalidDataException("A package-local model requires its visual geometry.");
                }
                plan = PackageVisualPlan(plan, asset.Target, browserVisualSource);
            }
            await InstallBrowserModelPlanAsync(plan);
        }
        catch (Exception exception) when (IsModelBrowserError(exception))
        {
            modelBrowser?.SetMessage(exception.Message);
        }
        finally
        {
            keyboard.SuppressHeldNameInput();
            modelBrowserDialogInputDrain = true;
        }
    }

    private (IReadOnlyList<ModelModReplacement> Replacements, IReadOnlyList<ModelModSpringReplacement> Springs) PrepareBrowserImport(ModelAssetSelection selection, List<string> warnings)
    {
        List<ModelModReplacement> replacements = [];
        foreach (ModelAssetObject item in selection.Objects)
        {
            ModelAssetClip[] clips = selection.Clips.Where(clip => clip.ModelTarget == item.Target).ToArray();
            if (!item.GeometrySelected && clips.Length == 0)
            {
                continue;
            }
            if (item.GeometrySelected && modelBrowser!.VisualEditor is { } editor && editor.Target == item.Target)
            {
                if (editor.Error is not null)
                {
                    throw new InvalidDataException(editor.Error);
                }
                replacements.Add(new(item.Target, item.Model, true, []) { VisualMapping = editor.Mapping });
                continue;
            }
            ModelModClipReplacement[] selectedClips = clips.Select(clip =>
            {
                ParseClipAddress(clip.Target, out _, out string bank, out int slot);
                EditableModel original = ReadImportOriginal(item.Target, bank);
                if (MathF.Abs(original.Animations[slot].Duration - clip.Animation.Duration) > 0.0001f)
                {
                    warnings.Add(FormatAuthored("model.import.duration-warning", "{0}: clip duration changed; game scripts may rely on native frame positions.", clip.Target));
                }
                return new ModelModClipReplacement(bank, slot, clip.Animation);
            }).ToArray();
            string? policy = item.GeometrySelected ? browserImportRestRotation.GetValueOrDefault(item.Target) : null;
            ModelModReplacement incoming = new(item.Target, item.Model, item.GeometrySelected, selectedClips) { FieldRestRotation = policy, PreserveNativeParts = PreservedImportParts(selection.Objects, item) };
            EditableModel? stock = item.Target.StartsWith("field/", StringComparison.Ordinal) ? ModelExchange.FromField(ReadBrowserImportFieldModel(item.Target)) : null;
            EditableModel originalGeometry = stock ?? ReadImportOriginal(item.Target, "embedded");
            EditableModel normalized;
            List<ModelModClipReplacement> normalizedClips = [];
            if (policy is not null || item.GeometrySelected && incoming.GeometryTarget(originalGeometry.Bones.Count(bone => bone.IsJoint)).Version == 3)
            {
                normalized = ModelMods.Preview(originalGeometry, incoming);
                normalizedClips.AddRange(selectedClips.Select(clip => clip with { Animation = normalized.Animations[clip.Slot], AuthoredBones = originalGeometry.Bones }));
            }
            else
            {
                normalized = item.GeometrySelected ? ModelMods.Preview(originalGeometry, incoming with { Clips = [] }) : originalGeometry;
                foreach (string bank in selectedClips.Select(clip => clip.Bank).Distinct())
                {
                    ModelModClipReplacement[] components = selectedClips.Where(clip => clip.Bank == bank).ToArray();
                    EditableModel originalBank = ReadImportOriginal(item.Target, bank);
                    EditableModel aligned = ModelMods.Preview(originalBank, incoming with { ReplaceGeometry = false, Clips = components }, stock);
                    normalizedClips.AddRange(components.Select(clip => clip with { Animation = aligned.Animations[clip.Slot], AuthoredBones = stock?.Bones ?? originalBank.Bones }));
                }
            }
            replacements.Add(new(item.Target, normalized, item.GeometrySelected, normalizedClips) { FieldRestRotation = policy, PreserveNativeParts = incoming.PreserveNativeParts });
        }
        List<ModelModSpringReplacement> springs = [];
        if (modelBrowser!.SelectedAssets.Contains(BrowserSpringComponent))
        {
            string target = browserImportSpringTarget!;
            springs.Add(new(target, browserImportSpring!));
        }
        return (replacements, springs);
    }

    private FieldModel ResolveBrowserDraftField(string target, ModelMods candidate, IReadOnlyList<ModelModSpringReplacement> springs)
    {
        FieldModel original = ReadBrowserImportFieldModel(target);
        FieldModel selected = candidate.Apply(target, original);
        FieldSpringBoneAsset? spring = springs.SingleOrDefault(item => item.ModelId == target)?.Asset;
        return spring is null
            ? resourceHost!.ApplySpringPreview(target, original, selected)
            : spring.Apply(selected);
    }

    private bool UpdateBrowserDraftFieldPreview()
    {
        string? activeClip = modelBrowser!.ActiveClip;
        string? activeObject = modelBrowser.ActiveObject;
        ModelAssetClip? clip = browserImport!.Clips.FirstOrDefault(item => item.Target == activeClip);
        string? target = modelBrowser.ClipsTab ? clip?.ModelTarget : browserImport.Objects.FirstOrDefault(item => "object:" + item.Target == activeObject)?.Target;
        target ??= browserImportSpringTarget;
        if (target is null || !target.StartsWith("field/", StringComparison.Ordinal))
        {
            return false;
        }
        ModelAssetSelection selection = BrowserImportSelection(preview: false);
        var (replacements, springs) = PrepareBrowserImport(new(selection.Objects.Where(item => item.Target == target).ToArray(), selection.Clips.Where(item => item.ModelTarget == target).ToArray()), []);
        ModelMods candidate = resourceHost!.ModelMods.WithDraft(ModelModInstaller.Plan(replacements, springs));
        FieldModel selected = ResolveBrowserDraftField(target, candidate, springs);
        int slot = modelBrowser.FieldActionSlot;
        if (modelBrowser.ClipsTab && clip?.ModelTarget == target)
        {
            ParseClipAddress(clip.Target, out _, out _, out slot);
        }
        SetBrowserFieldPreview(selected, target, action => DescribeBrowserFieldClip(selected, candidate.ClipProvider(target, "embedded", action)), slot);
        return fieldModelAuthorPreview is not null;
    }

    private async Task InstallBrowserModelPlanAsync(ModelModInstallPlan plan)
    {
        string root = Path.Combine(resourceHost!.Mods.PrimaryModsDirectory, "Memoria");
        string? destination = await ModelBrowserDialogs.DestinationAsync(Window.Handle, root, LocalizeUiText);
        if (destination is null)
        {
            return;
        }
        IReadOnlyList<string> conflicts = plan.GetConflicts(root, destination);
        string package = Path.GetFileName(destination);
        string review = FormatAuthored("model.import.write-summary", "Write {0} selected component files to {1}.", plan.Files.Count, package);
        if (conflicts.Count != 0)
        {
            review += "\n" + FormatAuthored("model.import.overwrite-count", "{0} selected files will replace existing files in this package.", conflicts.Count);
        }
        if (!await ModelBrowserDialogs.ConfirmAsync(Window.Handle, review, LocalizeAuthored("model.import.review-package", "Review model replacements"), LocalizeAuthored("model.import.write-selected", "Import selected replacements?"), LocalizeUiText))
        {
            return;
        }
        ModelModInstaller.Install(root, destination, plan);
        resourceHost.Mods.RequestRefresh();
        bool published = resourceHost.Pump(true);
        if (modelBrowser!.VisualEditor is { } editor && browserVisualSource is not null && modelBrowser.SelectedAssets.Contains("object:" + editor.Target))
        {
            ModelVisualSource.Save(globalSettings, editor.Target, browserVisualSource, editor.Mapping, editor.PackageAsset);
            browserVisualSources[editor.Target] = browserVisualSource;
        }
        modelBrowser.CloseAssetPanel();
        RefreshModelBrowserEntries(refreshVariants: true);
        modelPreviewIdentity = null;
        modelBrowser.SetMessage(() => published ? LocalizeAuthored("model-browser.import.published", "Selected replacements installed. Reload the scene to apply them.") : LocalizeAuthored("model-browser.import.pending", "Files installed; inspect Mods diagnostics before use."));
    }
}
