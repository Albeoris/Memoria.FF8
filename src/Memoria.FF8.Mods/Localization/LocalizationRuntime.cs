using System.Diagnostics;
using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.Mods.Localization;

public sealed record LocalizationLayer(string PackageId, string Name, LocalizationProject Project)
{
    public bool EditionProjected { get; init; }
}
public sealed record LocalizationPreparation(LocalizationCatalog Catalog, IReadOnlyList<LocalizationLayer> Layers, IReadOnlyList<string> RequestedOrder, bool RequiresSelection, double PreparationMilliseconds)
{
    public LocalizationInputRevision? InputRevision { get; init; }
    public IReadOnlyList<string> DormantFieldKeys { get; init; } = [];
    public int ChangedKeys { get; init; }
}

public sealed class LocalizationPackageException(string packageId, Exception inner) : IOException(inner.Message, inner)
{
    public string PackageId { get; } = packageId;
}

public static class LocalizationRuntime
{
    /// <summary>Validates an authoring destination and its declared base chain, then exposes only the selected contribution as a temporary overlay.</summary>
    public static LocalizationPreparation PrepareAuthoringProject(ModCatalogSnapshot catalog, string selectedPackageId, ResourceSourceDescriptor source, CancellationToken cancellation = default, bool watchForPublication = false, bool readOnly = false, Func<LocalizationSourceCatalog>? nativeCatalog = null, Func<LocalizationSourceCatalog>? keyCatalog = null)
    {
        ModPackage selected = catalog.Packages.Single(package => package.Id.Equals(selectedPackageId, StringComparison.OrdinalIgnoreCase) && package.HasLocalization);
        // The editing store saves to the installed package before runtime publication prepares a new backing.
        if (!readOnly)
        {
            selected = selected with { BackingPath = null };
        }
        ModPackage[] packages = catalog.Packages.Where(package => package.HasLocalization).Select(package => package.Id == selected.Id ? selected : package).ToArray();
        Dictionary<string, LocalizationManifest> manifests = new(StringComparer.OrdinalIgnoreCase);
        foreach (ModPackage package in packages)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                byte[] bytes = File.ReadAllBytes(LocalizationProjectIO.Resolve(package.ResourceRoot, LocalizationProjectIO.ManifestRelativePath));
                LocalizationManifest manifest = JsonSerializer.Deserialize<LocalizationManifest>(bytes, LocalizationProjectIO.JsonOptions) ?? throw new InvalidDataException("Empty localization manifest.");
                manifests[package.Id] = manifest;
            }
            catch (Exception exception) when (package.Id != selected.Id && exception is IOException or UnauthorizedAccessException or JsonException)
            {
                // An unrelated invalid project cannot supply a base; selected dependencies still fail explicitly below.
            }
        }
        List<ModPackage> chain = [];
        HashSet<string> visiting = new(StringComparer.Ordinal);
        void Add(ModPackage package)
        {
            if (!manifests.TryGetValue(package.Id, out LocalizationManifest? manifest))
            {
                throw new InvalidDataException("The selected localization dependency could not be read: " + package.Name);
            }
            if (!visiting.Add(manifest.ProjectId))
            {
                throw new InvalidDataException("Localization base relationships contain a cycle.");
            }
            if (manifest.BaseProjectId is string baseId)
            {
                string[] parents = manifests.Where(pair => pair.Value.ProjectId == baseId).Select(pair => pair.Key).ToArray();
                if (parents.Length != 1)
                {
                    throw new InvalidDataException("The selected localization requires one unambiguous base project: " + baseId);
                }
                Add(packages.Single(candidate => candidate.Id.Equals(parents[0], StringComparison.OrdinalIgnoreCase)));
            }
            chain.Add(package with { Status = ModEffectiveStatus.Active });
            visiting.Remove(manifest.ProjectId);
        }
        Add(selected);
        LocalizationPreparation prepared = Prepare(new ModCatalogSnapshot(catalog.Generation, chain, [], catalog.Diagnostics), chain.Select(package => package.Id).ToArray(), source, cancellation, allowMissingPayloads: false, watchForPublication, readCache: null, readOnly, nativeCatalog, keyCatalog);
        try
        {
            Dictionary<string, LocalizationValue> values = prepared.Catalog.Values.Where(pair => pair.Value.PackageId.Equals(selected.Id, StringComparison.OrdinalIgnoreCase)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var artwork = prepared.Catalog.Artwork.Where(pair => pair.Value.PackageId.Equals(selected.Id, StringComparison.OrdinalIgnoreCase));
            HashSet<string> selectedKeys = prepared.Layers.Single(layer => layer.PackageId.Equals(selected.Id, StringComparison.OrdinalIgnoreCase)).Project.Entries.Where(row => !string.IsNullOrEmpty(row.Target)).Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
            return prepared with { Catalog = new LocalizationCatalog(values, [values], artwork), RequiresSelection = false, DormantFieldKeys = prepared.DormantFieldKeys.Where(selectedKeys.Contains).ToArray() };
        }
        catch
        {
            prepared.InputRevision?.Dispose();
            throw;
        }
    }

    /// <summary>Reads a complete candidate off the publication thread. The displayed order is low to high.</summary>
    public static LocalizationPreparation Prepare(ModCatalogSnapshot candidate, IReadOnlyList<string>? acceptedOrder, ResourceSourceDescriptor source, CancellationToken cancellation = default, bool allowMissingPayloads = false, bool watchForPublication = false, LocalizationProjectReadCache? readCache = null, Func<LocalizationSourceCatalog>? nativeCatalog = null, bool identifyPackageFailures = false, Func<LocalizationSourceCatalog>? keyCatalog = null)
    {
        return Prepare(candidate, acceptedOrder, source, cancellation, allowMissingPayloads, watchForPublication, readCache, readOnly: false, nativeCatalog, keyCatalog, identifyPackageFailures);
    }

    /// <summary>Reads a watched candidate whose inputs must be validated after resource binding and before publication.</summary>
    public static LocalizationPreparation PrepareForBinding(ModCatalogSnapshot candidate, IReadOnlyList<string>? acceptedOrder, ResourceSourceDescriptor source, CancellationToken cancellation, bool allowMissingPayloads, LocalizationProjectReadCache? readCache, Func<LocalizationSourceCatalog>? nativeCatalog = null, bool identifyPackageFailures = false, Func<LocalizationSourceCatalog>? keyCatalog = null)
    {
        return Prepare(candidate, acceptedOrder, source, cancellation, allowMissingPayloads, watchForPublication: true, readCache, readOnly: false, nativeCatalog, keyCatalog, identifyPackageFailures, verifyAfterBinding: true);
    }

    /// <summary>Reads an installed stack for presentation previews without package recovery or migration writes.</summary>
    public static LocalizationPreparation PrepareReadOnly(ModCatalogSnapshot candidate, IReadOnlyList<string>? acceptedOrder, ResourceSourceDescriptor source, Func<LocalizationSourceCatalog>? nativeCatalog = null, Func<LocalizationSourceCatalog>? keyCatalog = null)
    {
        return Prepare(candidate, acceptedOrder, source, CancellationToken.None, allowMissingPayloads: false, watchForPublication: false, readCache: null, readOnly: true, nativeCatalog, keyCatalog);
    }

    private static LocalizationPreparation Prepare(ModCatalogSnapshot candidate, IReadOnlyList<string>? acceptedOrder, ResourceSourceDescriptor source, CancellationToken cancellation, bool allowMissingPayloads, bool watchForPublication, LocalizationProjectReadCache? readCache, bool readOnly, Func<LocalizationSourceCatalog>? nativeCatalog, Func<LocalizationSourceCatalog>? keyCatalog, bool identifyPackageFailures = false, bool verifyAfterBinding = false)
    {
        LocalizationInputRevision inputs = LocalizationInputRevision.Capture(candidate.Packages.Where(package => package.Status == ModEffectiveStatus.Active && package.HasLocalization).Select(package => package.ResourceRoot), watchForPublication);
        try
        {
            var verified = Index(nativeCatalog);
            var byKey = keyCatalog is null ? verified : Index(keyCatalog);
            if (verifyAfterBinding)
            {
                inputs.RequirePreparedProjectVerification();
            }
            return PrepareCore(candidate, acceptedOrder, source, cancellation, allowMissingPayloads, inputs, readCache, readOnly, verified, byKey, identifyPackageFailures, verifyAfterBinding);
        }
        catch
        {
            inputs.Dispose();
            throw;
        }
    }

    private static Lazy<IReadOnlyDictionary<string, LocalizationSourceEntry>>? Index(Func<LocalizationSourceCatalog>? readCatalog)
    {
        return readCatalog is null ? null : new(() => readCatalog().Entries.ToDictionary(row => row.Key, StringComparer.Ordinal));
    }

    private static LocalizationPreparation PrepareCore(ModCatalogSnapshot candidate, IReadOnlyList<string>? acceptedOrder, ResourceSourceDescriptor source, CancellationToken cancellation, bool allowMissingPayloads, LocalizationInputRevision inputs, LocalizationProjectReadCache? readCache, bool readOnly, Lazy<IReadOnlyDictionary<string, LocalizationSourceEntry>>? nativeEntries, Lazy<IReadOnlyDictionary<string, LocalizationSourceEntry>>? keyEntries, bool identifyPackageFailures, bool verifyAfterBinding)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        List<LocalizationLayer> layers = [];
        foreach (ModPackage package in candidate.Packages.Where(package => package.Status == ModEffectiveStatus.Active && package.HasLocalization))
        {
            cancellation.ThrowIfCancellationRequested();
            LocalizationProject project;
            try
            {
                LocalizationInputRevision? projectInputs = verifyAfterBinding ? inputs : null;
                project = readOnly ? LocalizationProjectIO.ReadForAuthoring(package.ResourceRoot, allowMissingPayloads, readCache) : LocalizationProjectIO.ReadPrepared(package.ResourceRoot, allowMissingPayloads, readCache, projectInputs);
            }
            catch (Exception exception) when (identifyPackageFailures && exception is InvalidDataException or JsonException or FormatException)
            {
                throw new LocalizationPackageException(package.Id, exception);
            }
            if (project.Manifest.MappingVersion != FieldCorrespondenceCatalog.Version)
            {
                throw new InvalidDataException($"{package.Name}: localization mapping version is not supported.");
            }
            string variant = source.Edition + ":" + source.Language;
            string activeBase = source.Language.Equals("ja", StringComparison.OrdinalIgnoreCase) ? "jp" : source.Language;
            string declaredBase = project.Manifest.FieldScriptBaseLanguage.Equals("ja", StringComparison.OrdinalIgnoreCase) ? "jp" : project.Manifest.FieldScriptBaseLanguage;
            if (project.Manifest.SchemaVersion >= 2 && !declaredBase.Equals(activeBase, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{package.Name}: localization base {declaredBase} does not match active resource language {activeBase}.");
            }
            if (project.Manifest.CompatibleVariants.Count != 0 && !project.Manifest.CompatibleVariants.Contains(variant, StringComparer.OrdinalIgnoreCase) && !project.Manifest.CompatibleVariants.Contains(source.Language == "ja" ? "jp" : source.Language, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{package.Name}: resource variant {variant} is not declared compatible.");
            }
            bool projected = project.EditionBindings.ContainsKey(variant) || LocalizationNativeEdition.RequiresProjection(project, source);
            LocalizationProject active = project.Manifest.SourceEdition is null ? LocalizationEditionProjection.Activate(project, variant) : LocalizationNativeEdition.Activate(project, source, nativeEntries, keyEntries, cancellation);
            layers.Add(new(package.Id, package.Name, active) { EditionProjected = projected });
        }
        if (layers.Select(layer => layer.Project.Manifest.ProjectId).Distinct(StringComparer.Ordinal).Count() != layers.Count)
        {
            throw new InvalidDataException("Two active localization packages have the same project identity.");
        }
        string[] requested = DefaultOrder(layers);
        bool selection = acceptedOrder is null ? layers.Count > 1 : requested.Any(id => !acceptedOrder.Contains(id, StringComparer.OrdinalIgnoreCase));
        string[] order = acceptedOrder is null ? requested : acceptedOrder.Where(id => requested.Contains(id, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (layers.Count == 1 && order.Length == 0 && acceptedOrder is null)
        {
            order = requested;
        }
        List<string> dormant = [];
        Dictionary<TextureKey, LocalizationArtworkValue> artwork = [];
        Dictionary<string, LocalizationValue> values = new(StringComparer.Ordinal);
        List<IReadOnlyDictionary<string, LocalizationValue>> priorityLayers = [];
        foreach (string packageId in order)
        {
            LocalizationLayer layer = layers.Single(layer => layer.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase));
            foreach (LocalizationArtworkFile file in layer.Project.Artwork.Where(file => file.TargetPng is not null))
            {
                var image = readCache?.ReadArtworkImage(file.TargetPng!, file.Declaration.TargetImage!) ?? DecodeArtworkTarget(file);
                artwork[file.Declaration.Key] = new(file.Declaration.Key, file.Declaration.Width, file.Declaration.Height, image.Width, image.Height, image.Pixels, file.Declaration.SourceSha256, layer.PackageId, layer.Project.Manifest.ProjectId);
            }
            Dictionary<string, LocalizationValue> contribution = new(StringComparer.Ordinal);
            foreach (LocalizationRecord row in layer.Project.Entries)
            {
                cancellation.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(row.Target))
                {
                    continue;
                }
                bool keyBinding = LocalizationNativeEdition.UsesKeyBinding(layer.Project.Manifest, row);
                ValidateTarget(row, layer.EditionProjected || keyBinding);
                LocalizationValue value = new(row.Target, layer.PackageId, layer.Project.Manifest.ProjectId) { Category = row.Category, File = row.File, Field = row.Category == "Fields" ? LocalizationFieldPreparation.Prepare(row, verifyScript: !keyBinding) : null };
                if (row.Category == "Fields" && value.Field is null)
                {
                    dormant.Add(row.Key);
                }
                values[row.Key] = value;
                contribution.Add(row.Key, value);
            }
            Dictionary<string, LocalizationRecord> records = layer.Project.Entries.ToDictionary(row => row.Key, StringComparer.Ordinal);
            string activeLanguage = source.Language == "ja" ? "jp" : source.Language;
            foreach (LocalizationRecord row in layer.Project.Entries.Where(row => row.Category == "Fields" && !string.IsNullOrEmpty(row.Target) && !row.Key.Contains("_ctx_", StringComparison.Ordinal) && !row.Key.StartsWith("$" + activeLanguage + "_", StringComparison.Ordinal)))
            {
                string ownLanguage = row.Key[1..row.Key.IndexOf('_')];
                IReadOnlyList<string> nativeKeys = FieldCorrespondenceCatalog.GetEquivalents(row.Key, activeLanguage);
                if (nativeKeys.Count != 1 || FieldCorrespondenceCatalog.GetEquivalents(row.Key, ownLanguage).Count != 1 || !records.TryGetValue(nativeKeys[0], out LocalizationRecord? nativeRow) || !string.IsNullOrEmpty(nativeRow.Target))
                {
                    continue;
                }
                Dictionary<string, System.Text.Json.JsonElement> reboundMetadata = new(nativeRow.ExtensionData, StringComparer.Ordinal);
                if (row.ExtensionData.TryGetValue("Choice Line Map", out var authoredLineMap))
                {
                    reboundMetadata["Choice Line Map"] = authoredLineMap;
                }
                LocalizationValue rebound = new(row.Target!, layer.PackageId, layer.Project.Manifest.ProjectId) { Category = nativeRow.Category, File = nativeRow.File, Field = LocalizationFieldPreparation.Prepare(nativeRow with { Target = row.Target, ExtensionData = reboundMetadata }) };
                if (contribution.TryGetValue(nativeRow.Key, out LocalizationValue? previous) && previous.Text != rebound.Text)
                {
                    throw new InvalidDataException($"{nativeRow.Key}: conflicting translations in a shared correspondence group require an explicit native-key translation.");
                }
                contribution[nativeRow.Key] = rebound;
                values[nativeRow.Key] = rebound;
            }
            priorityLayers.Add(contribution);
        }
        if (!verifyAfterBinding)
        {
            inputs.Validate();
        }
        return new(new LocalizationCatalog(values, priorityLayers, artwork), layers.AsReadOnly(), order, selection, elapsed.Elapsed.TotalMilliseconds) { InputRevision = inputs, DormantFieldKeys = dormant.AsReadOnly() };
    }

    private static LocalizationProjectReadCache.ArtworkImage DecodeArtworkTarget(LocalizationArtworkFile file)
    {
        var image = TextureImageDecoder.Decode(file.TargetPng!, file.Declaration.TargetImage!).Image;
        return new(image.Width, image.Height, image.Pixels.ToImmutableArray());
    }

    private static void ValidateTarget(LocalizationRecord row, bool editionProjected)
    {
        // Runtime controls and placeholders retain their own syntax; source/reference cells never override presentation.
        if (row.Target!.Contains('\0'))
        {
            throw new InvalidDataException($"{row.Key}: translated text contains NUL.");
        }
        if (row.Category == "Fields")
        {
            int suffixStart = row.Key.IndexOf('_') + row.File.Length + 2;
            int contextStart = row.Key.IndexOf("_ctx_", suffixStart, StringComparison.Ordinal);
            string baseKey = contextStart < 0 ? row.Key : row.Key[..contextStart];
            if (!editionProjected && !FieldCorrespondenceCatalog.Contains(baseKey))
            {
                throw new InvalidDataException($"{row.Key}: unknown field source identity.");
            }
        }
    }

    private static string[] DefaultOrder(IReadOnlyList<LocalizationLayer> layers)
    {
        Dictionary<string, LocalizationLayer> projects = layers.ToDictionary(layer => layer.Project.Manifest.ProjectId, StringComparer.Ordinal);
        HashSet<string> visiting = new(StringComparer.Ordinal);
        HashSet<string> added = new(StringComparer.Ordinal);
        List<string> result = [];
        void Add(LocalizationLayer layer)
        {
            if (added.Contains(layer.PackageId))
            {
                return;
            }
            if (!visiting.Add(layer.PackageId))
            {
                throw new InvalidDataException("Localization base relationships contain a cycle.");
            }
            if (layer.Project.Manifest.BaseProjectId is string baseId && projects.TryGetValue(baseId, out LocalizationLayer? parent))
            {
                Add(parent);
            }
            visiting.Remove(layer.PackageId);
            added.Add(layer.PackageId);
            result.Add(layer.PackageId);
        }
        foreach (LocalizationLayer layer in layers)
        {
            Add(layer);
        }
        return result.ToArray();
    }
}
