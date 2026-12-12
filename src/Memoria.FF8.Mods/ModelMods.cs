using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Mods;

public sealed record ModelModVariant(string ModelId, string PackageId, string RelativePath)
{
    public string Bank { get; init; } = "embedded";
    public int? ClipSlot { get; init; }
    public bool GeometryOnly { get; init; }
    public string? FieldRestRotation { get; init; }
    public bool ExtendedFieldRig { get; init; }
    public ModelVisualMapping? VisualMapping { get; init; }
    internal EditableModel? PreparedVisual { get; init; }
    public bool UsesFieldRigPolicy => ExtendedFieldRig || FieldRestRotation is not null;
}

/// <summary>Immutable model replacements in package precedence order.</summary>
public sealed class ModelMods : IModelOverrideSource
{
    private readonly IReadOnlyList<(ModelModVariant Variant, ModFile File)> files;
    private readonly ConditionalWeakTable<object, ConcurrentDictionary<(string Id, string Bank), object>> replacements = new();

    private ModelMods(IReadOnlyList<(ModelModVariant Variant, ModFile File)> files)
    {
        this.files = files;
        Variants = Array.AsReadOnly(files.Select(item => item.Variant).ToArray());
    }

    public static ModelMods Empty { get; } = new([]);
    public IReadOnlyList<ModelModVariant> Variants { get; }

