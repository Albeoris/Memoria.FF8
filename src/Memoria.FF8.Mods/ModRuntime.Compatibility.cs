using System.Text;
using System.Text.Json;
using Memoria.FF8.Resources;
using NuGet.Versioning;

namespace Memoria.FF8.Mods;

public sealed partial class ModRuntime
{
    internal const string CompatibilityBehavior = "compatibility";
    private const string CompatibilityPreferencePrefix = "compatibility.";
    private readonly string compatibilityCatalogDirectory;
    private readonly EnemyOpcodeReview enemyOpcodeReview;
    private static readonly NativeModDescriptor LegacyGameplayDescriptor = NativeModDescriptor.Read("""{"id":"reviewed-junction-rules","kind":"compatibility","name":"Reviewed Junction behavior","package":"Compatibility","description":{"en":"Native rules for reviewed imported contributions."}}"""u8.ToArray());
    private long compatibilityProgressRevision;
    internal long CompatibilityProgressRevision => Interlocked.Read(ref compatibilityProgressRevision);
    private readonly Dictionary<string, string> compatibilityAcquisitionNotices = new(StringComparer.OrdinalIgnoreCase);

    private static bool IsPortableNativeGameplayPath(string path)
    {
        return path.Equals(PostActionHpCostMods.PayloadPath, StringComparison.OrdinalIgnoreCase)
            || path.Equals(NativeGameplayRules.PayloadPath, StringComparison.OrdinalIgnoreCase)
            || path.Equals(NativeMenuRuleMods.Path, StringComparison.OrdinalIgnoreCase)
            || path.Equals(NativeTutorialUnavailabilityMods.Path, StringComparison.OrdinalIgnoreCase)
            || path.Equals(BattleDrawMods.PayloadPath, StringComparison.OrdinalIgnoreCase)
            || path.Equals(BattleStatusTimingMods.PayloadPath, StringComparison.OrdinalIgnoreCase)
            || path.Equals(CommandSelectionMods.PayloadPath, StringComparison.OrdinalIgnoreCase)
            || path.Equals(AngelWingMods.PayloadPath, StringComparison.OrdinalIgnoreCase)
            || path.Equals(GuardianRosterDocument.PayloadPath, StringComparison.OrdinalIgnoreCase)
            || path.Equals(GuardianForceRules.PayloadPath, StringComparison.OrdinalIgnoreCase)
            || path.Equals(VibrationProfileMods.PayloadPath, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("ff7/Localization/", StringComparison.OrdinalIgnoreCase) && (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            || DrawPointMods.IsPath(path)
            || NativeDataResourceFiles.IsBattleModelTable(path)
            || NativeTableMods.IsPath(path);
    }

    private static ModPackage ApplyCompatibilityAssetWarnings(ModPackage package, IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (package.Compatibility is not { } compatibility || compatibility.Support == CompatibilitySupport.FailedPreparation)
        {
            return package;
        }
        ModDiagnostic? fallback = diagnostics.FirstOrDefault(diagnostic => diagnostic.PackageId == package.Id
            && diagnostic.Code is "Junction.BattleTextureFallback" or "Junction.FieldModelFallback" or "Junction.UnsupportedNativeFamily" or "resource-rejected" or "resource-unused");
        return fallback is null ? package : package with { Compatibility = compatibility with
        {
            Support = CompatibilitySupport.Partial,
            Message = compatibility.Message ?? fallback.Message
        } };
    }

    internal IReadOnlyList<CompatibilityRelease> SelectCompatibilityReleases(CompatibilityCatalogSnapshot index, ModPackage parent)
    {
        return index.Components.Where(release => CompatibilityPackages.AppliesTo(release, parent, edition, language)
            && (parent.Status != ModEffectiveStatus.JunctionCompatibilityBlocked || release.ProfileAdmission is not null)
            && (release.ProfileAdmission is not null || CompatibilityPackages.MatchSections(release, parent).Count != 0))
            .GroupBy(release => release.Id, StringComparer.Ordinal)
            .Select(releases => releases.MaxBy(release => NuGetVersion.Parse(release.Latest.Version))!)
            .ToArray();
    }

    private bool CanConsiderCompatibilityDestination(JunctionManifestMetadata manifest, IReadOnlyList<JunctionHextDocument> documents, string id, string name, string root)
    {
        if (edition != "Remastered" || documents.Count == 0)
        {
            return false;
        }
        ModPackage candidate = new(id, name, ModFormat.Junction, null, true, ModEffectiveStatus.Active, root)
        {
            JunctionMetadata = manifest,
            JunctionHextDocuments = documents
        };
        CompatibilityCatalogSnapshot index = OfficialModCatalog.ReadCachedCompatibility(compatibilityCatalogDirectory);
        return FindInstalledCompatibility(candidate, [], index).Any();
    }

    private void ApplyCompatibility(List<ModPackage> packages, List<ModFile> files, List<ModDiagnostic> notices, CatalogIdentity identities, CompatibilityCatalogSnapshot compatibilityIndex, IReadOnlyDictionary<string, InstalledCompatibility[]> profileAdmissions)
    {
        if (!packages.Any(package => package.JunctionHextDocuments.Count > 0 || package.JunctionMetadata?.RequiresProfileAdmission == true) && profileAdmissions.Count == 0)
        {
            return;
        }
        if (edition == "Remastered")
        {
            foreach (ModFile file in files.Where(file => file.Format == ModFormat.Junction && !JunctionEncodedResources.IsRemasteredJunctionResource(file.RelativePath)).ToArray())
            {
                files.Remove(file);
                if (!JunctionEncodedResources.IsFieldMetadata(file.RelativePath))
                {
                    notices.Add(new("Junction.DestinationResourceUnsupported", $"Remastered has no mounting contract for '{file.RelativePath}'.", file.PackageId, file.RelativePath));
                }
            }
        }
        Lazy<ModCatalogSnapshot> enemySelection = new(() => new(0, packages, JunctionEncodedResources.SelectEnemyFiles(OrderFiles(files.Where(JunctionEncodedResources.IsEnemyFile), packages).ToArray(), language)));
        Lazy<IReadOnlyDictionary<ResourceKey, EncodedResource>> selectedResources = new(() =>
        {
            ModCatalogSnapshot resources = new(0, packages, OrderFiles(files, packages));
            return JunctionEncodedResources.TryPrepare(resources, out IReadOnlyList<EncodedResource> encoded, out _)
                ? encoded.ToDictionary(resource => resource.Key) : new Dictionary<ResourceKey, EncodedResource>();
        });
        for (int index = 0; index < packages.Count; index++)
        {
            ModPackage package = packages[index];
            bool blockedProfile = package.Status == ModEffectiveStatus.JunctionCompatibilityBlocked
                && (package.JunctionMetadata?.RequiresProfileAdmission == true || profileAdmissions.ContainsKey(package.Id));
            if (package.JunctionHextDocuments.Count == 0 && package.JunctionMetadata?.RequiresProfileAdmission != true && !profileAdmissions.ContainsKey(package.Id)
                || !blockedProfile && package.Status is not (ModEffectiveStatus.Active or ModEffectiveStatus.Disabled or ModEffectiveStatus.NoUsableEntries or ModEffectiveStatus.IncompatibleEdition))
            {
                continue;
            }

            List<CompatibilityFeatureState> states = [];
            string? opcodeWarning = null;
            IReadOnlyDictionary<string, bool> preferences = ModConfiguration.ReadBooleans(ConfigurationPath(package.RootDirectory, ModFormat.Junction), CompatibilityPreferencePrefix);
            List<CompatibilityRelease> installedReleases = [];
            List<string> receiptRoots = [];
            HashSet<JunctionHextSection> covered = new(package.JunctionMetadata?.ReviewedHextSections ?? [], ReferenceEqualityComparer.Instance);
            HashSet<JunctionHextSection> documentedDifferences = new(ReferenceEqualityComparer.Instance);
            HashSet<string> declaredLibraries = new(package.JunctionMetadata?.DeclaredLibraries ?? [], StringComparer.OrdinalIgnoreCase);
            HashSet<string> selectedLibraries = new(package.JunctionMetadata?.SelectedLibraries ?? [], StringComparer.OrdinalIgnoreCase);
            HashSet<string> describedLibraries = new(StringComparer.OrdinalIgnoreCase);
            AddReviewedGameplayRules(package, files, identities);
            HashSet<string> featureIds = new(StringComparer.Ordinal);
            Dictionary<CompatibilityMount, (InstalledCompatibility Owner, byte[] Content)> mounts = [];
            List<string> failed = [];
            HashSet<string> attributedSources = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, IReadOnlyList<string>> inactiveAttributions = new(StringComparer.OrdinalIgnoreCase);
            foreach (InstalledCompatibility installed in (profileAdmissions.GetValueOrDefault(package.Id) ?? []).Concat(FindInstalledCompatibility(package, failed, compatibilityIndex)))
            {
                installedReleases.Add(installed.Release);
                receiptRoots.Add(installed.ReceiptRoot!);
                IReadOnlyDictionary<string, JunctionHextSection> matches = CompatibilityPackages.MatchSections(installed.Release, package);
                Lazy<IReadOnlyDictionary<string, JunctionHextSection>> evidence = new(() => CompatibilityPackages.MatchSections(installed.Release, package, includeConflictedEvidence: true));
                HashSet<string> effectiveFeatures = new(StringComparer.Ordinal);
                foreach (CompatibilityFeature feature in installed.Manifest.Features)
                {
                    if (feature.Profiles is { } profiles && (installed.SourceProfile is null || !profiles.Contains(installed.SourceProfile.Id, StringComparer.Ordinal)))
                    {
                        continue;
                    }
                    if (!featureIds.Add(feature.Id))
                    {
                        throw new InvalidDataException($"Several compatibility adapters for '{package.Name}' declare feature '{feature.Id}'.");
                    }
                    IReadOnlyList<string> sourceLibraries = feature.SourceLibraries ?? [];
                    string? undeclared = sourceLibraries.FirstOrDefault(path => !declaredLibraries.Contains(path));
                    if (undeclared is null && sourceLibraries.Count > 0 && !sourceLibraries.Any(selectedLibraries.Contains))
                    {
                        continue;
                    }
                    IReadOnlyDictionary<string, JunctionHextSection> requiredMatches = feature.Notice is null ? matches : evidence.Value;
                    JunctionHextSection[] present = feature.RequiresAll.Where(requiredMatches.ContainsKey).Select(id => requiredMatches[id]).ToArray();
                    string[] missing = feature.RequiresAll.Where(id => !requiredMatches.ContainsKey(id)).ToArray();
                    if (feature.UnusedEnemyOpcode is { } requirement)
                    {
                        if (!package.RequestedEnabled || package.Status is not (ModEffectiveStatus.Active or ModEffectiveStatus.NoUsableEntries))
                        {
                            continue;
                        }
                        JunctionHextDocument? document = package.JunctionHextDocuments.SingleOrDefault(document => document.TargetProfile == installed.Release.TargetProfile
                            && document.IsComplete && string.Equals(document.SourceDigest, requirement.DocumentSha256, StringComparison.OrdinalIgnoreCase));
                        if (document is null || package.IsJunctionHextProfileIndeterminate(document.TargetProfile))
                        {
                            continue;
                        }
                        present = document.Sections.ToArray();
                    }
                    JunctionHextConflict? conflict = feature.Notice is not null && missing.Length == 0 ? package.JunctionHextConflicts.FirstOrDefault(conflict =>
                        present.Any(section => ReferenceEquals(section, conflict.First.Section) || ReferenceEquals(section, conflict.Second.Section))) : null;
                    string? unverified = installed.VerifiedLibraries is { } verified ? sourceLibraries.FirstOrDefault(path => !verified.Contains(path)) : null;
                    string? libraryProblem = undeclared is not null ? $"The parent does not declare source library '{undeclared}'."
                        : unverified is not null && selectedLibraries.Contains(unverified) ? $"Source library '{unverified}' does not match the reviewed input."
                        : sourceLibraries.All(selectedLibraries.Contains) ? null : "The parent options select only part of the required source libraries.";
                    string? reason = libraryProblem ?? (missing.Length > 0 ? $"Missing or blocked section requirements: {string.Join(", ", missing)}."
                        : conflict is not null ? DescribeCompatibilityConflict(conflict) : CheckCompatibilityResources(package, files, packages, feature, selectedResources));
                    IReadOnlyDictionary<string, string>? notice = null;
                    bool equivalent = feature.ReviewedEquivalent && conflict is null;
                    if ((reason is null || conflict is not null && libraryProblem is null) && feature.Notice is not null)
                    {
                        if (feature.UnusedEnemyOpcode is { } check)
                        {
                            if (conflict is null)
                            {
                                notice = enemyOpcodeReview.Warning(check, feature.Name, package, enemySelection);
                                if (notice is not null)
                                {
                                    equivalent = false;
                                    opcodeWarning ??= notice["en"];
                                }
                            }
                            else
                            {
                                notice = new Dictionary<string, string> { ["en"] = reason! };
                            }
                        }
                        notice ??= CompatibilityPackages.Translations(feature.Notice);
                        reason ??= notice["en"];
                        if (equivalent)
                        {
                            covered.UnionWith(present);
                        }
                        else
                        {
                            documentedDifferences.UnionWith(present);
                        }
                    }
                    List<(CompatibilityMount Mount, byte[] Content)> decoded = [];
                    List<JunctionHextSection> decodedDocumentCoverage = [];
                    if (reason is null)
                    {
                        try
                        {
                            foreach (CompatibilityDecode decoder in feature.Decode ?? [])
                            {
                                JunctionHextSection anchor = matches[decoder.Section];
                                if (decoder.DocumentSha256 is null)
                                {
                                    (string path, byte[] content) = CompatibilityPackages.DecodeReviewed(decoder.Contract, anchor);
                                    decoded.Add((new(decoder.Contract, path), content));
                                }
                                else
                                {
                                    JunctionHextDocument document = CompatibilityPackages.RequireReviewedDocument(decoder, anchor, package);
                                    (string path, byte[] content) = DrawPointMods.DecodeReviewedDocument(document);
                                    decoded.Add((new(decoder.Contract, path), content));
                                    decodedDocumentCoverage.AddRange(document.Sections);
                                }
                            }
                        }
                        catch (InvalidDataException exception)
                        {
                            reason = exception.Message;
                        }
                    }
                    bool configured = reason is null && preferences.GetValueOrDefault(CompatibilityPreferencePrefix + feature.Id, feature.DefaultEnabled);
                    bool effective = configured && package.RequestedEnabled && package.Status is ModEffectiveStatus.Active or ModEffectiveStatus.NoUsableEntries;
                    states.Add(new(feature.Id, CompatibilityPackages.Translations(feature.Name), CompatibilityPackages.Translations(feature.Description), feature.DefaultEnabled, configured, effective, reason, present.Select(section => section.Source).ToArray())
                    {
                        SourceHeadings = present.Select(section => section.Heading).ToArray(),
                        IsNotice = feature.Notice is not null,
                        IsReviewedEquivalent = equivalent && notice is not null,
                        NoticeTranslations = notice
                    });
                    if (reason is null)
                    {
                        covered.UnionWith((feature.Covers ?? feature.RequiresAll).Select(id => matches[id]));
                        covered.UnionWith(decodedDocumentCoverage);
                    }
                    if (reason is null || notice is not null)
                    {
                        describedLibraries.UnionWith(sourceLibraries);
                    }
                    if (!effective)
                    {
                        continue;
                    }
                    effectiveFeatures.Add(feature.Id);
                    foreach ((CompatibilityMount mount, byte[] content) in (feature.Mount ?? []).Select(mount => (mount, installed.Files[mount.Path])).Concat(decoded))
                    {
                        if (mounts.TryGetValue(mount, out var previousMount) && !content.AsSpan().SequenceEqual(previousMount.Content))
                        {
                            throw new InvalidDataException($"Several compatibility features for '{package.Name}' supply different native rules at '{mount.Path}'.");
                        }
                        mounts[mount] = (installed, content);
                    }
                }
                foreach (CompatibilitySourceAttribution attribution in installed.Manifest.SourceAttributions ?? [])
                {
                    const string loadLibrary = "LoadLibrary ";
                    if (installed.VerifiedLibraries is { } verified && attribution.Source.StartsWith(loadLibrary, StringComparison.Ordinal) && !verified.Contains(attribution.Source[loadLibrary.Length..]))
                    {
                        continue;
                    }
                    string[] inactive = attribution.RequiresFeatures.Where(id => !effectiveFeatures.Contains(id)).ToArray();
                    if (inactive.Length == 0)
                    {
                        attributedSources.Add(attribution.Source);
                    }
                    else
                    {
                        inactiveAttributions[attribution.Source] = inactive;
                    }
                }
            }

            string[] pendingDirectives = (package.JunctionMetadata?.InertNativeDirectives ?? []).Concat(selectedLibraries.Where(path => !describedLibraries.Contains(path)).Select(path => "LoadLibrary " + path))
                .Where(directive => !attributedSources.Contains(directive)).ToArray();
            foreach (string directive in pendingDirectives)
            {
                string reason = inactiveAttributions.TryGetValue(directive, out IReadOnlyList<string>? inactive)
                    ? $"Its managed compatibility features are inactive: {string.Join(", ", inactive)}."
                    : $"There is no native implementation for {directive}.";
                states.Add(new($"unavailable/{states.Count}", new Dictionary<string, string> { ["en"] = directive }, new Dictionary<string, string> { ["en"] = reason }, false, false, false, reason, []) { IsNotice = true });
            }

            foreach (JunctionHextDocument document in package.JunctionHextDocuments)
            {
                bool interpretable = document.IsComplete && !package.IsJunctionHextProfileIndeterminate(document.TargetProfile);
                var unmatched = document.Sections.Where(section => !covered.Contains(section) && !documentedDifferences.Contains(section) &&
                    (!interpretable || !section.IsValid || section.Writes.Count != 0));
                foreach (var group in unmatched.GroupBy(UnsupportedPatchReason))
                {
                    JunctionHextSection[] sections = group.ToArray();
                    string label = sections.Length == 1 ? SectionLabel(sections[0]) : Path.GetFileName(document.SourcePath);
                    string reason = sections.Length == 1 || group.Key != "No verified compatibility feature covers this section." ? group.Key
                        : $"No verified compatibility feature covers {sections.Length} sections of this patch.";
                    states.Add(new($"unavailable/{states.Count}", new Dictionary<string, string> { ["en"] = label }, new Dictionary<string, string> { ["en"] = reason }, false, false, false, reason, sections.Select(section => section.Source).ToArray())
                    {
                        SourceHeadings = sections.Select(SectionLabel).ToArray(),
                        IsNotice = true
                    });
                }

                string UnsupportedPatchReason(JunctionHextSection section)
                {
                    JunctionHextConflict? conflict = package.JunctionHextConflicts.FirstOrDefault(conflict =>
                        ReferenceEquals(conflict.First.Section, section) || ReferenceEquals(conflict.Second.Section, section));
                    return conflict is not null ? DescribeCompatibilityConflict(conflict)
                        : !interpretable || !section.IsValid ? "This patch target could not be parsed safely."
                        : "No verified compatibility feature covers this section.";
                }

                static string SectionLabel(JunctionHextSection section) => string.IsNullOrWhiteSpace(section.Heading) ? "General" : section.Heading;
            }

            if (failed.Count > 0 && installedReleases.Count == 0 && package.RequestedEnabled
                && catalog.Packages.Any(current => current.Id == package.Id && current.Status == ModEffectiveStatus.Active
                    && current.PinnedCompatibilityReleases.Count > 0
                    && current.JunctionMetadata?.Version == package.JunctionMetadata?.Version))
            {
                throw new InvalidDataException($"Could not verify the installed compatibility payload for '{package.Name}'. {failed[0]}");
            }

            string? adapterVersion = installedReleases.Count > 0 ? string.Join(", ", installedReleases.Select(release => release.Id + " " + release.Latest.Version)) : null;
            bool partial = blockedProfile || failed.Count > 0 || notices.Any(notice => notice.PackageId == package.Id && notice.Code == "Junction.DestinationResourceUnsupported")
                || !package.JunctionHextDocuments.All(document => document.IsComplete)
                || states.Any(feature => feature.UnavailableReason is not null && !feature.IsReviewedEquivalent) || installedReleases.Count == 0 && covered.Count == 0;
            string? message = failed.Count > 0 ? failed[0] : opcodeWarning is not null ? opcodeWarning : partial
                ? pendingDirectives.Length > 0
                    ? "Some imported patch sections or native directives have no available compatibility implementation."
                    : "Some imported patch sections have no available compatibility implementation."
                : null;
            CompatibilitySupport support = failed.Count > 0 ? CompatibilitySupport.FailedPreparation : partial ? CompatibilitySupport.Partial : CompatibilitySupport.Full;
            if (package.Status is ModEffectiveStatus.Active or ModEffectiveStatus.NoUsableEntries && package.RequestedEnabled)
            {
                bool hasUsableEntries = mounts.Count > 0 || files.Any(file => file.PackageId == package.Id)
                    || package.JunctionMetadata is { } metadata && (metadata.Behaviors.Count > 0 || metadata.GameplayOverrides.Count > 0);
                package = package with { Status = hasUsableEntries ? ModEffectiveStatus.Active : ModEffectiveStatus.NoUsableEntries };
            }
            packages[index] = package with
            {
                Compatibility = new(support, adapterVersion, message, states.AsReadOnly()),
                PinnedCompatibilityReleases = installedReleases.AsReadOnly(),
                CompatibilityReceiptRoots = receiptRoots.AsReadOnly()
            };
            identities.Add("compatibility\0" + package.Id + "\0" + JsonSerializer.Serialize(packages[index].Compatibility, OfficialModCatalog.CompatibilityJson));
            if (message is not null)
            {
                notices.Add(new("Junction.Compatibility", message, package.Id));
            }
            foreach ((CompatibilityMount payload, var mount) in mounts)
            {
                string key = $"compatibility\0{package.Id}\0{payload.Contract}\0{payload.Path}\0{mount.Owner.Release.Latest.Artifact.Sha256}";
                identities.Add(key);
                files.Add(new ModFile(package.Id, ModFormat.Memoria, $"compatibility/{mount.Owner.Release.Id}/{payload.Path}", StableCompatibilityRevision(key), () => mount.Content)
                {
                    CompatibilityDescriptor = mount.Owner.Descriptor,
                    CompatibilityContract = payload.Contract,
                    ContentStamp = (mount.Content.Length, StableCompatibilityRevision(key))
                });
            }
        }
    }

    private static void AddReviewedGameplayRules(ModPackage package, List<ModFile> files, CatalogIdentity identities)
    {
        if (package.Status != ModEffectiveStatus.Active || package.JunctionMetadata is not { } metadata)
        {
            return;
        }
        NativeStartupRule[] startup = metadata.Behaviors.Select(behavior => Enum.TryParse(behavior.ToString(), out NativeStartupRule rule) ? rule : (NativeStartupRule?)null)
            .OfType<NativeStartupRule>().ToArray();
        NativeGameplayOverride[] tuning = metadata.GameplayOverrides
            .Select(rule => new NativeGameplayOverride(Enum.Parse<NativeGameplaySetting>(rule.Setting.ToString()), rule.Value)).ToArray();
        if (startup.Length == 0 && tuning.Length == 0)
        {
            return;
        }
        byte[] content = NativeGameplayRules.Encode(startup, tuning);
        const string path = "compatibility/reviewed-junction-rules/gameplay/rules.json";
        string key = $"reviewed-junction-rules\0{package.Id}\0{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))}";
        identities.Add(key);
        long revision = StableCompatibilityRevision(key);
        files.Add(new ModFile(package.Id, ModFormat.Memoria, path, revision, () => content)
        {
            CompatibilityDescriptor = LegacyGameplayDescriptor,
            CompatibilityContract = NativeGameplayRules.Contract,
            ContentStamp = (content.Length, revision)
        });
    }

    private static string DescribeCompatibilityConflict(JunctionHextConflict conflict)
    {
        JunctionHextIntersection range = conflict.Intersections[0];
        return $"Overlapping writes in '{conflict.First.Section.Heading}' and '{conflict.Second.Section.Heading}' at RVA 0x{range.StartRva:X}–0x{range.EndRva - 1:X}.";
    }

    private static long StableCompatibilityRevision(string key)
    {
        return System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    private string? CheckCompatibilityResources(ModPackage parent, List<ModFile> files, List<ModPackage> packages, CompatibilityFeature feature, Lazy<IReadOnlyDictionary<ResourceKey, EncodedResource>> selectedResources)
    {
        foreach (CompatibilityResource expected in feature.RequiresResources ?? [])
        {
            bool MatchesPath(ModFile candidate)
            {
                return candidate.Format == ModFormat.Junction && candidate.RelativePath.Equals(expected.Path, StringComparison.OrdinalIgnoreCase);
            }

            bool matches;
            if (parent.RequestedEnabled && JunctionEncodedResources.Address(expected.Path) is ResourceKey key)
            {
                matches = expected.Matches(selectedResources.Value.GetValueOrDefault(key)?.Fingerprint);
            }
            else
            {
                IEnumerable<ModFile> candidates = parent.RequestedEnabled ? OrderFiles(files, packages)
                    : fileEntries.Values.Select(entry => entry.File).Where(file => file.PackageId == parent.Id);
                ModFile? file = candidates.FirstOrDefault(MatchesPath);
                matches = file is not null && expected.Matches(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.ReadBytes())));
            }

            if (!matches)
            {
                return $"Selected resource '{expected.Path}' does not match the reviewed input.";
            }
        }
        return null;
    }

    private IEnumerable<InstalledCompatibility> FindInstalledCompatibility(ModPackage package, List<string> failed, CompatibilityCatalogSnapshot index, bool profileAdmission = false)
    {
        IReadOnlyList<CompatibilityRelease> previouslyPinned = catalog.Packages.FirstOrDefault(prior => prior.Id == package.Id)?.PinnedCompatibilityReleases ?? [];
        bool IsApplicable(CompatibilityRelease release) => (release.ProfileAdmission is not null) == profileAdmission
            && CompatibilityPackages.AppliesTo(release, package, edition, language);
        CompatibilityRelease[] offered = index.Components.Where(IsApplicable).ToArray();
        HashSet<string> allowedIds = offered.Select(release => release.Id).ToHashSet(StringComparer.Ordinal);
        IEnumerable<CompatibilityRelease> fallback = previouslyPinned.Concat(ReadRememberedCompatibility(allowedIds, index.Revision == 0))
            .Where(release => (index.Revision == 0 || allowedIds.Contains(release.Id)) && IsApplicable(release));
        var releases = offered.OrderByDescending(release => NuGetVersion.Parse(release.Latest.Version))
            .Concat(fallback.OrderByDescending(release => NuGetVersion.Parse(release.Latest.Version)))
            .DistinctBy(release => (release.Id, release.Latest.Version, release.Latest.Artifact.Sha256))
            .SelectMany(release => ModsDirectories.Select(modsDirectory => (Root: CompatibilityPackages.PathFor(modsDirectory, release), Release: release)));
        foreach (var group in releases.GroupBy(item => item.Release.Id, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            foreach ((string root, CompatibilityRelease release) in group)
            {
                InstalledCompatibility? installed = null;
                try
                {
                    if (Directory.Exists(root))
                    {
                        installed = ModPackageInstaller.ReadCompatibility(root, release);
                        if (installed is null)
                        {
                            failed.Add($"The installed compatibility receipt for '{release.Id}' does not match the pinned release.");
                        }
                    }
                }
                catch (Exception exception) when (ModPackageInstaller.IsCompatibilityStorageError(exception))
                {
                    failed.Add(exception.Message);
                }
                if (installed is not null)
                {
                    yield return installed;
                    break;
                }
            }
        }
    }

    private IEnumerable<CompatibilityRelease> ReadRememberedCompatibility(IReadOnlySet<string> allowedIds, bool cacheUnavailable)
    {
        HashSet<(string Id, string Digest)> receipts = [];
        foreach (string modsDirectory in ModsDirectories)
        {
            string root = Path.Combine(modsDirectory, CompatibilityPackages.DirectoryName);
            try
            {
                ModPackageInstaller.EnsureNoLinks(root);
                foreach (string adapter in Directory.EnumerateDirectories(root))
                {
                    string id = Path.GetFileName(adapter);
                    if (!NativeModDescriptor.IsId(id) || !cacheUnavailable && !allowedIds.Contains(id))
                    {
                        continue;
                    }
                    ModPackageInstaller.EnsureNoLinks(adapter);
                    foreach (string directory in Directory.EnumerateDirectories(adapter))
                    {
                        string digest = Path.GetFileName(directory);
                        if (OfficialModCatalog.IsDigest(digest))
                        {
                            receipts.Add((id, digest));
                        }
                    }
                }
            }
            catch (Exception exception) when (ModPackageInstaller.IsCompatibilityStorageError(exception))
            {
            }
        }
        foreach ((string id, string digest) in receipts)
        {
            if (OfficialModCatalog.ReadRememberedCompatibility(compatibilityCatalogDirectory, id, digest) is { } release)
            {
                yield return release;
            }
        }
    }

    internal void ReportCompatibilityAcquisition(string packageId, string? message)
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            if (message == compatibilityAcquisitionNotices.GetValueOrDefault(packageId))
            {
                return;
            }
            if (message is null)
            {
                compatibilityAcquisitionNotices.Remove(packageId);
            }
            else
            {
                compatibilityAcquisitionNotices[packageId] = message;
            }
            Interlocked.Increment(ref compatibilityProgressRevision);
        }
    }

