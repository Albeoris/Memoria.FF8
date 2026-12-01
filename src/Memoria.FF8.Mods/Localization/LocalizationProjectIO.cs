using System.Text;
using System.Buffers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.Mods.Localization;

/// <summary>Lossless project conversion. Outputs are new, disabled packages, published by directory rename.</summary>
public static partial class LocalizationProjectIO
{
    public const string ManifestRelativePath = "Localization/localization.manifest.json";
    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    internal const long MaximumFileBytes = 128 * 1024 * 1024;
    internal const long MaximumDocumentBytes = 1536L * 1024 * 1024;

    public static LocalizationProject Read(string packageDirectory, bool allowMissingPayloads = false, LocalizationProjectReadCache? cache = null)
    {
        return ReadPrepared(packageDirectory, allowMissingPayloads, cache, null);
    }

    internal static LocalizationProject ReadPrepared(string packageDirectory, bool allowMissingPayloads, LocalizationProjectReadCache? cache, LocalizationInputRevision? inputs)
    {
        using FileStream coordination = AcquireReadCoordination(packageDirectory);
        LocalizationAuthoringTransaction.Recover(System.IO.Path.GetFullPath(packageDirectory));
        return ReadForAuthoring(packageDirectory, allowMissingPayloads, cache, inputs);
    }