    internal static bool IsModelPresentationOnly(IEnumerable<string> paths)
    {
        bool hasModel = false;
        foreach (string path in paths)
        {
            if (path.StartsWith("models/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
            {
                hasModel = true;
                continue;
            }
            if (!path.Equals("mod.ini", StringComparison.OrdinalIgnoreCase) && !path.Equals(NativeModDescriptor.FileName, StringComparison.OrdinalIgnoreCase) && !path.Equals("README.md", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return hasModel;
    }

    public bool HasModelOverride(string modelId) => files.Any(item => item.Variant.ModelId.Equals(modelId, StringComparison.OrdinalIgnoreCase) && item.Variant.Bank == "embedded");
    public IReadOnlyList<string> BattleBanks(string modelId)
    {
        ModelModVariant[] variants = Variants.Where(item => item.ModelId.Equals(modelId, StringComparison.OrdinalIgnoreCase)).ToArray();
        IEnumerable<string> visualBanks = variants.FirstOrDefault(item => item.ClipSlot is null)?.VisualMapping?.Slots.Select(slot => slot.Bank.ToLowerInvariant()) ?? [];
        return variants.Select(item => item.Bank).Concat(visualBanks).Where(bank => bank != "embedded").Distinct(StringComparer.Ordinal).ToArray();
    }

    public ModelMods ForPackage(string packageId) => new(files.Where(file => file.Variant.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase)).ToArray());

    public const string DraftPackageId = "<model import draft>";

    public ModelMods WithDraft(ModelModInstallPlan plan)
    {
        ModCatalogSnapshot draft = new(0, [], plan.Files.Select(file => new ModFile(DraftPackageId, ModFormat.Memoria, file.RelativePath, 0, () => file.Content)));
        if (!TryPrepare(draft, out ModelMods imports, out IReadOnlyList<ModDiagnostic> diagnostics))
        {
            throw new InvalidDataException(string.Join("\n", diagnostics.Select(diagnostic => $"{diagnostic.RelativePath}: {diagnostic.Message}")));
        }
        return new(imports.files.Concat(files).ToArray());
    }

    public string? ClipProvider(string target, string bank, int slot, string? packageId = null)
    {
        return Variants.FirstOrDefault(component => component.ModelId.Equals(target, StringComparison.OrdinalIgnoreCase) && component.Bank == bank && (packageId is null || component.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase)) && !component.GeometryOnly && (component.ClipSlot is null || component.ClipSlot == slot))?.PackageId;
    }

    public static bool TryPrepare(ModCatalogSnapshot catalog, out ModelMods result, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        List<(ModelModVariant Variant, ModFile File)> files = [];
        List<ModDiagnostic> notices = [];
        bool valid = true;
        foreach (ModFile file in catalog.Files.Where(file => file.Format == ModFormat.Memoria && file.RelativePath.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) && !file.RelativePath.StartsWith("scene3d/", StringComparison.OrdinalIgnoreCase) && !file.RelativePath.StartsWith("visuals/", StringComparison.OrdinalIgnoreCase) && !FieldSpringBoneMods.IsSpringDocumentPath(file.RelativePath)))
        {
            try
            {
                byte[] bytes = file.ReadBytes();
                EditableModel model = ModelExchange.ImportGlb(bytes, allowBoneCountChange: true).Model;
                if (model.ImportTarget is null && model.ExchangeManifest is not null)
                {
                    foreach (ModelModOutput output in PrepareLinked(bytes))
                    {
                        ModFile component = new(file.PackageId, file.Format, file.RelativePath, file.Revision, () => output.Content);
                        Add(component, ModelExchange.ImportGlb(output.Content, allowBoneCountChange: true).Model);
                    }
                }
                else
                {
                    Add(file, model);
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException or OverflowException or System.Text.Json.JsonException)
            {
                valid = false;
                notices.Add(new("Memoria.InvalidModel", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        result = valid ? new(Array.AsReadOnly(files.ToArray())) : Empty;
        diagnostics = Array.AsReadOnly(notices.ToArray());
        return valid;

        void Add(ModFile file, EditableModel model)
        {
            ModelModVariant variant;
            if (model.ImportTarget is { } target)
            {
                target.Validate();
                variant = new(target.ModelId.ToLowerInvariant(), file.PackageId, file.RelativePath) { Bank = target.Bank.ToLowerInvariant(), ClipSlot = target.ClipSlot, GeometryOnly = target.Mode == "geometry", FieldRestRotation = target.FieldRestRotation, ExtendedFieldRig = target.Version == 3, VisualMapping = target.VisualMapping };
            }
            else
            {
                variant = Parse(file);
                notices.Add(new("Memoria.LegacyModelPath", "Missing memoria_import metadata; using the legacy model path. Reimport or add metadata before moving this GLB.", file.PackageId, file.RelativePath));
            }
            if (variant.ClipSlot is not null && (model.Meshes.Count != 0 || model.Animations.Count != 1))
            {
                throw new InvalidDataException("A selective clip file must contain exactly one animation and no geometry.");
            }
            if (variant.VisualMapping is { } mapping)
            {
                if (model.Meshes.Count == 0)
                {
                    throw new InvalidDataException("A bound visual model requires geometry.");
                }
                _ = mapping.Resolve(model);
                if (!files.Any(item => item.Variant.ModelId == variant.ModelId && item.Variant.ClipSlot is null))
                {
                    // Field actors and battle banks share the decoded geometry of the winning presentation.
                    variant = variant with { PreparedVisual = model };
                }
            }
            else if (variant.GeometryOnly && model.Animations.Count != 0)
            {
                throw new InvalidDataException("A geometry replacement must not contain animations.");
            }
            if (variant.VisualMapping is null && (model.Meshes.Any(mesh => mesh.MorphTargets.Count != 0) || model.Animations.Any(clip => clip.MorphChannels.Count != 0)))
            {
                throw new InvalidDataException("Morph targets require a bound visual model with its authored actions.");
            }
            if (files.Any(item => item.File.PackageId.Equals(file.PackageId, StringComparison.OrdinalIgnoreCase) && item.Variant.ModelId == variant.ModelId && item.Variant.Bank == variant.Bank && item.Variant.ClipSlot == variant.ClipSlot))
            {
                throw new InvalidDataException("Multiple GLBs in one package replace the same model geometry or clip slot.");
            }
            files.Add((variant, file));
        }
    }

    private static IReadOnlyList<ModelModOutput> PrepareLinked(byte[] bytes)
    {
        ModelAssetImportInventory inventory = ModelAssetExchange.InspectGlb(bytes);
        List<ModelModReplacement> replacements = [];
        foreach (ModelAssetObject item in inventory.Objects)
        {
            ModelModClipReplacement[] clips = inventory.Clips.Where(clip => clip.ModelTarget == item.Target).Select(clip =>
            {
                string prefix = item.Target + "/clips/";
                string[] suffix = clip.Target.StartsWith(prefix, StringComparison.Ordinal) ? clip.Target[prefix.Length..].Split('/') : [];
                if (suffix.Length != 2 || !IsBank(suffix[0]) || !int.TryParse(suffix[1], out int slot) || slot is < 0 or > 65535)
                {
                    throw new InvalidDataException("The linked manifest has an invalid clip target.");
                }
                return new ModelModClipReplacement(suffix[0], slot, clip.Animation);
            }).ToArray();
            if (item.GeometrySelected || clips.Length != 0)
            {
                int[] preserved = inventory.Objects.Where(other => other.Target != item.Target && other.RigId == item.RigId && other.GeometrySelected && other.ReplacedPart?.StartsWith("mesh/", StringComparison.Ordinal) == true).Select(other => int.TryParse(other.ReplacedPart![5..], out int part) && part is >= 0 and < 256 ? part : throw new InvalidDataException("Invalid native replacement part.")).Distinct().ToArray();
                replacements.Add(new(item.Target, item.Model, item.GeometrySelected, clips) { PreserveNativeParts = preserved });
            }
        }
        if (replacements.Count == 0)
        {
            throw new InvalidDataException("The linked GLB contains no importable model geometry or clips.");
        }
        return ModelModInstaller.Plan(replacements).Files;
    }

    private static ModelModVariant Parse(ModFile file)
    {
        if (!file.RelativePath.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Missing memoria_import metadata and the GLB is outside a recognized legacy models/ path; the mod cannot be loaded.");
        }
        string address = file.RelativePath[7..^4].ToLowerInvariant();
        string bank = "embedded";
        int? slot = null;
        bool geometry = address.EndsWith(".geometry", StringComparison.Ordinal);
        if (geometry)
        {
            address = address[..^9];
        }
        int marker = address.IndexOf(".clips/", StringComparison.Ordinal);
        if (marker >= 0)
        {
            string[] suffix = address[(marker + 7)..].Split('/');
            if (suffix.Length != 2 || !IsBank(suffix[0]) || !int.TryParse(suffix[1], out int index) || index < 0 || index > 65535)
            {
                throw new InvalidDataException("A clip replacement requires models/<model>.clips/<bank>/<slot>.glb.");
            }
            bank = suffix[0];
            slot = index;
            address = address[..marker];
        }
        if (!IsModelId(address))
        {
            throw new InvalidDataException("Model replacements require a supported logical model address.");
        }
        return new(address, file.PackageId, file.RelativePath) { Bank = bank, ClipSlot = slot, GeometryOnly = geometry };
    }

    public static bool IsBank(string bank) => ModelImportTarget.IsBank(bank);

    public EditableModel Resolve(string modelId, EditableModel original, string? packageId = null, string bank = "embedded")
    {
        return ResolveComponents(original, BankComponents(modelId, bank, packageId), bank);
    }

    public EditableModel Load(ModelModVariant variant, EditableModel original)
    {
        var item = files.FirstOrDefault(item => item.Variant == variant);
        if (item.File is null)
        {
            throw new FileNotFoundException("The model variant is no longer present in the active catalog.");
        }
        return ResolveComponents(original, [item]);
    }

    public FieldModel Apply(string modelId, FieldModel original) => Apply(modelId, "embedded", original, model => ModelExchange.FromField(model, modelId.StartsWith("world/", StringComparison.OrdinalIgnoreCase) ? ModelExchange.WorldFramesPerSecond : ModelExchange.FramesPerSecond), (model, source) => ApplyResolvedFieldModel(source, model, HasGeometryOverride(modelId, "embedded")));

    public IReadOnlyList<ModelAnimation> ResolveNativeFieldClips(string modelId, FieldModel original)
    {
        // The crossover adapters bind anatomical owners from original field geometry.
        var geometry = Variants.FirstOrDefault(item => item.ModelId.Equals(modelId, StringComparison.OrdinalIgnoreCase) && item.ClipSlot is null);
        return geometry is { VisualMapping: null } ? original.Animations : Apply(modelId, original).Animations;
    }

    public BattleModel Apply(string modelId, BattleModel original) => ApplyBattleBank(modelId, "embedded", original);
    public BattleModel ApplyBattleBank(string modelId, string bank, BattleModel original)
    {
        return Apply(modelId, bank, original, ModelExchange.FromBattleGameplay, (model, source) =>
        {
            if (model.ImportTarget?.VisualMapping is not null)
            {
                BattleModel gameplay = model.NativeClipSource is { } native ? ModelModAnimationConverter.ToBattle(native, source) : source;
                return ModelVisualTargets.Battle(gameplay, model, bank);
            }
            return ModelModAnimationConverter.ToBattle(model, HasGeometryOverride(modelId, bank) ? ApplyBattleGeometry(model, source) : source with { EditableOverride = model });
        });
    }
    public BattleStage Apply(string modelId, BattleStage original) => Apply(modelId, "embedded", original, ModelExchange.FromStage, (model, source) => model.ImportTarget?.VisualMapping is not null ? ModelVisualTargets.Stage(source, model) : throw new NotSupportedException("Battle stage replacement requires a visual model binding."));
    public WorldStaticModel Apply(string modelId, WorldStaticModel original) => Apply(modelId, "embedded", original, ModelExchange.FromWorld, (model, source) => model.ImportTarget?.VisualMapping is not null ? ModelVisualTargets.World(source, model) : ModelExchange.ToWorld(model, source));

    private bool HasGeometryOverride(string modelId, string bank) => files.Any(item => item.Variant.ModelId.Equals(modelId, StringComparison.OrdinalIgnoreCase) && item.Variant.Bank == bank && item.Variant.ClipSlot is null);

    private IEnumerable<(ModelModVariant Variant, ModFile File)> BankComponents(string modelId, string bank, string? packageId = null)
    {
        var target = files.Where(item => item.Variant.ModelId.Equals(modelId, StringComparison.OrdinalIgnoreCase) && (packageId is null || item.Variant.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase)));
        if (bank == "embedded")
        {
            return target.Where(item => item.Variant.Bank == "embedded");
        }
        var geometry = target.FirstOrDefault(item => item.Variant.ClipSlot is null);
        return target.Where(item => item.Variant.Bank == bank && item.Variant.ClipSlot is not null || geometry.Variant?.VisualMapping is not null && item == geometry);
    }

    private T Apply<T>(string modelId, string bank, T original, Func<T, EditableModel> from, Func<EditableModel, T, T> to) where T : class
    {
        var matches = BankComponents(modelId, bank).ToArray();
        if (matches.Length == 0)
        {
            return original;
        }
        var key = (modelId.ToLowerInvariant(), bank);
        ConcurrentDictionary<(string Id, string Bank), object> originalReplacements = replacements.GetValue(original, static _ => new());
        if (originalReplacements.TryGetValue(key, out object? cached))
        {
            return (T)cached;
        }
        var winning = matches.FirstOrDefault(item => item.Variant.ClipSlot is null);
        bool visualOnly = winning.Variant?.VisualMapping is not null && matches.All(item => item.Variant.GeometryOnly);
        EditableModel model = visualOnly ? winning.Variant!.PreparedVisual ?? ReadComponent(winning.File) : ResolveComponents(from(original), matches, bank);
        T replacement = to(model, original);
        return (T)originalReplacements.GetOrAdd(key, replacement);
    }

    private static EditableModel ResolveComponents(EditableModel original, IEnumerable<(ModelModVariant Variant, ModFile File)> matches, string bank = "embedded")
    {
        var components = matches.Reverse().ToArray();
        var winningGeometry = components.LastOrDefault(item => item.Variant.ClipSlot is null);
        if (winningGeometry.Variant?.VisualMapping is { } visualMapping)
        {
            EditableModel visual = winningGeometry.Variant.PreparedVisual ?? ReadComponent(winningGeometry.File);
            _ = visualMapping.Resolve(visual, original.Bones.Count, original.Animations.Count, bank);
            int whole = Array.FindLastIndex(components, item => item.Variant.ClipSlot is null && !item.Variant.GeometryOnly);
            var clips = components.Skip(Math.Max(0, whole)).Where(item => item.Variant.ClipSlot is not null && item.Variant.Bank == bank).GroupBy(item => item.Variant.ClipSlot).Select(group => group.Last()).ToArray();
            EditableModel? nativeTracks = whole >= 0 ? AlignRetainedRig(original, ReadComponent(components[whole].File) with { Meshes = [] }) : null;
            foreach (var clip in clips)
            {
                nativeTracks = Merge(nativeTracks ?? original, clip.Variant, ReadComponent(clip.File));
            }
            return visual with { NativeClipSource = nativeTracks };
        }
        components = components.Where(item => item.Variant.VisualMapping is null).ToArray();
        if (components.Any(item => item.Variant.UsesFieldRigPolicy))
        {
            return ResolveFieldRig(original, components);
        }
        EditableModel model = original;
        foreach (var item in components)
        {
            model = Merge(model, item.Variant, ReadComponent(item.File));
        }
        return model;
    }

    private static EditableModel ReadComponent(ModFile file)
    {
        return ModelExchange.ImportGlb(file.ReadBytes(), allowBoneCountChange: true).Model;
    }

    private static EditableModel ResolveFieldRig(EditableModel original, IReadOnlyList<(ModelModVariant Variant, ModFile File)> components)
    {
        // A whole-model entry replaces lower-priority geometry and clips. It has no retained-rig contract.
        int lastWholeModel = -1;
        int lastGeometry = -1;
        for (int index = 0; index < components.Count; index++)
        {
            ModelModVariant variant = components[index].Variant;
            if (variant.ClipSlot is null)
            {
                lastGeometry = index;
                if (!variant.GeometryOnly)
                {
                    lastWholeModel = index;
                }
            }
        }
        if (lastGeometry == lastWholeModel || !components[lastGeometry].Variant.UsesFieldRigPolicy)
        {
            EditableModel strict = original;
            foreach (var item in components.Skip(lastWholeModel < 0 ? 0 : lastWholeModel).Where(item => !item.Variant.UsesFieldRigPolicy))
            {
                strict = Merge(strict, item.Variant, ReadComponent(item.File));
            }
            return strict;
        }
        if (lastWholeModel >= 0)
        {
            throw new NotSupportedException("A retained field rig cannot be combined with a whole-model replacement. Use separate geometry and clip components.");
        }

        var winningGeometry = components[lastGeometry];
        EditableModel geometry = ReadComponent(winningGeometry.File);
        EditableModel model = ApplyGeometry(original, original, winningGeometry.Variant, geometry, ReadRetainedParts(geometry));
        Dictionary<int, (ModelModVariant Variant, ModFile File)> selectedClips = [];
        foreach (var item in components.Where(item => item.Variant.ClipSlot is not null))
        {
            selectedClips[item.Variant.ClipSlot!.Value] = item;
        }
        model = ApplyFieldStockClipPolicy(original, model, winningGeometry.Variant.FieldRestRotation, selectedClips.Keys);
        foreach (var item in selectedClips.Values)
        {
            EditableModel clip = ReadComponent(item.File);
            // Stock-rig clips and edited-rig clips carry absolute local keys. Missing keys sample edited rest.
            EditableModel aligned = AlignFieldClip(original, model, clip);
            ValidateNativeTracks(aligned);
            ModelModAnimationConverter.Validate(aligned);
            model = SetClip(model, item.Variant.ClipSlot!.Value, aligned);
        }
        return model;
    }

    private static EditableModel AlignFieldClip(EditableModel original, EditableModel effective, EditableModel clip)
    {
        if (Math.Abs(original.NativeFramesPerSecond - clip.NativeFramesPerSecond) > 0.0001f)
        {
            throw new NotSupportedException("The imported clip clock does not match the target native playback contract.");
        }
        bool extended = effective.ImportTarget?.Version == 3;
        EditableModel effectiveNative = extended ? effective with { Bones = effective.Bones.Take(original.Bones.Count).ToArray() } : effective;
        try
        {
            return AlignRetainedRig(effectiveNative, clip, allowExtraJoints: extended);
        }
        catch (NotSupportedException editedRigError)
        {
            // Validate stock authoring as a second supported rig. The resulting track IDs are identical.
            try
            {
                return AlignRetainedRig(original, clip, allowExtraJoints: extended) with { Bones = effectiveNative.Bones };
            }
            catch (NotSupportedException stockRigError)
            {
                throw new NotSupportedException($"The authored clip must use the effective edited field rig or the original stock rig. Edited rig: {editedRigError.Message} Stock rig: {stockRigError.Message}", editedRigError);
            }
        }
    }

    private static EditableModel ApplyFieldStockClipPolicy(EditableModel stock, EditableModel edited, string? policy, IEnumerable<int> supplied)
    {
        HashSet<int> covered = supplied.ToHashSet();
        int[] uncovered = Enumerable.Range(0, stock.Animations.Count).Where(slot => !covered.Contains(slot)).ToArray();
        if (policy == ModelImportTarget.RequireReplacementClips && uncovered.Length != 0)
        {
            throw new NotSupportedException($"Supply a replacement for every native field clip. Missing slots: {string.Join(", ", uncovered)}.");
        }
        EditableAnimation[] animations = stock.Animations.ToArray();
        if (policy == ModelImportTarget.LocalRotationDelta)
        {
            foreach (int slot in uncovered)
            {
                EditableAnimation animation = animations[slot];
                animations[slot] = animation with { Channels = animation.Channels.Select(channel => ApplyStockRotation(channel, stock.Bones[channel.Bone], edited.Bones[channel.Bone])).ToArray() };
            }
        }
        return edited with { Animations = animations };
    }

    private static EditableAnimationChannel ApplyStockRotation(EditableAnimationChannel channel, EditableBone stock, EditableBone edited)
    {
        if (channel.Path != "rotation" || RotationDifference(stock.Rotation, edited.Rotation) <= 0.00001f)
        {
            return channel;
        }
        if (channel.Interpolation != "LINEAR")
        {
            throw new NotSupportedException("Stock field rotation tracks must contain native absolute linear samples.");
        }
        // System.Numerics row matrices use R(sample) * inverse(R(stockRest)) * R(editedRest).
        // Hamilton quaternion multiplication has the opposite order for these row matrices.
        Quaternion correction = edited.Rotation * Quaternion.Inverse(stock.Rotation);
        Vector4[] values = channel.Values.Select(value =>
        {
            Quaternion rotation = Quaternion.Normalize(correction * new Quaternion(value.X, value.Y, value.Z, value.W));
            return new Vector4(rotation.X, rotation.Y, rotation.Z, rotation.W);
        }).ToArray();
        return channel with { Values = values };
    }

    private static BattleModel ApplyBattleGeometry(EditableModel edited, BattleModel original)
    {
        byte[] bytes = NativeBattleModelGeometryWriter.Encode(edited, ModelExchange.FromBattleGameplay(original with { EditableOverride = null }));
        return ModelExchange.ToBattle(edited, original) with
        {
            NativeControlMeshes = original.NativeControlMeshes ?? original.Meshes,
            NativeGeometryBytes = System.Collections.Immutable.ImmutableArray.CreateRange(bytes),
            NativeRenderGeometry = Memoria.FF8.Runtime.NativeBattleRawGeometryReader.Read(bytes, original.Bones.Count)
        };
    }

    internal static EditableModel Merge(EditableModel original, ModelModVariant variant, EditableModel edited)
    {
        if (variant.ClipSlot is null && !variant.GeometryOnly)
        {
            return edited;
        }
        if (variant.ClipSlot is not null && Math.Abs(original.NativeFramesPerSecond - edited.NativeFramesPerSecond) > 0.0001f)
        {
            throw new NotSupportedException("The imported clip clock does not match the target native playback contract.");
        }
        if (variant.GeometryOnly)
        {
            return ApplyGeometry(original, original, variant, edited, ReadRetainedParts(edited));
        }
        edited = AlignRetainedRig(original, edited);
        ValidateNativeTracks(edited);
        return SetClip(original, variant.ClipSlot!.Value, edited);
    }

    private static EditableModel SetClip(EditableModel original, int slot, EditableModel edited)
    {
        if (slot < 0 || slot >= original.Animations.Count)
        {
            throw new InvalidDataException($"Clip slot {slot} is absent from the target bank; adding gameplay slots is unsupported.");
        }
        EditableAnimation[] animations = original.Animations.ToArray();
        animations[slot] = edited.Animations.Single();
        return original with { Animations = animations };
    }

    private static int[] ReadRetainedParts(EditableModel geometry)
    {
        return geometry.NativeMetadata.ValueKind == System.Text.Json.JsonValueKind.Object && geometry.NativeMetadata.TryGetProperty("memoria_preserve_native_parts", out var parts)
            ? parts.EnumerateArray().Select(part => part.GetInt32()).ToArray()
            : [];
    }

    private static EditableModel ApplyGeometry(EditableModel stock, EditableModel prior, ModelModVariant variant, EditableModel geometry, IReadOnlyList<int> retainedParts)
    {
        EditableModel aligned = AlignRetainedRig(stock, geometry, variant.FieldRestRotation is not null, variant.ExtendedFieldRig);
        // Older field geometry exports used native slot order without writing the material binding.
        if (variant.ModelId.StartsWith("field/", StringComparison.OrdinalIgnoreCase) && aligned.Meshes.All(mesh => mesh.NativeTexture < 0) &&
            aligned.Textures.Count == stock.Textures.Count && Enumerable.Range(0, aligned.Textures.Count).All(slot => ResourceTextureList.LogicalSize(aligned.Textures, slot) == ResourceTextureList.LogicalSize(stock.Textures, slot)))
        {
            aligned = aligned with { Meshes = aligned.Meshes.Select(mesh => mesh with { NativeTexture = mesh.Texture }).ToArray() };
        }
        if (variant.UsesFieldRigPolicy && (retainedParts.Count != 0 || aligned.Meshes.Count == 0))
        {
            throw new NotSupportedException("An edited field rig requires a complete geometry replacement. Export the entire skin with its inverse binds.");
        }
        return RetainParts(prior, prior with { Bones = aligned.Bones, Meshes = aligned.Meshes, Textures = aligned.Textures, ImportTarget = variant.UsesFieldRigPolicy ? geometry.ImportTarget : prior.ImportTarget }, retainedParts);
    }

    public static EditableModel Preview(EditableModel original, ModelModReplacement replacement, EditableModel? fieldStock = null)
    {
        if (replacement.VisualMapping is { } visualMapping)
        {
            if (!replacement.ReplaceGeometry || replacement.FieldRestRotation is not null || replacement.PreserveNativeParts.Count != 0 || replacement.Model.Meshes.Count == 0)
            {
                throw new InvalidDataException("A visual model binding requires complete geometry and its own rest pose.");
            }
            EditableModel stock = fieldStock ?? original.NativeClipSource ?? original;
            _ = visualMapping.Resolve(replacement.Model, stock.Bones.Count, stock.Animations.Count);
            ModelImportTarget target = replacement.GeometryTarget();
            target.Validate();
            EditableModel? nativeClips = null;
            if (replacement.Clips.Count != 0)
            {
                nativeClips = Preview(stock, replacement with { Model = stock, ReplaceGeometry = false, VisualMapping = null });
            }
            return replacement.Model with { ImportTarget = target, NativeClipSource = nativeClips };
        }
        if (original.Kind == "stage" && replacement.ReplaceGeometry)
        {
            throw new NotSupportedException("Battle stage replacement requires an unsupported native stage geometry binding. Stage export remains available.");
        }
        if (!replacement.ReplaceGeometry && replacement.Clips.Count == 0 && replacement.FieldRestRotation is null)
        {
            _ = AlignRetainedRig(original, replacement.Model);
            return original;
        }
        EditableModel result = original;
        if (replacement.ReplaceGeometry)
        {
            ModelImportTarget target = replacement.GeometryTarget(original.Bones.Count(bone => bone.IsJoint));
            target.Validate();
            ModelModVariant variant = new(replacement.ModelId, "", "") { GeometryOnly = true, FieldRestRotation = target.FieldRestRotation, ExtendedFieldRig = target.Version == 3 };
            result = ApplyGeometry(original, original, variant, replacement.Model with { ImportTarget = target, Animations = [] }, replacement.PreserveNativeParts);
            if (original.Kind == "battle")
            {
                _ = NativeBattleModelGeometryWriter.Encode(result, original);
            }
        }
        else if (replacement.FieldRestRotation is not null)
        {
            throw new NotSupportedException("A field rest rotation policy belongs to a geometry replacement.");
        }
        if (replacement.FieldRestRotation is { } policy)
        {
            if (replacement.Clips.Any(clip => clip.Bank != "embedded"))
            {
                throw new NotSupportedException("Edited field rest rotations can only be combined with embedded native clip slots.");
            }
            result = ApplyFieldStockClipPolicy(original, result, policy, replacement.Clips.Select(clip => clip.Slot));
        }

        HashSet<(string Bank, int Slot)> targets = [];
        foreach (ModelModClipReplacement clip in replacement.Clips)
        {
            if (!targets.Add((clip.Bank, clip.Slot)) || clip.Slot < 0 || clip.Slot >= result.Animations.Count)
            {
                throw new InvalidDataException("The selection duplicates a target clip or maps to an absent gameplay slot.");
            }
            EditableModel authored = replacement.Model with { Bones = clip.AuthoredBones ?? replacement.Model.Bones, Meshes = [], Animations = [clip.Animation] };
            EditableModel selected;
            if (original.Kind == "field" && result.ImportTarget?.Version >= 2)
            {
                selected = AlignFieldClip(fieldStock ?? original, result, authored);
            }
            else
            {
                if (Math.Abs(original.NativeFramesPerSecond - authored.NativeFramesPerSecond) > 0.0001f)
                {
                    throw new NotSupportedException("The imported clip clock does not match the target native playback contract.");
                }
                selected = AlignRetainedRig(original, authored);
            }
            ValidateNativeTracks(selected);
            ModelModAnimationConverter.Validate(selected);
            result = SetClip(result, clip.Slot, selected);
        }
        return result;
    }

    public static FieldModel ApplyResolvedFieldModel(FieldModel original, EditableModel model, bool replaceGeometry)
    {
        if (model.ImportTarget?.VisualMapping is { } mapping)
        {
            FieldModel source = model.NativeClipSource is { } native ? ModelModAnimationConverter.ToField(native, original) : original;
            if (model.ImportTarget.ModelId.StartsWith("world/", StringComparison.Ordinal))
            {
                return ModelVisualTargets.World(source, model);
            }
            return FieldVisualRig.Bind(source, model, mapping.Resolve(model, source.Bones.Count, source.Animations.Count));
        }
        FieldModel geometry = replaceGeometry ? ModelExchange.ToField(model, original) : original with { EditableOverride = model };
        return ModelModAnimationConverter.ToField(model, geometry);
    }

    private static EditableModel RetainParts(EditableModel original, EditableModel edited, IReadOnlyList<int> retained)
    {
        List<EditableMesh> meshes = edited.Meshes.ToList();
        List<Albeoris.Games.FF8.Imaging.PixelImage> textures = edited.Textures.ToList();
        foreach (int part in retained.Distinct())
        {
            if (part < 0 || !original.Meshes.Any(mesh => mesh.NativePart == part))
            {
                throw new InvalidDataException("A retained native geometry part is absent from the target model.");
            }
            if (meshes.Any(mesh => mesh.NativePart == part))
            {
                continue;
            }
            foreach (EditableMesh mesh in original.Meshes.Where(mesh => mesh.NativePart == part))
            {
                int texture = mesh.Texture;
                if (texture >= 0)
                {
                    texture = textures.Count;
                    textures.Add(original.Textures[mesh.Texture]);
                }
                meshes.Add(mesh with { Texture = texture });
            }
        }
        return edited with { Meshes = meshes, Textures = textures };
    }

    private static void ValidateNativeTracks(EditableModel model)
    {
        foreach (EditableAnimation animation in model.Animations)
        {
            if (animation.MorphChannels.Count != 0)
            {
                throw new NotSupportedException("Animated morphs require an authored clip on a bound visual model.");
            }
            double frames = Math.Round(animation.Duration * model.NativeFramesPerSecond) + 1;
            if (frames < 1 || frames > (model.Kind == "battle" ? 255 : 65535) || Math.Abs((frames - 1) / model.NativeFramesPerSecond - animation.Duration) > 0.001)
            {
                throw new NotSupportedException("The clip duration must fit the native frame grid and frame-count range.");
            }
            foreach (EditableAnimationChannel channel in animation.Channels)
            {
                EditableBone bone = model.Bones[channel.Bone];
                IEnumerable<Vector4> keys = channel.Interpolation == "CUBICSPLINE" ? channel.Values.Where((_, index) => index % 3 == 1) : channel.Values;
                if (!bone.IsJoint)
                {
                    throw new NotSupportedException("Animation of exporter helper nodes cannot be represented by the native rig.");
                }
                if (channel.Path == "translation" && bone.Parent >= 0 && keys.Any(value => Vector3.Distance(new(value.X, value.Y, value.Z), bone.Translation) > 0.001f))
                {
                    throw new NotSupportedException("Native clips cannot animate non-root joint translations.");
                }
                if (model.Kind == "field" && channel.Path == "scale" && keys.Any(value => Vector3.Distance(new(value.X, value.Y, value.Z), Vector3.One) > 0.001f))
                {
                    throw new NotSupportedException("Native field clips cannot represent animated scale.");
                }
            }
        }
    }

    internal static EditableModel AlignRetainedRig(EditableModel original, EditableModel edited, bool allowRestRotations = false, bool allowExtraJoints = false)
    {
        int[] originals = Enumerable.Range(0, original.Bones.Count).Where(index => original.Bones[index].IsJoint).ToArray();
        int[] incoming = Enumerable.Range(0, edited.Bones.Count).Where(index => edited.Bones[index].IsJoint).ToArray();
        if (original.Kind != edited.Kind)
        {
            throw new NotSupportedException($"Expected a {original.Kind} model for the selected target. The input is {edited.Kind}.");
        }
        Dictionary<int, int> map = [];
        List<string> errors = [];
        List<int> extraJoints = [];
        foreach (int index in incoming)
        {
            EditableBone bone = edited.Bones[index];
            int[] matches = originals.Where(target => bone.NativeIndex >= 0 ? original.Bones[target].NativeIndex == bone.NativeIndex : original.Bones[target].Name == bone.Name).ToArray();
            if (allowExtraJoints && bone.NativeIndex < 0 && matches.Length == 0)
            {
                extraJoints.Add(index);
                continue;
            }
            if (matches.Length != 1 || map.ContainsValue(matches[0]))
            {
                errors.Add($"{JointName(bone)} cannot be matched uniquely. Preserve its exported native joint ID or name.");
                continue;
            }
            map.Add(index, matches[0]);
        }
        foreach (int target in originals.Except(map.Values))
        {
            errors.Add($"{JointName(original.Bones[target])} is missing from the imported rig.");
        }
        foreach ((int index, int target) in map)
        {
            EditableBone a = original.Bones[target];
            EditableBone b = edited.Bones[index];
            int parent = b.Parent;
            while (parent >= 0 && !map.ContainsKey(parent))
            {
                EditableBone helper = edited.Bones[parent];
                if (helper.IsJoint)
                {
                    errors.Add($"{JointName(a)} has a different parent. New joints must be on branches below the native skeleton.");
                    break;
                }
                if (helper.Translation.Length() > 0.001f || Vector3.Distance(helper.Scale, Vector3.One) > 0.001f || RotationDifference(helper.Rotation, Quaternion.Identity) > 0.00001f)
                {
                    errors.Add($"{JointName(a)} has a transformed helper parent '{helper.Name}'. Apply helper transforms before export.");
                    break;
                }
                parent = helper.Parent;
            }
            int expectedParent = parent < 0 ? -1 : map.GetValueOrDefault(parent, -2);
            if (a.Parent != expectedParent)
            {
                string expected = a.Parent < 0 ? "root" : JointName(original.Bones[a.Parent]);
                errors.Add($"{JointName(a)} has a different parent. Restore its native parent ({expected}).");
            }
            if (Vector3.Distance(a.Translation, b.Translation) > 0.001f)
            {
                errors.Add($"{JointName(a)} has a different local rest translation. Restore the native translation.");
            }
            if (Vector3.Distance(a.Scale, b.Scale) > 0.001f)
            {
                errors.Add($"{JointName(a)} has a different local rest scale. Restore the native scale.");
            }
            if (!allowRestRotations && RotationDifference(a.Rotation, b.Rotation) > 0.00001f)
            {
                errors.Add($"{JointName(a)} has a different local rest rotation. Restore the native rotation.");
            }
        }
        if (errors.Count != 0)
        {
            throw new NotSupportedException(string.Join(" ", errors));
        }
        IReadOnlyList<EditableBone> bones = original.Bones;
        if (allowRestRotations || extraJoints.Count != 0)
        {
            List<EditableBone> resolved = original.Bones.ToList();
            if (allowRestRotations)
            {
                foreach ((int source, int target) in map)
                {
                    if (RotationDifference(resolved[target].Rotation, edited.Bones[source].Rotation) > 0.00001f)
                    {
                        resolved[target] = resolved[target] with { Rotation = edited.Bones[source].Rotation };
                    }
                }
            }
            if (extraJoints.Count != 0)
            {
                AppendFieldBranches(edited.Bones, extraJoints, map, resolved);
            }
            bones = resolved.ToArray();
        }
        EditableAnimation[] animations = edited.Animations.Select(RemapAnimation).ToArray();
        EditableMesh[] meshes = edited.Meshes.Select(mesh => mesh with
        {
            Node = -1,
            RigId = original.Bones.FirstOrDefault(bone => bone.IsJoint)?.RigId,
            Vertices = mesh.Vertices.Select(vertex => vertex with { Joints = new(Map(vertex.Joints.X, vertex.Weights.X), Map(vertex.Joints.Y, vertex.Weights.Y), Map(vertex.Joints.Z, vertex.Weights.Z), Map(vertex.Joints.W, vertex.Weights.W)) }).ToArray(),
            InverseBindMatrices = mesh.InverseBindMatrices?.ToDictionary(pair => map[pair.Key], pair => pair.Value)
        }).ToArray();
        return edited with { Bones = bones, Meshes = meshes, Animations = animations, NativeFramesPerSecond = original.NativeFramesPerSecond, NativeMetadata = original.NativeMetadata };

        EditableAnimation RemapAnimation(EditableAnimation animation)
        {
            EditableAnimation mapped = animation with { Channels = animation.Channels.Where(KeepNativeChannel).Select(channel => channel with { Bone = map[channel.Bone] }).ToArray() };
            if (mapped.Channels.Count != animation.Channels.Count && (mapped.Channels.Count == 0 || mapped.Duration != animation.Duration))
            {
                throw new NotSupportedException($"Clip '{animation.Name}' needs a native animation track through its final sample to preserve the slot duration.");
            }
            return mapped;
        }

        bool KeepNativeChannel(EditableAnimationChannel channel)
        {
            if (!map.TryGetValue(channel.Bone, out int target))
            {
                throw new NotSupportedException("Animation of exporter helper nodes is unsupported.");
            }
            if (target < original.Bones.Count)
            {
                return true;
            }
            if (!IsRestChannel(channel, bones[target]))
            {
                throw new NotSupportedException($"Additional field joint '{bones[target].Name}' has animated keys. Use its local rest transform and spring settings, or export only native animation tracks.");
            }
            return false;
        }

        float Map(float joint, float weight) => weight == 0 ? 0 : map.TryGetValue((int)joint, out int target) ? target : throw new NotSupportedException("A weighted joint is absent from the retained rig.");
    }

    private static void AppendFieldBranches(IReadOnlyList<EditableBone> authored, IEnumerable<int> extraJoints, Dictionary<int, int> map, List<EditableBone> resolved)
    {
        HashSet<string> ids = resolved.Concat(map.Keys.Select(source => authored[source])).Select(bone => bone.StableId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        HashSet<string> duplicateNames = authored.GroupBy(bone => bone.Name, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        HashSet<int> visiting = [];
        foreach (int joint in extraJoints)
        {
            Append(joint);
        }

        int Append(int source)
        {
            if (map.TryGetValue(source, out int existing))
            {
                return existing;
            }
            EditableBone bone = authored[source];
            if ((uint)bone.Parent >= authored.Count || bone.NativeIndex >= 0 || !visiting.Add(source))
            {
                throw new NotSupportedException($"Additional branch '{bone.Name}' must descend from a matched native field joint.");
            }
            if (bone.IsJoint && (bone.StableId is { } id ? string.IsNullOrWhiteSpace(id) || !ids.Add(id) : string.IsNullOrWhiteSpace(bone.Name) || duplicateNames.Contains(bone.Name)))
            {
                throw new NotSupportedException($"Additional field joint '{bone.Name}' needs a unique name or a unique memoria_joint ID.");
            }
            int parent = Append(bone.Parent);
            visiting.Remove(source);
            int index = resolved.Count;
            resolved.Add(bone with { Parent = parent });
            map.Add(source, index);
            return index;
        }
    }

    private static bool IsRestChannel(EditableAnimationChannel channel, EditableBone bone)
    {
        for (int i = 0; i < channel.Values.Length; i++)
        {
            Vector4 value = channel.Values[i];
            if (channel.Interpolation == "CUBICSPLINE" && i % 3 != 1)
            {
                if (value != Vector4.Zero)
                {
                    return false;
                }
                continue;
            }
            if (channel.Path == "rotation")
            {
                if (RotationDifference(bone.Rotation, new Quaternion(value.X, value.Y, value.Z, value.W)) > 0.00001f)
                {
                    return false;
                }
            }
            else if (Vector3.Distance(channel.Path == "translation" ? bone.Translation : bone.Scale, new Vector3(value.X, value.Y, value.Z)) > 0.001f)
            {
                return false;
            }
        }
        return true;
    }

    private static float RotationDifference(Quaternion a, Quaternion b)
    {
        return 1 - Math.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b)));
    }

    private static string JointName(EditableBone bone)
    {
        return bone.NativeIndex >= 0 ? $"FF8 joint {bone.NativeIndex} ({bone.Name})" : $"Joint '{bone.Name}'";
    }

    public static bool IsModelId(string id) => ModelImportTarget.IsModelId(id);
}