    private IReadOnlyList<BehaviorModSetting> ReadCompatibilitySettings(ModPackage package)
    {
        if (package.Compatibility is not { } compatibility)
        {
            return [];
        }
        string status = compatibility.Support switch
        {
            CompatibilitySupport.Full => "Supported",
            CompatibilitySupport.FailedPreparation => "Compatibility preparation failed",
            _ => "Partial compatibility"
        };
        string? statusDetail = compatibilityAcquisitionNotices.GetValueOrDefault(package.Id) ?? compatibility.Message;
        string? version = compatibility.CompanionVersion;
        string label = version is null ? status : $"{status} · {version}";
        HashSet<string> active = (catalog.Packages.FirstOrDefault(current => current.Id == package.Id)?.Compatibility?.Features ?? [])
            .Where(feature => feature.EffectiveEnabled).Select(feature => feature.Id).ToHashSet(StringComparer.Ordinal);
        var settings = compatibility.Features.Select(feature =>
        {
            string? source = feature.Sources.Count == 0 ? null : string.Join(", ", feature.Sources.Select((location, index) =>
                index < feature.SourceHeadings.Count ? $"{feature.SourceHeadings[index]} ({location})" : location.ToString()));
            bool effective = active.Contains(feature.Id);
            string? pendingDetail = feature.ConfiguredEnabled != effective && package.RequestedEnabled ? effective ? "Currently active." : "Currently inactive." : null;
            string? evidenceConflict = feature.NoticeTranslations is { } details && feature.UnavailableReason != details["en"] ? feature.UnavailableReason : null;
            IReadOnlyDictionary<string, string> description = feature.Description.ToDictionary(
                value => value.Key, value => string.Join("\n", new[] { value.Value, feature.NoticeTranslations is { } notice ? NativeModDescriptor.TextForLanguage(notice, value.Key) : feature.IsNotice ? feature.UnavailableReason : null, evidenceConflict, source, pendingDetail }.OfType<string>().Distinct(StringComparer.Ordinal)), StringComparer.Ordinal);
            return new BehaviorModSetting(CompatibilityBehavior, feature.Id, feature.Name["en"], 0, 1, feature.DefaultEnabled ? 1 : 0, feature.ConfiguredEnabled ? 1 : 0)
            {
                Category = "Compatibility",
                Control = feature.IsNotice ? "notice" : "toggle",
                LabelTranslations = feature.Name,
                DescriptionTranslations = description,
                Description = description["en"]
            };
        });
        return [new(CompatibilityBehavior, "status/summary", label, 0, 1, 0, compatibility.Support == CompatibilitySupport.Full ? 1 : 0)
        {
            Category = "Compatibility",
            Description = statusDetail ?? label,
            Control = "toggle"
        }, .. settings];
    }

    private ModOperationResult WriteCompatibilitySettings(ModPackage package, IReadOnlyList<(string Behavior, string Parameter, int Value)> changes)
    {
        if (changes.Any(change => change.Behavior != CompatibilityBehavior || change.Value is not (0 or 1)
            || RequiredPackageReason(package.Id) is not null
            || package.Compatibility?.Features.Any(feature => feature.Id == change.Parameter && feature.UnavailableReason is null) != true))
        {
            return new(false, "This compatibility setting is unavailable.");
        }
        try
        {
            string path = ConfigurationPath(package.RootDirectory, ModFormat.Junction);
            ModPackageInstaller.EnsureNoLinks(path);
            ModConfiguration.WriteBooleans(path, changes.Select(change => (CompatibilityPreferencePrefix + change.Parameter, change.Value != 0)));
            RequestRefreshCore(DateTime.UtcNow);
            return ModOperationResult.Completed;
        }
        catch (Exception exception) when (ModPackageInstaller.IsCompatibilityStorageError(exception))
        {
            return new(false, exception.Message);
        }
    }
}
