using Memoria.FF8.Assets;

namespace Memoria.FF8.Mods;

public sealed record ModelModClipReplacement(string Bank, int Slot, EditableAnimation Animation)
{
    public IReadOnlyList<EditableBone>? AuthoredBones { get; init; }
}
public sealed record ModelModReplacement(string ModelId, EditableModel Model, bool ReplaceGeometry, IReadOnlyList<ModelModClipReplacement> Clips)
{
    public string? FieldRestRotation { get; init; }
    public ModelVisualMapping? VisualMapping { get; init; }
    public IReadOnlyList<int> PreserveNativeParts { get; init; } = [];

    public ModelImportTarget GeometryTarget(int? nativeCount = null)
    {
        if (VisualMapping is not null)
        {
            return new(4, ModelId.ToLowerInvariant(), "geometry") { VisualMapping = VisualMapping };
        }
        if (nativeCount is null && Model.NativeMetadata.ValueKind == System.Text.Json.JsonValueKind.Object && Model.NativeMetadata.TryGetProperty("Bones", out var bones) && bones.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            nativeCount = bones.GetArrayLength();
        }
        bool extended = ModelId.StartsWith("field/", StringComparison.OrdinalIgnoreCase) && (Model.ImportTarget?.Version == 3 || Model.Bones.Count(bone => bone.IsJoint) > nativeCount);
        return new ModelImportTarget(extended ? 3 : FieldRestRotation is null ? 1 : 2, ModelId.ToLowerInvariant(), "geometry") { FieldRestRotation = FieldRestRotation };
    }
}
public sealed record ModelModSpringReplacement(string ModelId, FieldSpringBoneAsset Asset);
public sealed record ModelModOutput(string RelativePath, byte[] Content);
public sealed record ModelModInstallPlan(IReadOnlyList<ModelModOutput> Files)
{
    public IReadOnlyList<string> GetConflicts(string allowedRoot, string destination) => ModelModInstaller.GetConflicts(allowedRoot, destination, this);
}

/// <summary>Plans independent geometry/clip outputs and installs only selected replacements.</summary>
public static class ModelModInstaller
{
    public static ModelModInstallPlan PlanSpringBones(string modelId, FieldSpringBoneAsset asset)
    {
        return Plan([], [new(modelId, asset)]);
    }

