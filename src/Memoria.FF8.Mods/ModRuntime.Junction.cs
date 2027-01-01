namespace Memoria.FF8.Mods;

public sealed partial class ModRuntime
{
    private static string ConfigurationPath(string root, ModFormat format)
    {
        return format.IsCatalogPackage() && root.EndsWith(format.ArchiveExtension(), StringComparison.OrdinalIgnoreCase) ? root + ".ini" : Path.Combine(root, "mod.ini");
    }

    internal ModCatalogSnapshot ReadSeventhHeaven()
    {
        bool auto = ModConfiguration.ReadBoolean(Path.Combine(preferenceRoot, "mods.ini"), "auto_enable_new_mods") ?? true;
        List<ModPackage> packages = [];
        List<ModFile> files = [];
        List<ModDiagnostic> diagnostics = [];
        DiscoverCatalogPackages(ModFormat.SeventhHeaven, auto, packages, files, diagnostics, new CatalogIdentity(), [], new CompatibilityCatalogSnapshot(0, [], null), []);
        return new ModCatalogSnapshot(0, packages, files, diagnostics);
    }

    private void DiscoverCatalogPackages(ModFormat format, bool nextAutoEnable, List<ModPackage> packages, List<ModFile> files, List<ModDiagnostic> notices, CatalogIdentity identities, HashSet<ModFileKey> visitedFiles, CompatibilityCatalogSnapshot compatibilityIndex, Dictionary<string, InstalledCompatibility[]> profileAdmissions)
    {
        HashSet<string> packageIds = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, Func<JunctionHextAnalysis, string, JunctionManifestMetadata>> reviewedResolvers = new(StringComparer.OrdinalIgnoreCase);
        IEnumerable<(string ModRoot, string Root, string Name)> roots = ModsDirectories.SelectMany(modRoot =>
        {
            string directory = Path.Combine(modRoot, format.ToString());
            return Directory.Exists(directory) ? EnumerateCatalogRoots(directory, format).Select(path => (modRoot, Root: path, Name: Path.GetRelativePath(directory, path).Replace('\\', '/'))) : [];
        }).OrderBy(package => package.Name, StringComparer.OrdinalIgnoreCase);
        foreach ((string modRoot, string root, string relativeName) in roots)
        {
            string name = Path.GetFileName(root);
            string id = $"{format}/{relativeName}";
            if (junctionPackageAllowed is not null && !junctionPackageAllowed(root))
            {
                identities.Add($"resource-lease-denied\0{root}");
                notices.Add(new("package-resource-lease", "This managed package is unavailable because its backing directory could not be leased safely.", id));
                continue;
            }
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            {
                notices.Add(new("package-link-rejected", "Package roots must not be links.", id));
                continue;
            }
            if (!packageIds.Add(id))
            {
                identities.Add($"duplicate\0{root}");
                notices.Add(new("duplicate-package", $"A preceding mod directory owns {id}; ignoring duplicate at {root}.", id));
                continue;
            }
            string resourceRoot = ResolveResourceRoot(modRoot, root, id, notices);
            (string ModsRoot, string Revision)? directBacking = null;
            bool? explicitEnabled = ModConfiguration.ReadBoolean(ConfigurationPath(root, format), "enabled");
            bool requested = explicitEnabled ?? nextAutoEnable;
            bool compatible = isCompatible(format);
            identities.Add($"{id}\0{resourceRoot}\0{explicitEnabled}\0{requested}\0{compatible}");
            ModEffectiveStatus status = !compatible ? ModEffectiveStatus.IncompatibleEdition : !requested ? ModEffectiveStatus.Disabled : ModEffectiveStatus.Active;
            JunctionManifestMetadata? manifestMetadata = null;
            IReadOnlyList<JunctionHextDocument> hextDocuments = [];
            JunctionHextAnalysis? localHext = null;
            string? parentArchiveSha256 = null;
            try
            {
                directBacking = DirectPackageBacking(modRoot, root);
                identities.Add(directBacking?.Revision ?? "");
                bool isFolder = Directory.Exists(resourceRoot);
                using FileStream? archive = compatible && !isFolder ? File.OpenRead(resourceRoot) : null;
                string metadataPath = format == ModFormat.MemoriaIX ? Ff9PackageImporter.MetadataPath(resourceRoot) : isFolder ? Directory.EnumerateFiles(resourceRoot).FirstOrDefault(path => Path.GetFileName(path).Equals("mod.xml", StringComparison.OrdinalIgnoreCase)) ?? Path.Combine(resourceRoot, "mod.xml") : resourceRoot;
                FileInfo metadata = new(metadataPath);
                FileStamp metadataStamp = new(metadata.Length, metadata.LastWriteTimeUtc.Ticks);
                IReadOnlyDictionary<string, int> optionOverrides = ModConfiguration.ReadJunctionOptions(ConfigurationPath(root, format));
                foreach ((string option, int value) in optionOverrides.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
                {
                    identities.Add($"{id}\0option.{option}\0{value}");
                }
                JunctionModPackage imported = format.Open(resourceRoot, optionOverrides, language);
                ValidateJunctionVersion(resourceRoot, metadataPath, metadataStamp);
                name = imported.Name;
                manifestMetadata = format == ModFormat.SeventhHeaven ? ModPackageInstaller.ResolveSeventhHeavenMetadata(modRoot, root, imported.Manifest) : imported.Manifest;
                hextDocuments = imported.HextDocuments;
                localHext = imported.HextAnalysis;
                if (format == ModFormat.Junction && archive is not null && manifestMetadata.Id is not null
                    && (manifestMetadata.RequiresProfileAdmission || manifestMetadata.RequiredMods.Count > 0
                        || compatibilityIndex.Components.Any(release => release.ProfileAdmission is not null && release.Parent.Id == manifestMetadata.Id)))
                {
                    parentArchiveSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(archive));
                    ValidateJunctionVersion(resourceRoot, metadataPath, metadataStamp);
                    identities.Add($"junction-profile\0{id}\0{parentArchiveSha256}");
                    ModPackage candidate = new(id, name, format, explicitEnabled, requested, status, root)
                    {
                        JunctionMetadata = manifestMetadata,
                        JunctionHextDocuments = hextDocuments,
                        JunctionArchiveSha256 = parentArchiveSha256,
                        JunctionHextLocalIndeterminateProfiles = localHext.IndeterminateProfiles
                    };
                    InstalledCompatibility[] admissions = FindInstalledCompatibility(candidate, [], compatibilityIndex, profileAdmission: true)
                        .Select(installed => CompatibilityPackages.BindSources(installed, candidate, imported.SelectedLibraryFiles)).ToArray();
                    ValidateJunctionVersion(resourceRoot, metadataPath, metadataStamp);
                    if (admissions.Length > 0)
                    {
                        profileAdmissions.Add(id, admissions);
                    }
                }
                if (format == ModFormat.Junction && !compatible && CanConsiderCompatibilityDestination(manifestMetadata, hextDocuments, id, name, root))
                {
                    compatible = true;
                    status = requested ? ModEffectiveStatus.Active : ModEffectiveStatus.Disabled;
                }
                if (imported.ResolveReviewed is not null)
                {
                    reviewedResolvers.Add(id, imported.ResolveReviewed);
                }
                if (format == ModFormat.Junction && explicitEnabled is null && LanguagePackages.IsLanguage(new ModPackage(id, name, format, null, requested, status, root) { JunctionMetadata = manifestMetadata }))
                {
                    requested = false;
                    if (status == ModEffectiveStatus.Active)
                    {
                        status = ModEffectiveStatus.Disabled;
                    }
                }
                if (requested && compatible && manifestMetadata.RequiresProfileAdmission && !profileAdmissions.ContainsKey(id))
                {
                    status = ModEffectiveStatus.JunctionCompatibilityBlocked;
                    notices.Add(new("junction-profile-admission-required", JunctionManifestMetadata.ProfileAdmissionMessage, id));
                }
                identities.Add(System.Text.Json.JsonSerializer.Serialize(manifestMetadata));
                identities.Add($"{metadataPath}\0{metadataStamp.Length}\0{metadataStamp.LastWriteTicks}\0{name}");
                foreach (string diagnostic in imported.Diagnostics)
                {
                    notices.Add(new("junction-setting-ignored", diagnostic, id));
                    identities.Add(diagnostic);
                }
                foreach (JunctionHextDocument document in hextDocuments)
                {
                    identities.Add($"{id}\0hext\0{document.SourcePath}\0{document.TargetProfile}\0{document.Length}\0{document.SourceDigest}\0{document.IsComplete}");
                }
                foreach (JunctionHextDiagnostic diagnostic in imported.HextDiagnostics)
                {
                    notices.Add(new(diagnostic.Code, $"{diagnostic.Source}: {diagnostic.Message}", id, diagnostic.Source.Path));
                    identities.Add(diagnostic.ToString());
                }
                foreach (JunctionReplacement replacement in imported.Files)
                {
                    string physical = isFolder ? Path.Combine(resourceRoot, replacement.SourcePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar)) : resourceRoot;
                    FileInfo info = new(physical);
                    FileStamp stamp = isFolder ? new(info.Length, info.LastWriteTimeUtc.Ticks) : metadataStamp;
                    ModFileKey key = new(id, replacement.RelativePath, physical, replacement.SourcePath, replacement.Ff7Condition?.Key);
                    visitedFiles.Add(key);
                    if (!fileEntries.TryGetValue(key, out FileEntry? previous) || previous.Stamp != stamp || forceRevalidate)
                    {
                        void Copy(Stream destination)
                        {
                            ValidateJunctionVersion(resourceRoot, physical, stamp);
                            replacement.CopyTo(destination);
                            ValidateJunctionVersion(resourceRoot, physical, stamp);
                        }
                        ModFileSegment? ResolveSegment()
                        {
                            ValidateJunctionVersion(resourceRoot, physical, stamp);
                            return replacement.FileSegment;
                        }
                        byte[] Read()
                        {
                            using MemoryStream destination = new();
                            Copy(destination);
                            return destination.ToArray();
                        }
                        previous = new(stamp, new ModFile(id, format, replacement.RelativePath, ++fileRevision, Read, Copy, ResolveSegment) { Ff7Condition = replacement.Ff7Condition, JunctionMember = replacement.SourcePath });
                        fileEntries[key] = previous;
                    }
                    identities.AddFile(previous.File.Revision);
                    if (status == ModEffectiveStatus.Active)
                    {
                        files.Add(previous.File);
                    }
                }
                if (status == ModEffectiveStatus.Active && imported.Files.Count == 0 && imported.Manifest.Behaviors.Count == 0 && imported.Manifest.GameplayOverrides.Count == 0 && hextDocuments.Count == 0)
                {
                    status = ModEffectiveStatus.NoUsableEntries;
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                files.RemoveAll(file => file.PackageId == id);
                profileAdmissions.Remove(id);
                status = ModEffectiveStatus.ReloadFailure;
                notices.Add(new("junction-import-failed", exception.Message, id));
                identities.Add(exception.Message);
            }
            packages.Add(new(id, name, format, explicitEnabled, requested, status, root)
            {
                BackingPath = resourceRoot == root ? null : resourceRoot,
                DirectBacking = directBacking,
                JunctionMetadata = manifestMetadata,
                Priority = manifestMetadata?.ResourcePriority ?? 0,
                JunctionArchiveSha256 = parentArchiveSha256,
                JunctionHextDocuments = hextDocuments,
                JunctionHextConflicts = localHext?.Conflicts.Select(conflict => conflict with { First = conflict.First with { PackageId = id }, Second = conflict.Second with { PackageId = id } }).ToArray() ?? [],
                JunctionHextLocalIndeterminateProfiles = localHext?.IndeterminateProfiles ?? System.Collections.Frozen.FrozenSet<string>.Empty
            });
        }
        ApplyCatalogRelationships(format, packages, files, notices, profileAdmissions);
        if (format == ModFormat.Junction)
        {
            ApplyJunctionHextAnalysis(packages, notices, reviewedResolvers);
        }
    }