    private static FileStream AcquireReadCoordination(string packageDirectory)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return LocalizationAuthoringTransaction.Acquire(packageDirectory);
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(50);
            }
        }
    }

    internal static LocalizationProject ReadForAuthoring(string packageDirectory, bool allowMissingPayloads = false, LocalizationProjectReadCache? cache = null, LocalizationInputRevision? inputs = null)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return ReadOnce(packageDirectory, allowMissingPayloads, cache, inputs: inputs);
            }
            catch (IOException exception) when (attempt < 2 && exception is not (LocalizationInputChangedException or LocalizationFileAccessException or FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(50 * (attempt + 1));
            }
            catch (IOException exception) when (exception is not LocalizationFileAccessException && (exception.HResult & 0xffff) == 32 && exception.Data["LocalizationPath"] is string)
            {
                throw new LocalizationFileAccessException((string)exception.Data["LocalizationPath"]!, exception);
            }
        }
    }

    private static LocalizationProject ReadOnce(string packageDirectory, bool allowMissingPayloads, LocalizationProjectReadCache? cache, bool validateTargetText = true, Dictionary<string, byte[]>? originals = null, LocalizationInputRevision? inputs = null)
    {
        string root = System.IO.Path.GetFullPath(packageDirectory);
        Dictionary<string, (VerifiedFileRevision Stamp, bool VerifiedWithRevision)> stamps = new(ApplicationInstallation.ModPathComparer);
        byte[] ReadBytes(string path)
        {
            byte[] bytes = Snapshot(path, inputs, out VerifiedFileRevision stamp, out bool verifiedWithRevision);
            stamps.Add(path, (stamp, verifiedWithRevision));
            originals?.Add(System.IO.Path.GetRelativePath(root, path).Replace('\\', '/'), bytes);
            return bytes;
        }
        using JsonDocument document = ParseJson(ReadBytes(Resolve(root, ManifestRelativePath)));
        foreach (string member in new[] { "schemaVersion", "payloadKind", "projectId", "sourceLanguage", "targetLanguage", "fieldScriptBaseLanguage", "sourceColumn", "targetColumn", "referenceLanguages", "mappingVersion", "compatibleVariants", "format", "layout", "payloads" })
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty(member, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            {
                throw new InvalidDataException($"Localization manifest is missing required member {member}.");
            }
        }
        LocalizationManifest manifest = document.RootElement.Deserialize<LocalizationManifest>(JsonOptions) ?? throw new InvalidDataException("The localization manifest is empty.");
        ValidateManifest(manifest);
        LocalizationSourceRoles.Resolve(manifest);
        if (manifest.SchemaVersion >= 2 && manifest.ExtensionsPath is null && !manifest.PlayerExport)
        {
            throw new InvalidDataException("Reference-layout projects require their native binding metadata sidecar.");
        }
        if (manifest.Payloads.Count == 0 || (manifest.Layout == "single" && manifest.Payloads.Count != 1))
        {
            throw new InvalidDataException("The manifest must declare its localization payloads; single layout requires exactly one payload.");
        }
        List<LocalizationRecord> rows = [];
        List<LocalizationPayload> missingPayloads = [];
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        foreach (LocalizationPayload payload in DiscoverPayloads(root, manifest))
        {
            if (!paths.Add(payload.Path))
            {
                throw new InvalidDataException($"Duplicate payload path: {payload.Path}.");
            }
            string fullPath = Resolve(root, payload.Path);
            byte[] bytes;
            try
            {
                bytes = ReadBytes(fullPath);
            }
            catch (IOException exception) when (allowMissingPayloads && (exception is FileNotFoundException or DirectoryNotFoundException) && manifest.Payloads.Any(declared => declared.Path == payload.Path))
            {
                stamps.Remove(fullPath);
                missingPayloads.Add(payload);
                continue;
            }
            rows.AddRange(cache is null ? manifest.Format == "json" ? LocalizationProjectJson.Read(bytes, manifest, payload) : LocalizationProjectWorkbook.Read(bytes, manifest, payload) : cache.Read(bytes, manifest, payload));
        }
        if (manifest.ExtensionsPath is not null)
        {
            using JsonDocument extensions = ParseJson(ReadBytes(Resolve(root, manifest.ExtensionsPath)));
            Dictionary<string, LocalizationAuthoringExtension> data = extensions.RootElement.Deserialize<Dictionary<string, LocalizationAuthoringExtension>>(JsonOptions) ?? throw new InvalidDataException("Invalid localization extensions.");
            if (data.Values.Any(extension => extension is null || extension.Values is null || extension.References is null || extension.ReferencePresence is null || extension.PresentColumns is null))
            {
                throw new InvalidDataException("Localization authoring extensions cannot contain null records or collections.");
            }
            HashSet<string> used = new(StringComparer.Ordinal);
            for (int i = 0; i < rows.Count; i++)
            {
                LocalizationRecord row = rows[i];
                if (data.TryGetValue(Identity(row), out LocalizationAuthoringExtension? extension))
                {
                    used.Add(Identity(row));
                    Dictionary<string, JsonElement> unknown = new(extension.Values, StringComparer.Ordinal);
                    foreach ((string key, JsonElement value) in row.ExtensionData)
                    {
                        if (manifest.SchemaVersion >= 2 && key == "Field Name" && value.ValueKind == JsonValueKind.String && value.GetString() == "" && extension.Values.TryGetValue(key, out JsonElement previous) && previous.ValueKind == JsonValueKind.Null)
                        {
                            continue;
                        }
                        if (manifest.SchemaVersion >= 2 || value.ValueKind != JsonValueKind.String || value.GetString() != "" || (!extension.Values.ContainsKey(key) && extension.PresentColumns.Contains(key, StringComparer.Ordinal)))
                        {
                            unknown[key] = value;
                        }
                    }
                    rows[i] = row with
                    {
                        SourcePresent = manifest.SchemaVersion >= 2 ? extension.SourcePresent : !string.IsNullOrEmpty(row.Source) || extension.SourcePresent,
                        Source = manifest.SchemaVersion >= 2 ? extension.Source : string.IsNullOrEmpty(row.Source) ? extension.Source : row.Source,
                        References = manifest.ReferenceLanguages.Keys.ToDictionary(key => key, key => !string.IsNullOrEmpty(row.References.GetValueOrDefault(key)) ? row.References[key] : extension.References.GetValueOrDefault(key)),
                        ReferencePresence = manifest.ReferenceLanguages.Keys.ToDictionary(key => key, key => !string.IsNullOrEmpty(row.References.GetValueOrDefault(key)) || extension.ReferencePresence.GetValueOrDefault(key)),
                        ExtensionData = unknown
                    };
                }
                else if (manifest.SchemaVersion >= 2)
                {
                    throw new InvalidDataException("Missing native binding metadata for localization row: " + row.Key);
                }
            }
            bool RemovedPayloadIdentity(string identity)
            {
                string[] parts = identity.Split('/');
                if (parts.Length != 3 || !missingPayloads.Any(payload => manifest.Layout == "single" || payload.Category == parts[0] && payload.File == parts[1]))
                {
                    return false;
                }
                Validate(new LocalizationProject { Manifest = manifest with { Artwork = [], EditionBindingPaths = null }, Entries = [new LocalizationRecord { Category = parts[0], File = parts[1], Key = parts[2], SourcePresent = false }] });
                return true;
            }
            if (data.Keys.Any(key => !used.Contains(key) && !RemovedPayloadIdentity(key)))
            {
                throw new InvalidDataException("Extensions contain an unknown canonical record identity.");
            }
        }
        List<string> missingArtworkTargets = [];
        IReadOnlyList<LocalizationArtworkFile> artwork = ReadArtwork(root, manifest, ReadBytes, missingArtworkTargets);
        foreach (string missing in missingArtworkTargets)
        {
            stamps.Remove(missing);
        }
        Dictionary<string, IReadOnlyList<LocalizationEditionBinding>> editionBindings = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string profile, string path) in manifest.EditionBindingPaths ?? new Dictionary<string, string>())
        {
            using JsonDocument bindings = ParseJson(ReadBytes(Resolve(root, path)));
            editionBindings.Add(profile, bindings.RootElement.Deserialize<LocalizationEditionBinding[]>(JsonOptions) ?? throw new InvalidDataException($"{profile}: empty edition bindings."));
        }
        LocalizationProject result = new() { Manifest = manifest, Entries = rows, Artwork = artwork, EncodingFiles = ReadEncodingFiles(root, ReadBytes), EditionBindings = editionBindings };
        // Player targets are validated after binding to the active resource profile.
        ValidateCore(result, cache, validateTargetText && !manifest.PlayerExport);
        if (manifest.PlayerExport)
        {
            foreach (LocalizationRecord row in result.Entries)
            {
                ValidatePlayerRecord(row);
            }
        }
        foreach (var (path, version) in stamps)
        {
            if (!version.VerifiedWithRevision && LocalizationInputRevision.ReadFile(path) != version.Stamp)
            {
                throw new IOException("The localization project changed while reading its manifest and payloads; retry after saving completes.");
            }
        }
        foreach (LocalizationPayload missing in missingPayloads)
        {
            try
            {
                System.IO.File.GetAttributes(Resolve(root, missing.Path));
            }
            catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                continue;
            }
            throw new IOException("A removed localization payload reappeared during project reading; retry after saving completes.");
        }
        if (missingArtworkTargets.Any(File.Exists))
        {
            throw new IOException("An artwork Target appeared during project reading; retry the complete snapshot.");
        }
        HashSet<string> currentPaths = DiscoverPayloads(root, manifest).Select(payload => payload.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!currentPaths.SetEquals(paths))
        {
            throw new IOException("The localization project's split payload inventory changed during reading.");
        }
        return result;
    }

    public static void Convert(string input, string output, string format, string layout, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        WriteNew(Read(input), output, format, layout, cancellation);
    }

    public static void WriteNew(LocalizationProject project, string directory, string format, string layout, CancellationToken cancellation = default)
    {
        if (project.Manifest.PlayerExport)
        {
            throw new InvalidOperationException("Convert the original authoring project to preserve its runtime bindings.");
        }
        format = format.TrimStart('.').ToLowerInvariant();
        layout = layout.ToLowerInvariant();
        LocalizationManifest manifest = project.Manifest with { Format = format, Layout = layout, Payloads = [], ExtensionsPath = null };
        Validate(project with { Manifest = manifest });
        string destination = System.IO.Path.GetFullPath(directory);
        if (Directory.Exists(destination) || System.IO.File.Exists(destination))
        {
            throw new IOException("The destination already exists; choose a new package directory to preserve translator edits.");
        }
        string parent = System.IO.Path.GetDirectoryName(destination) ?? throw new IOException("A package parent directory is required.");
        Directory.CreateDirectory(parent);
        string staging = System.IO.Path.Combine(parent, ".localization-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging);
            List<LocalizationPayload> payloads = [];
            IEnumerable<IGrouping<string, LocalizationRecord>> groups = project.Entries.GroupBy(row => layout == "single" ? "" : row.Category + "/" + row.File, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal);
            if (project.Entries.Count == 0)
            {
                throw new InvalidDataException("A localization project must contain at least one record.");
            }
            foreach (IGrouping<string, LocalizationRecord> group in groups)
            {
                cancellation.ThrowIfCancellationRequested();
                LocalizationRecord[] rows = group.OrderBy(row => row.Category, StringComparer.Ordinal).ThenBy(row => row.File, StringComparer.Ordinal).ThenBy(row => row.Key, StringComparer.Ordinal).ToArray();
                string path = "Localization/" + (layout == "single" ? "localization" : group.Key) + "." + format;
                Dictionary<string, string> worksheets = new(StringComparer.Ordinal);
                HashSet<string> sheetNames = new(StringComparer.OrdinalIgnoreCase);
                foreach (string category in rows.Select(row => row.Category).Distinct(StringComparer.Ordinal))
                {
                    string sheetName = category;
                    if (sheetName.Length > 31 || sheetName.IndexOfAny(['[', ']', ':', '*', '?', '/', '\\']) >= 0 || sheetName.StartsWith('\'') || sheetName.EndsWith('\'') || !sheetNames.Add(sheetName))
                    {
                        string safeName = Regex.Replace(category, "[\\[\\]:*?/\\\\']", "_", RegexOptions.CultureInvariant);
                        sheetName = safeName[..Math.Min(safeName.Length, 20)] + "_" + System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(category)))[..8];
                        if (!sheetNames.Add(sheetName))
                        {
                            throw new InvalidDataException($"Ambiguous Excel worksheet name for category {category}.");
                        }
                    }
                    worksheets.Add(category, sheetName);
                }
                LocalizationPayload payload = new() { Path = path, Category = layout == "split" ? rows[0].Category : null, File = layout == "split" ? rows[0].File : null, Worksheets = worksheets };
                string fullPath = Resolve(staging, path);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath)!);
                if (format == "json")
                {
                    System.IO.File.WriteAllBytes(fullPath, LocalizationProjectJson.Write(rows, manifest));
                }
                else
                {
                    LocalizationProjectWorkbook.Write(fullPath, rows, manifest, payload);
                }
                payloads.Add(payload);
            }
            string? extensionsPath = null;
            if (format == "xlsx" || manifest.SchemaVersion >= 2)
            {
                extensionsPath = "Localization/localization.extensions.json";
                Dictionary<string, LocalizationAuthoringExtension> extensions = project.Entries.ToDictionary(Identity, row => new LocalizationAuthoringExtension
                {
                    SourcePresent = row.SourcePresent || !string.IsNullOrEmpty(row.Source),
                    Source = manifest.SchemaVersion >= 2 || string.IsNullOrEmpty(row.Source) ? row.Source : null,
                    References = row.References.Where(pair => string.IsNullOrEmpty(pair.Value)).ToDictionary(pair => pair.Key, pair => pair.Value),
                    ReferencePresence = manifest.ReferenceLanguages.Keys.ToDictionary(key => key, key => row.ReferencePresence.TryGetValue(key, out bool present) ? present : row.References.ContainsKey(key)),
                    Values = row.ExtensionData.Where(pair => (manifest.SchemaVersion >= 2 || pair.Value.ValueKind != JsonValueKind.String) && (format != "json" || pair.Key != LocalizationNativeEdition.TargetsMember)).ToDictionary(pair => pair.Key, pair => pair.Value),
                    PresentColumns = row.ExtensionData.Keys.ToArray()
                });
                System.IO.File.WriteAllBytes(Resolve(staging, extensionsPath), JsonBytes(extensions));
            }
            WriteArtwork(project, staging, cancellation);
            foreach ((string profile, string path) in manifest.EditionBindingPaths ?? new Dictionary<string, string>())
            {
                string bindingPath = Resolve(staging, path);
                Directory.CreateDirectory(Path.GetDirectoryName(bindingPath)!);
                using FileStream output = new(bindingPath, FileMode.CreateNew);
                JsonSerializer.Serialize(output, project.EditionBindings[profile], JsonOptions);
            }
            foreach (LocalizationDependencyFile dependency in project.EncodingFiles)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!dependency.Path.StartsWith("Encoding/", StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Encoding dependencies must remain inside their declared Encoding profile directories.");
                }
                string dependencyPath = Resolve(staging, dependency.Path);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dependencyPath)!);
                System.IO.File.WriteAllBytes(dependencyPath, dependency.Content);
            }
            manifest = manifest with { Payloads = payloads, ExtensionsPath = extensionsPath };
            System.IO.File.WriteAllBytes(Resolve(staging, ManifestRelativePath), JsonBytes(manifest));
            Read(staging);
            cancellation.ThrowIfCancellationRequested();
            string packageName = manifest.ExtensionData.TryGetValue("packageName", out JsonElement name) && name.ValueKind == JsonValueKind.String ? name.GetString()! : "Localization project";
            if (string.IsNullOrWhiteSpace(packageName) || packageName.Any(character => char.IsControl(character) || character is '[' or ']'))
            {
                throw new InvalidDataException("The package name must be nonempty and contain no control characters or INI section delimiters.");
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(staging, "mod.ini"), "[Mod]\nname=" + packageName + "\nenabled=0\n", new UTF8Encoding(false));
            Directory.Move(staging, destination);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, true);
            }
        }
    }

    public static void Validate(LocalizationProject project, LocalizationProjectReadCache? cache = null) => ValidateCore(project, cache, true);

    private static void ValidateCore(LocalizationProject project, LocalizationProjectReadCache? cache, bool validateTargetText)
    {
        ValidateManifest(project.Manifest);
        LocalizationEditionProjection.ValidateBindings(project);
        ValidateArtworkFiles(project, cache);
        HashSet<string> keys = new(StringComparer.Ordinal);
        Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
        foreach (LocalizationRecord row in project.Entries)
        {
            if (validateTargetText)
            {
                LocalizationTextValidation.Validate(row);
            }
            LocalizationNativeEdition.ValidateTargets(row, project.Manifest);
            SafeStem(row.Category);
            SafeStem(row.File);
            if (files.TryGetValue(row.File, out string? owner) && owner != row.Category + "/" + row.File)
            {
                throw new InvalidDataException($"Contradictory or case-colliding file ownership: {row.File}.");
            }
            files[row.File] = row.Category + "/" + row.File;
            string language = FieldLanguage(row.Key);
            string prefix = "$" + language + "_" + row.File + "_";
            string suffix = row.Key.StartsWith(prefix, StringComparison.Ordinal) ? row.Key[prefix.Length..] : "";
            string keyPattern = row.Category switch
            {
                "Fields" => @"\A[0-9]{4,}(_ctx_[a-fA-F0-9]{8,64})?\z",
                "System" when row.File == SystemTextCatalog.File => @"\A[A-Za-z0-9_.-]+\z",
                _ => @"\A[0-9]{4,}\z"
            };
            if (!Regex.IsMatch(suffix, keyPattern, RegexOptions.CultureInvariant) || !Regex.IsMatch(language, @"\A[a-z][a-z0-9-]*\z", RegexOptions.CultureInvariant))
            {
                throw new InvalidDataException($"Malformed canonical key {row.Key} for {row.File}.");
            }
            if (!keys.Add(row.Key))
            {
                throw new InvalidDataException($"Duplicate canonical key: {row.Key}.");
            }
            if (project.Manifest.SchemaVersion >= 2 && !language.Equals(project.Manifest.FieldScriptBaseLanguage.Equals("ja", StringComparison.OrdinalIgnoreCase) ? "jp" : project.Manifest.FieldScriptBaseLanguage, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("A localization row must belong to the selected base language: " + row.Key);
            }
            string[] roles = ["File", "Key", project.Manifest.SourceColumn, project.Manifest.TargetColumn, .. project.Manifest.ReferenceLanguages.Keys, .. (project.Manifest.SchemaVersion >= 2 ? project.Manifest.ReferenceLanguages.Keys.Select(label => "ReferenceKey " + label["Reference ".Length..]) : [])];
            if (row.ExtensionData.Keys.Any(key => roles.Contains(key, StringComparer.Ordinal)))
            {
                throw new InvalidDataException($"Extension property conflicts with a role column: {row.Key}.");
            }
            if (row.References.Keys.Any(key => !project.Manifest.ReferenceLanguages.ContainsKey(key)))
            {
                throw new InvalidDataException($"Undeclared reference role: {row.Key}.");
            }
            if (row.ReferenceKeys is null || row.ReferenceKeys.Any(pair => !project.Manifest.ReferenceLanguages.ContainsKey(pair.Key) || pair.Value is null || pair.Value.Any(key => string.IsNullOrWhiteSpace(key) || !key.StartsWith('$') || key.Any(char.IsWhiteSpace) || key.Any(char.IsControl)) || pair.Value.Distinct(StringComparer.Ordinal).Count() != pair.Value.Count))
            {
                throw new InvalidDataException("Invalid reference key identities: " + row.Key);
            }
        }
    }

    private static string FieldLanguage(string key)
    {
        int end = key.IndexOf('_');
        return end > 1 ? key[1..end] : "";
    }

    private static void ValidateManifest(LocalizationManifest manifest)
    {
        ValidateArtworkManifest(manifest);
        if (manifest.ReferenceLanguages is null || manifest.CompatibleVariants is null || manifest.Payloads is null || manifest.ExtensionData is null || manifest.Payloads.Any(payload => payload is null || payload.Worksheets is null))
        {
            throw new InvalidDataException("Localization manifest collections and payload declarations cannot be null.");
        }
        if (manifest.SchemaVersion is not (1 or 2 or 3) || manifest.PayloadKind != "localization")
        {
            throw new InvalidDataException("Unsupported localization manifest schema or payload kind.");
        }
        if (manifest.SourceEdition is string edition && (edition is not ("Classic" or "Remastered") || manifest.FieldScriptBaseLanguage != "en" || manifest.EditionBindingPaths is not null || !manifest.CompatibleVariants.Contains(edition + ":en", StringComparer.Ordinal)))
        {
            throw new InvalidDataException("A shared localization requires its original English edition and native resource compatibility.");
        }
        foreach (string value in new[] { manifest.ProjectId, manifest.SourceLanguage, manifest.TargetLanguage, manifest.FieldScriptBaseLanguage, manifest.MappingVersion }.Concat(manifest.ReferenceLanguages.Values))
        {
            if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
            {
                throw new InvalidDataException("Project, mapping and language identifiers must be nonempty and contain no control characters.");
            }
        }
        string[] labels = ["File", "Key", manifest.SourceColumn, manifest.TargetColumn, .. manifest.ReferenceLanguages.Keys];
        if (labels.Any(string.IsNullOrWhiteSpace) || labels.Distinct(StringComparer.Ordinal).Count() != labels.Length)
        {
            throw new InvalidDataException("Ambiguous localization role columns.");
        }
        if (manifest.PlayerExport && (manifest.SchemaVersion < 2 || manifest.SourceEdition is null || manifest.BaseProjectId is not null || manifest.ExtensionsPath is not null || manifest.Artwork.Count != 0 || manifest.Format != "json"))
        {
            throw new InvalidDataException("Player localization requires a standalone JSON project without artwork or authoring metadata.");
        }
        if (manifest.SchemaVersion == 3 && (!manifest.PlayerExport || manifest.Layout != "split" || manifest.ReferenceLanguages.Count != 0))
        {
            throw new InvalidDataException("Compact localization requires a split player export without reference columns.");
        }
        if (manifest.Format is not ("json" or "xlsx") || manifest.Layout is not ("single" or "split"))
        {
            throw new InvalidDataException("Localization format must be json/xlsx and layout single/split.");
        }
        if (manifest.SchemaVersion >= 2 && manifest.ReferenceLanguages.Keys.Any(label => !label.StartsWith("Reference [", StringComparison.Ordinal) || !label.EndsWith(']')))
        {
            throw new InvalidDataException("Reference columns must use Reference [dataset] labels.");
        }
    }

    internal static IEnumerable<LocalizationPayload> DiscoverPayloads(string root, LocalizationManifest manifest)
    {
        foreach (LocalizationPayload payload in manifest.Payloads)
        {
            if (!payload.Path.StartsWith("Localization/", StringComparison.Ordinal) || !payload.Path.EndsWith("." + manifest.Format, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Localization payload paths must stay inside the Localization content root and match the declared format.");
            }
            if (manifest.Layout == "split" && (payload.Category is null || payload.File is null))
            {
                throw new InvalidDataException("Split payload ownership must be declared.");
            }
            if (manifest.SchemaVersion == 3)
            {
                SafeStem(payload.Category!);
                SafeStem(payload.File!);
            }
            if (manifest.Layout == "split" && payload.Path != "Localization/" + payload.Category + "/" + payload.File + "." + manifest.Format)
            {
                throw new InvalidDataException("Split payload paths must use the declared category/file identity.");
            }
            yield return payload;
        }
        if (manifest.Layout != "split" || manifest.SchemaVersion == 3)
        {
            yield break;
        }
        HashSet<string> declared = manifest.Payloads.Select(payload => payload.Path.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (manifest.EditionBindingPaths is { } bindings)
        {
            declared.UnionWith(bindings.Values);
        }
        string content = Resolve(root, "Localization");
        foreach (string path in Directory.EnumerateFiles(content, "*." + manifest.Format, SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = System.IO.Path.GetRelativePath(root, path).Replace('\\', '/');
            string[] parts = relative.Split('/');
            if (declared.Contains(relative) || parts.Length != 3 || parts.Any(part => part.StartsWith('.') || part.StartsWith('~')))
            {
                continue;
            }
            yield return new LocalizationPayload { Path = relative, Category = parts[1], File = System.IO.Path.GetFileNameWithoutExtension(parts[2]), Worksheets = new Dictionary<string, string> { [parts[1]] = parts[1] } };
        }
    }

    internal static string Identity(LocalizationRecord row) => row.Category + "/" + row.File + "/" + row.Key;

    internal static string Resolve(string root, string path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\\') || path.Contains(':') || path.Split('/').Any(part => part is "" or "." or "..") || System.IO.Path.IsPathRooted(path))
        {
            throw new InvalidDataException($"Unsafe localization payload path: {path}.");
        }
        string current = root;
        foreach (string segment in path.Split('/'))
        {
            SafeStem(segment);
            current = System.IO.Path.Combine(current, segment);
            if ((Directory.Exists(current) || System.IO.File.Exists(current)) && (System.IO.File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Localization payload paths cannot follow symbolic links or junctions.");
            }
        }
        return current;
    }

    internal static void SafeStem(string value)
    {
        if (string.IsNullOrEmpty(value) || value is "." or ".." || value.EndsWith('.') || value.EndsWith(' ') || value.Any(character => char.IsControl(character) || "<>:\"/\\|?*".Contains(character)) || Regex.IsMatch(value, "^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])($|\\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            throw new InvalidDataException($"Unsafe localization filename: {value}.");
        }
    }

    internal static byte[] Snapshot(string path) => Snapshot(path, null, out _, out _);

    private static byte[] Snapshot(string path, LocalizationInputRevision? inputs, out VerifiedFileRevision version, out bool verifiedWithRevision)
    {
        string extension = Path.GetExtension(path);
        long maximumBytes = extension.Equals(".json", StringComparison.OrdinalIgnoreCase) || extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) ? MaximumDocumentBytes : MaximumFileBytes;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using FileStream stream = OpenSnapshot(path, out bool permitsWrites);
                long length = stream.Length;
                VerifiedFileRevision? metadata = VerifiedFileRevision.CaptureMetadata(stream);
                long modified = metadata?.ModifiedTicks ?? File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks;
                if (length > maximumBytes)
                {
                    throw new InvalidDataException($"Localization payload exceeds the {maximumBytes} byte limit.");
                }
                using MemoryStream copy = new(checked((int)length));
                byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
                try
                {
                    int count;
                    while ((count = stream.Read(buffer)) != 0)
                    {
                        if (count > maximumBytes - copy.Length)
                        {
                            throw new InvalidDataException($"Localization snapshot exceeds the {maximumBytes} byte limit.");
                        }
                        long required = copy.Length + count;
                        if (required > copy.Capacity)
                        {
                            long capacity = Math.Max(required, Math.Min(maximumBytes, Math.Max(64 * 1024L, (long)copy.Capacity * 2)));
                            copy.Capacity = checked((int)capacity);
                        }
                        copy.Write(buffer, 0, count);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
                byte[] bytes = copy.Length == copy.Capacity ? copy.GetBuffer() : copy.ToArray();
                VerifiedFileRevision? after = VerifiedFileRevision.CaptureMetadata(stream);
                if (after != metadata || (after?.ModifiedTicks ?? File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks) != modified || stream.Length != length || bytes.LongLength != length)
                {
                    throw new IOException("Localization file changed during snapshot capture.");
                }
                VerifiedFileRevision? capturedContent = metadata is null || permitsWrites ? VerifiedFileRevision.FromCopiedContent(bytes, modified) : null;
                if (permitsWrites && capturedContent != VerifiedFileRevision.CaptureContent(stream))
                {
                    throw new IOException("Localization file changed while copying its snapshot.");
                }
                version = metadata ?? capturedContent!;
                verifiedWithRevision = inputs?.VerifyRead(path, version) == true;
                if (!verifiedWithRevision && LocalizationInputRevision.ReadFile(path) != version)
                {
                    throw new IOException("Localization file was replaced during snapshot capture.");
                }
                return bytes;
            }
            catch (IOException exception) when (attempt < 2 && exception is not LocalizationInputChangedException)
            {
                Thread.Sleep(50 * (attempt + 1));
            }
            catch (IOException exception) when ((exception.HResult & 0xffff) == 32)
            {
                throw new LocalizationFileAccessException(path, exception);
            }
            catch (IOException exception)
            {
                exception.Data["LocalizationPath"] = path;
                throw;
            }
        }
    }

    private static FileStream OpenSnapshot(string path, out bool permitsWrites)
    {
        try
        {
            permitsWrites = false;
            return new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
        }
        catch (IOException exception) when (OperatingSystem.IsWindows() && (exception.HResult & 0xFFFF) == 32)
        {
            // Some editors keep a writable, shareable handle open between saves.
            permitsWrites = true;
            return new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
        }
    }

    internal static JsonDocument ParseJson(byte[] bytes)
    {
        JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64 });
        try
        {
            CheckDuplicates(document.RootElement);
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    private static void CheckDuplicates(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> keys = new(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!keys.Add(property.Name))
                {
                    throw new InvalidDataException($"Duplicate JSON property: {property.Name}.");
                }
                CheckDuplicates(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement value in element.EnumerateArray())
            {
                CheckDuplicates(value);
            }
        }
    }

    private static readonly JsonSerializerOptions PlayerJsonOptions = new(JsonOptions) { NewLine = "\n" };

    internal static byte[] JsonBytes<T>(T value, bool playerExport = false)
    {
        string json = JsonSerializer.Serialize(value, playerExport ? PlayerJsonOptions : JsonOptions);
        StringBuilder output = new(json.Length);
        for (int i = 0; i < json.Length; i++)
        {
            if (json[i] == '\\' && i + 1 < json.Length)
            {
                if (json[i + 1] == 'u' && i + 5 < json.Length && ushort.TryParse(json.AsSpan(i + 2, 4), System.Globalization.NumberStyles.HexNumber, null, out ushort code) && code >= 32 && code != '"' && code != '\\')
                {
                    output.Append((char)code);
                    i += 5;
                }
                else
                {
                    output.Append(json[i]).Append(json[++i]);
                }
            }
            else
            {
                output.Append(json[i]);
            }
        }
        return new UTF8Encoding(false, true).GetBytes(output.ToString());
    }
}

internal sealed record LocalizationAuthoringExtension
{
    public bool SourcePresent { get; init; }
    public string? Source { get; init; }
    public IReadOnlyDictionary<string, string?> References { get; init; } = new Dictionary<string, string?>();
    public IReadOnlyDictionary<string, bool> ReferencePresence { get; init; } = new Dictionary<string, bool>();
    public IReadOnlyDictionary<string, JsonElement> Values { get; init; } = new Dictionary<string, JsonElement>();
    public IReadOnlyList<string> PresentColumns { get; init; } = [];
}