    public static ModelModInstallPlan Plan(IEnumerable<ModelModReplacement> replacements, IEnumerable<ModelModSpringReplacement>? springs = null)
    {
        List<ModelModOutput> outputs = [];
        HashSet<string> addresses = new(StringComparer.OrdinalIgnoreCase);
        foreach (ModelModReplacement replacement in replacements)
        {
            string id = replacement.ModelId.ToLowerInvariant();
            if (!ModelMods.IsModelId(id))
            {
                throw new InvalidDataException("The replacement has an unsupported logical model address.");
            }
            if (replacement.FieldRestRotation is not null && !replacement.ReplaceGeometry)
            {
                throw new InvalidDataException("A field rest rotation policy belongs to a geometry replacement.");
            }
            if (replacement.VisualMapping is { } mapping)
            {
                if (!replacement.ReplaceGeometry || replacement.FieldRestRotation is not null || replacement.PreserveNativeParts.Count != 0 || replacement.Model.Meshes.Count == 0)
                {
                    throw new InvalidDataException("A visual model binding requires complete geometry and its own rest pose.");
                }
                _ = mapping.Resolve(replacement.Model);
            }
            if (replacement.ReplaceGeometry)
            {
                if (replacement.Model.Kind == "stage" && replacement.VisualMapping is null)
                {
                    throw new NotSupportedException("Battle stage replacement requires an unsupported native stage geometry binding. Stage export remains available.");
                }
                System.Text.Json.Nodes.JsonObject metadata = replacement.Model.NativeMetadata.ValueKind == System.Text.Json.JsonValueKind.Object ? System.Text.Json.Nodes.JsonNode.Parse(replacement.Model.NativeMetadata.GetRawText())!.AsObject() : new();
                metadata["memoria_preserve_native_parts"] = System.Text.Json.JsonSerializer.SerializeToNode(replacement.PreserveNativeParts);
                ModelImportTarget target = replacement.GeometryTarget();
                target.Validate();
                Add($"models/{id}.geometry.glb", replacement.Model with { Animations = replacement.VisualMapping is null ? [] : replacement.Model.Animations, NativeMetadata = System.Text.Json.JsonSerializer.SerializeToElement(metadata), ImportTarget = target });
            }
            foreach (ModelModClipReplacement clip in replacement.Clips)
            {
                if (!ModelMods.IsBank(clip.Bank) || clip.Slot is < 0 or > 65535)
                {
                    throw new InvalidDataException("The replacement has an unsupported clip bank or slot.");
                }
                Add($"models/{id}.clips/{clip.Bank.ToLowerInvariant()}/{clip.Slot}.glb", replacement.Model with { Bones = clip.AuthoredBones ?? replacement.Model.Bones, Meshes = [], Textures = [], Animations = [clip.Animation], ImportTarget = new(1, id, "clip", clip.Bank.ToLowerInvariant(), clip.Slot) });
            }
        }
        foreach (ModelModSpringReplacement spring in springs ?? [])
        {
            string target = spring.ModelId.ToLowerInvariant();
            string path = $"models/{target}.springs.glb";
            if (!FieldSpringBoneMods.IsSpringDocumentPath(path))
            {
                throw new InvalidDataException("Spring bones require a supported field model target.");
            }
            if (spring.Asset.Destination is { } source && !target.Equals(source.ModelId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The spring component identifies {source.ModelId}, not {target}.");
            }
            if (!addresses.Add(path))
            {
                throw new InvalidDataException($"Multiple selected items replace the same target: {path}.");
            }
            outputs.Add(new(path, ModelExchange.ExportFieldSpringBoneAsset(spring.Asset)));
        }
        return new(Array.AsReadOnly(outputs.ToArray()));

        void Add(string path, EditableModel model)
        {
            if (!addresses.Add(path))
            {
                throw new InvalidDataException($"Multiple selected items replace the same target: {path}.");
            }
            model = model with { NativeMetadata = ModelExchange.RetainedNativeMetadata(model.NativeMetadata, model.Meshes.Count != 0), ExchangeManifest = null };
            byte[] bytes = ModelExchange.ExportGlb(model);
            EditableModel packed = ModelExchange.ImportGlb(bytes, allowBoneCountChange: true).Model;
            _ = packed.ImportTarget?.VisualMapping?.Resolve(packed);
            outputs.Add(new(path, bytes));
        }
    }

    public static IReadOnlyList<string> GetConflicts(string allowedRoot, string destination, ModelModInstallPlan plan)
    {
        string root = ValidateDestination(allowedRoot, destination);
        return Array.AsReadOnly(plan.Files.Select(file => OutputPath(root, file.RelativePath)).Where(File.Exists).ToArray());
    }

    public static void Install(string allowedRoot, string destination, ModelModInstallPlan plan)
    {
        if (plan.Files.Count == 0)
        {
            return;
        }
        string root = ValidateDestination(allowedRoot, destination);
        if (plan.Files.Select(file => file.RelativePath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != plan.Files.Count)
        {
            throw new InvalidDataException("An installation cannot write duplicate replacement paths.");
        }
        List<(string Target, byte[]? Original)> written = [];
        List<string> createdDirectories = [];
        string stage = Path.Combine(root, ".model-stage-" + Guid.NewGuid().ToString("N"));
        try
        {
            ValidateCandidatePackage(root, plan);
            CreateDirectories(stage, createdDirectories);
            for (int index = 0; index < plan.Files.Count; index++)
            {
                File.WriteAllBytes(Path.Combine(stage, index.ToString()), plan.Files[index].Content);
            }
            for (int index = 0; index < plan.Files.Count; index++)
            {
                string target = OutputPath(root, plan.Files[index].RelativePath);
                CreateDirectories(Path.GetDirectoryName(target)!, createdDirectories);
                ValidateDestination(allowedRoot, destination);
                RejectReparsePoints(target);
                byte[]? previous = File.Exists(target) ? File.ReadAllBytes(target) : null;
                File.Move(Path.Combine(stage, index.ToString()), target, true);
                written.Add((target, previous));
            }
        }
        catch
        {
            foreach ((string target, byte[]? previous) in written.AsEnumerable().Reverse())
            {
                RejectReparsePoints(target);
                if (previous is null)
                {
                    File.Delete(target);
                }
                else
                {
                    File.WriteAllBytes(target, previous);
                }
            }
            throw;
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                Directory.Delete(stage, true);
            }
            foreach (string directory in createdDirectories.AsEnumerable().Reverse())
            {
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                }
            }
        }
    }