    private static void ApplyJunctionHextAnalysis(List<ModPackage> packages, List<ModDiagnostic> notices, Dictionary<string, Func<JunctionHextAnalysis, string, JunctionManifestMetadata>> reviewedResolvers)
    {
        JunctionHextAnalysis analysis = JunctionHextOverlap.Analyze(packages.Where(package => package.Format == ModFormat.Junction && package.Status == ModEffectiveStatus.Active)
            .SelectMany(package => package.JunctionHextDocuments.Select(document => (package.Id, document))));
        Dictionary<string, List<JunctionHextConflict>> related = new(StringComparer.OrdinalIgnoreCase);
        foreach (JunctionHextConflict conflict in analysis.Conflicts)
        {
            string spans = string.Join(", ", conflict.Intersections.Select(span => $"RVA 0x{span.StartRva:X}–0x{span.EndRva - 1:X} ({span.First}, {span.Second})"));
            string message = $"HEXT write conflict between {conflict.First.PackageId} “{conflict.First.Section.Heading}” and {conflict.Second.PackageId} “{conflict.Second.Section.Heading}”. {spans}.";
            foreach (JunctionHextOwner owner in new[] { conflict.First, conflict.Second }.DistinctBy(owner => owner.PackageId, StringComparer.OrdinalIgnoreCase))
            {
                notices.Add(new("junction-hext-overlap", message, owner.PackageId, owner.Document.SourcePath));
                if (!related.TryGetValue(owner.PackageId, out List<JunctionHextConflict>? conflicts))
                {
                    conflicts = [];
                    related.Add(owner.PackageId, conflicts);
                }
                conflicts.Add(conflict);
            }
        }
        for (int index = 0; index < packages.Count; index++)
        {
            ModPackage package = packages[index];
            if (package.Format != ModFormat.Junction || package.Status != ModEffectiveStatus.Active || package.JunctionHextDocuments.Count == 0)
            {
                continue;
            }
            foreach (string profile in package.JunctionHextDocuments.Select(document => document.TargetProfile).Distinct().Where(analysis.IndeterminateProfiles.Contains))
            {
                notices.Add(new("junction-hext-indeterminate", $"HEXT recognition is unavailable for {profile} because the selected sources could not be fully analyzed.", package.Id));
            }
            packages[index] = package with
            {
                JunctionMetadata = reviewedResolvers.TryGetValue(package.Id, out var resolver) ? resolver(analysis, package.Id) : package.JunctionMetadata,
                JunctionHextConflicts = related.GetValueOrDefault(package.Id)?.AsReadOnly() ?? (IReadOnlyList<JunctionHextConflict>)[],
                JunctionHextIndeterminateProfiles = analysis.IndeterminateProfiles
            };
        }
    }

