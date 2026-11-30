using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly Dictionary<string, EditableModel> browserImportOriginals = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Target, string Bank, bool RetainedMetadata), string> browserImportFingerprints = [];
    private readonly List<Func<string>> browserImportWarnings = [];

    private async void OpenBrowserImport(ModelBrowserEntry entry, ModelBrowserVariant variant)
    {
        try
        {
            string? path = await ModelBrowserDialogs.ImportAsync(Window.Handle, globalSettings, LocalizeUiText);
            if (path is null)
            {
                return;
            }
            if (new FileInfo(path).Length > 256 * 1024 * 1024)
            {
                throw new InvalidDataException("The GLB must be no larger than 256 MiB.");
            }
            byte[] bytes = File.ReadAllBytes(path);
            if (ModelExchange.ReadFieldSpringBoneAsset(bytes) is { } springAsset)
            {
                string target = springAsset.Destination?.ModelId ?? entry.Id;
                if (!target.StartsWith("field/", StringComparison.OrdinalIgnoreCase) || !ModelMods.IsModelId(target))
                {
                    throw new NotSupportedException("Select a field model to install Spring Bones.");
                }
                string description = springAsset.HasModelContent
                    ? $"Install Spring Bones for {target}? Choose No to continue with mesh and clip import."
                    : $"Install Spring Bones for {target}?";
                if (await ModelBrowserDialogs.ConfirmAsync(Window.Handle, description, "Install Spring Bones", localizeText: LocalizeUiText))
                {
                    ModelCatalogEntry modelEntry = modelCatalog.GetValueOrDefault(target) ?? CatalogEntryForTarget(target);
                    FieldModel original = modelBrowserAssets!.LoadCatalogFieldModel(modelEntry);
                    _ = springAsset.Bind(resourceHost!.ModelMods.Apply(target, original));
                    await InstallBrowserModelPlanAsync(ModelModInstaller.PlanSpringBones(target, springAsset));
                    return;
                }
                if (!springAsset.HasModelContent)
                {
                    return;
                }
            }
            ModelAssetImportInventory inventory = InspectBrowserModelImport(bytes);
            string edition = resourceHost!.Resources.Source.Edition.ToString();
            if (inventory.Objects.Count == 0)
            {
                ValidateSingleUnidentifiedModelMapping(bytes);
                if (!await ModelBrowserDialogs.ConfirmAsync(Window.Handle, FormatAuthored("model.import.map-identity", "The GLB has no preserved logical model identity. Explicitly map its single model and clip slots to {0}?", entry.Id), LocalizeAuthored("model.import.map-target", "Map GLB target"), LocalizeAuthored("model.import.use-target-question", "Use this target?"), LocalizeUiText))
                {
                    return;
                }
                EditableModel original = ReadBrowserModel(entry, variant);
                ModelExchangeImportResult legacy = ModelExchange.ImportGlb(bytes, original);
                EditableModel model = legacy.Model;
                ModelAssetObject item = new(entry.Id, "mapped", "", entry.Id, model);
                ModelAssetClip[] clips = model.Animations.Select((animation, index) => new ModelAssetClip(ModelAssetDiscoveryBindings.ClipTarget(entry.Id, "embedded", index), entry.Id, entry.Id, "mapped/" + index, "mapped", "", animation, animation.Channels.Select(channel => channel.Times.Length).DefaultIfEmpty(1).Max(), 1f / original.NativeFramesPerSecond)).ToArray();
                inventory = new([item], clips, legacy.Warnings) { Edition = edition };
            }
            browserAssetReader?.Dispose();
            browserAssetReader = null;
            browserAssetsComplete = true;
            browserImportOriginals.Clear();
            browserImportFingerprints.Clear();
            browserImportWarnings.Clear();
            browserImportWarnings.AddRange(inventory.Warnings.Select(warning => (Func<string>)(() => warning)));
            browserImport = inventory;
            modelPreviewIdentity = entry.Id + "\0" + variant.Id;
            modelPreview = ReadBrowserModel(entry, variant);
            browserAssemblyIdentity = null;
            modelBrowser!.ResetAssets();
            foreach (ModelAssetObject item in inventory.Objects.Where(item => item.GeometrySelected))
            {
                AddImportRow("object:" + item.Target, item.Model.Name, item.AlternativeGroup ?? "Objects", false, item.Target, "embedded", item.Model, fingerprint: item.Fingerprint, readGroup: () => item.AlternativeGroup ?? LocalizeAuthored("model.group.objects", "Objects"));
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
            modelBrowser.SetDiscoveryStatus(() => LocalizeAuthored("model-browser.import.inventory", "Import inventory: actual surviving objects and channels"));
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

    internal static ModelAssetImportInventory InspectBrowserModelImport(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 256 * 1024 * 1024)
        {
            throw new InvalidDataException("The GLB must be no larger than 256 MiB.");
        }
        // Export edition records the provider; each selected target validates its retained rig and native clip contract.
        return ModelAssetExchange.InspectGlb(bytes);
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
        try
        {
            EditableModel original = ReadImportOriginal(target, bank);
            int before = original.Bones.Count(bone => bone.IsJoint);
            int after = imported.Bones.Count(bone => bone.IsJoint);
            if (before != after)
            {
                browserImportWarnings.Add(() => FormatAuthored("model.import.joint-count-changed", "{0}: native joint count changed from {1} to {2}.", target, before, after));
            }
            _ = ModelMods.Preview(original, new(target, imported, !clip, clip && animation is not null ? [new(bank, slot, animation)] : []));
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
            status = "Unsupported: " + target + " · " + exception.Message;
            readStatus = () => FormatAuthored("model.import.unsupported", "Unsupported: {0} · {1}", target, exception.Message);
        }
        modelBrowser!.AddAsset(new(id, name, group, clip, supported, status + " · Scope: all consumers of this exact target slot · Retained target rig is required", supported) { RigId = target, ReadGroup = readGroup, ReadDetail = () => FormatAuthored("model.import.target-scope", "{0} · Scope: all consumers of this exact target slot · Retained target rig is required", readStatus()) });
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

    private EditableModel ReadImportOriginal(string target, string bank)
    {
        string key = target + "/" + bank;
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
        model = resourceHost!.ModelMods.Resolve(target, model, bank: bank);
        browserImportOriginals.Add(key, model);
        return model;
    }

    private ModelCatalogEntry CatalogEntryForTarget(string target)
    {
        string[] parts = target.Split('/');
        return parts[0] switch
        {
            "field" => new(target, target, "Field", $"field/{parts[1]}/chara.one", target, ModelIndex: int.Parse(parts[2])),
            "world" when parts.Length == 2 => new(target, target, "World character", "world/chara.one", target, ModelIndex: int.Parse(parts[1])),
            "world" => new(target, target, "World static", NativeResourceNames.WorldSettings(resourceHost?.Resources.ResourceLanguage ?? options.ResourceLanguage ?? "en").Path, target, ModelIndex: int.Parse(parts[2])),
            "battle" => new(target, target, parts[1].StartsWith("a0stg", StringComparison.Ordinal) ? "Battle stage" : parts[1].Length > 2 && parts[1][0] == 'd' && parts[1][2] == 'w' ? "Battle weapon" : "Battle model", target, target),
            _ => throw new NotSupportedException("Unknown model domain.")
        };
    }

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
            ModelAssetClip[] chosen = inventory.Clips.Where(clip => clip.ModelTarget == item.Target && (preview || modelBrowser.SelectedAssets.Contains(clip.Target)) && (!preview || activeGroup is null || clip.GroupId == activeGroup)).ToArray();
            if (!preview && !geometry && chosen.Length == 0)
            {
                continue;
            }
            if (preview && !geometry && chosen.Length == 0 && !modelBrowser.Assets.Any(row => row.Supported && (row.Id == "object:" + item.Target || inventory.Clips.Any(clip => clip.ModelTarget == item.Target && clip.Target == row.Id))))
            {
                continue;
            }
            EditableModel original = ReadImportOriginal(item.Target, "embedded");
            EditableModel model = preview ? ModelMods.Preview(original, new(item.Target, item.Model, geometry, []) { PreserveNativeParts = PreservedImportParts(inventory.Objects, item) }) : item.Model;
            objects.Add(item with { Model = model, GeometrySelected = preview ? model.Meshes.Count != 0 : geometry });
            foreach (ModelAssetClip clip in chosen)
            {
                if (!preview)
                {
                    clips.Add(clip);
                    continue;
                }
                ParseClipAddress(clip.Target, out _, out string bank, out int slot);
                EditableModel current = ReadImportOriginal(item.Target, bank);
                bool selected = modelBrowser.SelectedAssets.Contains(clip.Target);
                EditableModel aligned = selected ? ModelMods.Preview(current, new(item.Target, item.Model, false, [new(bank, slot, clip.Animation)])) : current;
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
            List<ModelModReplacement> replacements = [];
            List<string> warnings = [.. browserImportWarnings.Select(read => read())];
            foreach (ModelAssetObject item in selection.Objects)
            {
                ModelAssetClip[] clips = selection.Clips.Where(clip => clip.ModelTarget == item.Target).ToArray();
                if (!item.GeometrySelected && clips.Length == 0)
                {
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
                ModelModReplacement incoming = new(item.Target, item.Model, item.GeometrySelected, selectedClips) { PreserveNativeParts = PreservedImportParts(selection.Objects, item) };
                EditableModel normalized = ModelMods.Preview(ReadImportOriginal(item.Target, "embedded"), incoming with { Clips = [] });
                List<ModelModClipReplacement> normalizedClips = [];
                foreach (string bank in selectedClips.Select(clip => clip.Bank).Distinct())
                {
                    ModelModClipReplacement[] components = selectedClips.Where(clip => clip.Bank == bank).ToArray();
                    EditableModel aligned = ModelMods.Preview(ReadImportOriginal(item.Target, bank), incoming with { ReplaceGeometry = false, Clips = components });
                    normalizedClips.AddRange(components.Select(clip => clip with { Animation = aligned.Animations[clip.Slot] }));
                }
                replacements.Add(new(item.Target, normalized, item.GeometrySelected, normalizedClips) { PreserveNativeParts = incoming.PreserveNativeParts });
            }
            if (replacements.Count == 0)
            {
                throw new InvalidDataException(LocalizeAuthored("model.import.selection-required", "Select at least one matched object or clip component."));
            }
            ModelModInstallPlan plan = ModelModInstaller.Plan(replacements);
            if (warnings.Count != 0 && !await ModelBrowserDialogs.ConfirmAsync(Window.Handle, string.Join("\n", warnings.Distinct()), localizeText: LocalizeUiText))
            {
                return;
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
        string review = FormatAuthored("model.import.write-summary", "Write {0} selected model and animation files to {1}.", plan.Files.Count, package);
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
        modelBrowser!.CloseAssetPanel();
        RefreshModelBrowserEntries(refreshVariants: true);
        modelPreviewIdentity = null;
        modelBrowser.SetMessage(() => published ? LocalizeAuthored("model-browser.import.published", "Selected replacements installed. Reload the scene to apply them.") : LocalizeAuthored("model-browser.import.pending", "Files installed; inspect Mods diagnostics before use."));
    }
}