    private static void ValidateCandidatePackage(string destination, ModelModInstallPlan plan)
    {
        const string packageId = "selected-package";
        Dictionary<string, ModFile> files = new(StringComparer.OrdinalIgnoreCase);
        foreach (ModelModOutput output in plan.Files)
        {
            _ = OutputPath(destination, output.RelativePath);
            files.Add(output.RelativePath, new(packageId, ModFormat.Memoria, output.RelativePath, 0, () => output.Content));
        }
        if (Directory.Exists(destination))
        {
            EnumerationOptions options = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (string path in Directory.EnumerateFiles(destination, "*", options))
            {
                string address = Path.GetRelativePath(destination, path).Replace(Path.DirectorySeparatorChar, '/');
                if (files.ContainsKey(address) || address.StartsWith("scene3d/", StringComparison.OrdinalIgnoreCase) || address.StartsWith("visuals/", StringComparison.OrdinalIgnoreCase) || !address.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) && !FieldSpringBoneMods.IsSpringDocumentPath(address))
                {
                    continue;
                }
                files.Add(address, new(packageId, ModFormat.Memoria, address, 0, () => File.ReadAllBytes(path)));
            }
        }
        ModCatalogSnapshot catalog = new(0, [], files.Values);
        if (!ModelMods.TryPrepare(catalog, out ModelMods models, out IReadOnlyList<ModDiagnostic> modelErrors))
        {
            throw new InvalidDataException(string.Join("\n", modelErrors.Where(error => error.Code == "Memoria.InvalidModel").Select(error => $"{error.RelativePath}: {error.Message}")));
        }
        if (!FieldSpringBoneMods.TryPrepare(catalog, out _, out IReadOnlyList<ModDiagnostic> springErrors, models.Variants))
        {
            throw new InvalidDataException(string.Join("\n", springErrors.Select(error => $"{error.RelativePath}: {error.Message}")));
        }
    }

    private static string ValidateDestination(string allowedRoot, string destination)
    {
        string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        RejectReparsePoints(target);
        return target;
    }

    private static string OutputPath(string root, string relative)
    {
        bool global = relative.StartsWith("models/", StringComparison.Ordinal) && relative.EndsWith(".glb", StringComparison.Ordinal);
        bool local = FieldActorVisualAsset.IsModelPath(relative) || relative.EndsWith(".springs.glb", StringComparison.OrdinalIgnoreCase) && FieldActorVisualAsset.IsModelPath(relative[..^".springs.glb".Length] + ".glb");
        if (!(global || local) || relative.Contains('\\') || relative.Split('/').Any(part => part is "" or "." or "..") || relative.Contains(':'))
        {
            throw new InvalidDataException("The install plan contains an invalid replacement path.");
        }
        string path = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        string prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("A replacement escapes the selected package.");
        }
        RejectReparsePoints(path);
        return path;
    }

    private static void RejectReparsePoints(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(current);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                continue;
            }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Mod installation cannot traverse a symbolic link or junction.");
            }
        }
    }

    private static void CreateDirectories(string path, List<string> created)
    {
        if (Directory.Exists(path))
        {
            return;
        }
        string? parent = Path.GetDirectoryName(path);
        if (parent is not null)
        {
            CreateDirectories(parent, created);
        }
        RejectReparsePoints(path);
        Directory.CreateDirectory(path);
        created.Add(path);
    }
}