    private static IEnumerable<string> EnumerateCatalogRoots(string directory, ModFormat format)
    {
        foreach (string path in Directory.EnumerateFileSystemEntries(directory).OrderBy(path => Path.GetFileName(path), PathOrder))
        {
            if (format == ModFormat.MemoriaIX)
            {
                if (Directory.Exists(path))
                {
                    yield return path;
                }
                continue;
            }
            if (!Directory.Exists(path))
            {
                if (path.EndsWith(format.ArchiveExtension(), StringComparison.OrdinalIgnoreCase))
                {
                    yield return path;
                }
                continue;
            }
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
            {
                string[]? files;
                try
                {
                    files = Directory.GetFiles(path);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    files = null;
                }
                if (files is not null && !files.Any(file => Path.GetFileName(file).Equals("mod.xml", StringComparison.OrdinalIgnoreCase)))
                {
                    foreach (string archive in files.Where(file => file.EndsWith(format.ArchiveExtension(), StringComparison.OrdinalIgnoreCase)).OrderBy(file => Path.GetFileName(file), PathOrder))
                    {
                        yield return archive;
                    }
                    continue;
                }
            }
            yield return path;
        }
    }

    private static void ApplyCatalogRelationships(ModFormat format, List<ModPackage> packages, List<ModFile> files, List<ModDiagnostic> notices, IReadOnlyDictionary<string, InstalledCompatibility[]> profileAdmissions)
    {
        List<ModPackage> junction = packages.Where(package => package.Format == format).ToList();
        Dictionary<Guid, ModPackage[]> identities = junction.Where(package => package.JunctionMetadata?.Id is not null).GroupBy(package => package.JunctionMetadata!.Id!.Value).ToDictionary(group => group.Key, group => group.ToArray());
        HashSet<string> rejected = new(StringComparer.OrdinalIgnoreCase);
        bool IsActive(ModPackage package)
        {
            return package.Status == ModEffectiveStatus.Active && !rejected.Contains(package.Id);
        }
        List<string> conflicting = [];
        foreach (ModPackage package in junction.Where(IsActive))
        {
            foreach (Guid forbidden in package.JunctionMetadata?.ForbiddenMods ?? [])
            {
                ModPackage? other = identities.GetValueOrDefault(forbidden)?.FirstOrDefault(candidate => candidate.RequestedEnabled && candidate.Status is ModEffectiveStatus.Active or ModEffectiveStatus.NoUsableEntries);
                if (other is not null)
                {
                    conflicting.Add(package.Id);
                    notices.Add(new("junction-package-conflict", $"This package conflicts with {other.Name} ({forbidden}). Disable one of the packages.", package.Id));
                }
            }
        }
        rejected.UnionWith(conflicting);
        void RejectRequirements()
        {
            bool changed;
            do
            {
                changed = false;
                foreach (ModPackage package in junction.Where(IsActive))
                {
                    foreach (Guid required in package.JunctionMetadata?.RequiredMods ?? [])
                    {
                        ModPackage[]? candidates = identities.GetValueOrDefault(required);
                        bool substituted = profileAdmissions.GetValueOrDefault(package.Id)?.Any(adapter => adapter.SubstitutedRequirements.Contains(required)) == true;
                        if (substituted && candidates?.Any(candidate => candidate.RequestedEnabled && candidate.Status is ModEffectiveStatus.Active or ModEffectiveStatus.NoUsableEntries) != true)
                        {
                            continue;
                        }
                        string? problem = substituted ? "enabled alongside its compatibility replacement"
                            : candidates is null ? "missing" : candidates.Length != 1 ? "ambiguous" : !IsActive(candidates[0]) ? "inactive" : null;
                        if (problem is not null)
                        {
                            rejected.Add(package.Id);
                            string name = package.JunctionMetadata!.RequirementLabels.TryGetValue(required, out string? label) ? $"{label} ({required})" : required.ToString();
                            string versionHint = !substituted && package.JunctionMetadata.RequiredMinimumVersions.TryGetValue(required, out string? version) ? $" Version {version} or later is required." : "";
                            notices.Add(new(substituted ? "junction-dependency-replacement-conflict" : "junction-dependency-" + problem, $"Required mod {name} is {problem}.{versionHint}", package.Id));
                            changed = true;
                            break;
                        }
                        if (package.JunctionMetadata!.RequiredMinimumVersions.TryGetValue(required, out string? minimum))
                        {
                            ModPackage dependency = candidates![0];
                            string? installed = dependency.JunctionMetadata!.Version;
                            if (JunctionModVersion.TryCompare(installed, minimum) is not >= 0)
                            {
                                rejected.Add(package.Id);
                                string version = string.IsNullOrWhiteSpace(installed) ? "unknown" : installed;
                                notices.Add(new("junction-dependency-version", $"Required mod {dependency.Name} ({required}) must be version {minimum} or later. Installed version is {version}.", package.Id));
                                changed = true;
                                break;
                            }
                        }
                    }
                    if (rejected.Contains(package.Id))
                    {
                        continue;
                    }
                    foreach (JunctionSettingConstraint constraint in package.JunctionMetadata?.SettingConstraints ?? [])
                    {
                        if (constraint.MyId is string myId && (!package.JunctionMetadata!.Options.TryGetValue(myId, out int selected) || selected != constraint.MyValue))
                        {
                            continue;
                        }
                        if (!identities.TryGetValue(constraint.ModId, out ModPackage[]? candidates))
                        {
                            continue;
                        }
                        ModPackage[] active = candidates.Where(candidate => !rejected.Contains(candidate.Id) && candidate.RequestedEnabled && candidate.Status is ModEffectiveStatus.Active or ModEffectiveStatus.NoUsableEntries).ToArray();
                        if (active.Length == 0)
                        {
                            continue;
                        }
                        if (active.Length > 1)
                        {
                            rejected.Add(package.Id);
                            notices.Add(new("junction-setting-ambiguous", $"Junction setting target {constraint.ModId} is ambiguous.", package.Id));
                            changed = true;
                            break;
                        }
                        if (!active[0].JunctionMetadata!.Options.TryGetValue(constraint.TheirId, out int target))
                        {
                            continue;
                        }
                        string? problem = constraint.Require is int required && target != required ? $"requires {required}" : constraint.Forbid.Contains(target) ? $"forbids {target}" : null;
                        if (problem is not null)
                        {
                            rejected.Add(package.Id);
                            notices.Add(new("junction-setting-conflict", $"This package {problem} for {active[0].Name}/{constraint.TheirId}, currently {target}. Select a compatible option or disable one of the packages.", package.Id));
                            changed = true;
                            break;
                        }
                    }
                }
            }
            while (changed);
        }
        RejectRequirements();
        HashSet<string> invalidOrder = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, HashSet<string>> edges = junction.Where(IsActive).ToDictionary(package => package.Id, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        foreach (ModPackage package in junction.Where(IsActive))
        {
            void AddConstraint(Guid target, bool before)
            {
                if (!identities.TryGetValue(target, out ModPackage[]? candidates))
                {
                    return;
                }
                if (candidates.Length != 1)
                {
                    notices.Add(new("junction-order-ambiguous", $"Junction order target {target} is ambiguous.", package.Id));
                    rejected.Add(package.Id);
                    invalidOrder.Add(package.Id);
                    return;
                }
                ModPackage other = candidates[0];
                if (IsActive(other) && edges.ContainsKey(other.Id))
                {
                    edges[before ? package.Id : other.Id].Add(before ? other.Id : package.Id);
                }
            }
            foreach (Guid target in package.JunctionMetadata?.Before ?? [])
            {
                AddConstraint(target, true);
            }
            foreach (Guid target in package.JunctionMetadata?.After ?? [])
            {
                AddConstraint(target, false);
            }
        }
        bool Reaches(string start, string target, HashSet<string> visited)
        {
            return visited.Add(start) && edges[start].Any(next => next.Equals(target, StringComparison.OrdinalIgnoreCase) || Reaches(next, target, visited));
        }
        foreach (string id in edges.Keys)
        {
            if (Reaches(id, id, new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
            {
                rejected.Add(id);
                invalidOrder.Add(id);
                notices.Add(new("junction-order-cycle", "Junction package participates in a load-order cycle.", id));
            }
        }
        RejectRequirements();
        List<ModPackage> pending = junction.Where(IsActive).ToList();
        List<ModPackage> ordered = [];
        while (pending.Count > 0)
        {
            ModPackage next = pending.First(candidate => !pending.Any(other => edges[other.Id].Contains(candidate.Id)));
            ordered.Add(next);
            pending.Remove(next);
        }
        ordered.AddRange(junction.Where(package => !IsActive(package)).Select(package => rejected.Contains(package.Id)
            ? package with { Status = invalidOrder.Contains(package.Id) ? ModEffectiveStatus.ReloadFailure : ModEffectiveStatus.JunctionCompatibilityBlocked }
            : package));
        int insertion = packages.FindIndex(package => package.Format == format);
        if (insertion >= 0)
        {
            packages.RemoveAll(package => package.Format == format);
            packages.InsertRange(insertion, ordered);
        }
        ModFile[] original = files.Where(file => file.Format == format && !rejected.Contains(file.PackageId)).ToArray();
        int fileInsertion = files.FindIndex(file => file.Format == format);
        if (fileInsertion >= 0)
        {
            files.RemoveAll(file => file.Format == format);
            files.InsertRange(fileInsertion, ordered.SelectMany(package => original.Where(file => file.PackageId.Equals(package.Id, StringComparison.OrdinalIgnoreCase))));
        }
    }

    private static void ValidateJunctionVersion(string root, string path, FileStamp expected)
    {
        if (Directory.Exists(root))
        {
            ValidateContentPath(root, path);
        }
        else if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException($"Archive became a link: {root}.");
        }
        FileInfo info = new(path);
        if (!info.Exists || new FileStamp(info.Length, info.LastWriteTimeUtc.Ticks) != expected)
        {
            throw new IOException($"Package content changed during preparation: {path}.");
        }
    }
}
