using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using NuGet.Versioning;

namespace Memoria.FF8.Mods;

public enum CompatibilitySupport
{
    Full,
    Partial,
    FailedPreparation
}

public sealed record CompatibilityFeatureState(string Id, IReadOnlyDictionary<string, string> Name, IReadOnlyDictionary<string, string> Description, bool DefaultEnabled, bool ConfiguredEnabled, bool EffectiveEnabled, string? UnavailableReason, IReadOnlyList<JunctionHextSource> Sources)
{
    public IReadOnlyList<string> SourceHeadings { get; init; } = [];
    public bool IsNotice { get; init; }
    public bool IsReviewedEquivalent { get; init; }
    public IReadOnlyDictionary<string, string>? NoticeTranslations { get; init; }
}

public sealed record ModCompatibilityState(CompatibilitySupport Support, string? CompanionVersion, string? Message, IReadOnlyList<CompatibilityFeatureState> Features);

internal sealed record CompatibilityResource(string Path, string Sha256, IReadOnlyList<string>? AlternateSha256 = null)
{
    internal bool Matches(string? fingerprint)
    {
        return fingerprint is not null && (Sha256.Equals(fingerprint, StringComparison.OrdinalIgnoreCase)
            || AlternateSha256?.Contains(fingerprint, StringComparer.OrdinalIgnoreCase) == true);
    }
}

internal sealed record CompatibilityMount(string Contract, string Path);

internal sealed record CompatibilityDecode(string Contract, string Section)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? DocumentSha256 { get; init; }
}

internal sealed record UnusedEnemyOpcode(string DocumentSha256, [property: JsonRequired] byte Opcode);
internal sealed record CompatibilityFeature(string Id, IReadOnlyDictionary<string, string> Name, IReadOnlyDictionary<string, string> Description, IReadOnlyList<string> RequiresAll, IReadOnlyList<CompatibilityResource>? RequiresResources, IReadOnlyList<CompatibilityMount>? Mount, bool DefaultEnabled, IReadOnlyList<CompatibilityDecode>? Decode = null, IReadOnlyList<string>? Covers = null, IReadOnlyDictionary<string, string>? Notice = null, bool ReviewedEquivalent = false, IReadOnlyList<string>? SourceLibraries = null, IReadOnlyList<string>? Profiles = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UnusedEnemyOpcode? UnusedEnemyOpcode { get; init; }
}

internal sealed record CompatibilitySourceAttribution(string Source, IReadOnlyList<string> RequiresFeatures);

internal sealed record CompatibilityManifest(int SchemaVersion, string Kind, string Id, string Version, CompatibilityParent Parent, string TargetProfile, string ExecutableSha256, string FingerprintFormat, IReadOnlyList<string> RequiredCapabilities, IReadOnlyList<CompatibilitySection> Sections, IReadOnlyList<CompatibilityFeature> Features)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CompatibilityProfileAdmission? ProfileAdmission { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CompatibilitySourceAttribution>? SourceAttributions { get; init; }
}

internal sealed record InstalledCompatibility(CompatibilityRelease Release, CompatibilityManifest Manifest, NativeModDescriptor Descriptor, IReadOnlyDictionary<string, byte[]> Files)
{
    public string? ReceiptRoot { get; init; }
    internal CompatibilitySourceProfile? SourceProfile { get; init; }
    internal IReadOnlySet<string>? VerifiedLibraries { get; init; }
    internal IReadOnlyList<Guid> SubstitutedRequirements => SourceProfile?.SubstitutedRequirements ?? Release.ProfileAdmission?.SubstitutedRequirements ?? [];
}

internal static class CompatibilityPackages
{
    internal const string FingerprintFormat = "hext-rva-write-le-v1";
    internal const string ProfileAdmissionContract = "junction-profile-admission-v1";
    internal const string SourceProfilesCapability = "junction-source-profiles-v1";
    internal const string SourceLibrariesCapability = "junction-source-libraries-v1";
    internal const string UnusedEnemyOpcodeCapability = "junction-unused-enemy-opcode-v1";
    internal const string SourceAttributionCapability = "junction-source-attribution-v1";
    internal const string DirectoryName = "Compatibility";
    internal const string ManifestName = "compatibility.json";
    internal const long MaximumArtifactBytes = 16 * 1024 * 1024;
    internal const long MaximumUnpackedBytes = 32 * 1024 * 1024;
    internal const string ScanTextContract = "native-scan-text-v1";
    internal const string TripleTriadDefinitionsContract = "native-triple-triad-definitions-v1";
    internal const string TripleTriadTextContract = "native-triple-triad-text-v1";
    internal const string SeeDSalaryContract = "native-seed-salary-v1";
    internal const string PostActionHpCostContract = "native-post-action-hp-cost-v1";
    internal const string CommandSelectionContract = "native-command-selection-v1";
    internal const string AngelWingContract = "native-angel-wing-v1";
    internal const string GuardianForceContract = "native-gf-rules-v1";
    private static readonly HashSet<string> Capabilities = new(StringComparer.Ordinal)
    {
        ProfileAdmissionContract,
        SourceProfilesCapability,
        SourceLibrariesCapability,
        SourceAttributionCapability,
        UnusedEnemyOpcodeCapability,
        StartupArtworkSlides.Contract,
        NativeEffectPresentationPolicies.InnateStatusMissFeedbackCapability,
        NativeActionFormulaResources.TargetMissingHpPowerCapability,
        NativeActionFormulaResources.DamageVarianceCapability,
        NativeActionFormulaResources.BarrierChargesCapability,
        NativeMenuRuleMods.ExtendedBattleItemArrangementCapability,
        CombatFormulaResources.Contract,
        NativeGunbladeTriggerResources.Contract,
        "native-duel-chords-v1",
        "native-duel-button-bindings-v1",
        "native-guardian-boost-warning-v1",
        BattleDrawMods.FixedRollCapability,
        BattleStatusTimingMods.ClassicWaitConfigCapability,
        BattleStatusTimingMods.EnemyStatusProtectionCapability,
        NativeGameplayRules.Contract,
        NativeGameplayRules.MultiItemCapability,
        NativeGameplayRules.HealingStatCapability,
        NativeGameplayRules.LimitTurnPolicyCapability,
        NativeGameplayRules.CardProtectionCapability,
        NativeGameplayRules.TripleTriadTurnClockCapability,
        NativeGameplayRules.TripleTriadRandomLevelCapability,
        NativeGameplayRules.TargetlessActionFailureCapability,
        NativeGameplayRules.ConsumableReflectCapability,
        NativeGameplayRules.SummonItemRecoveryCapability,
        "native-battle-ai-slot-pairs-v1",
        "native-battle-model-tables-v1",
        "native-duel-sparse-links-v1",
        NativeGameplayRules.ReturnDamageRoutingCapability,
        NativeGameplayRules.PoisonElementalAffinityCapability,
        ElementalDefenseMods.Contract,
        DevourRuleMods.Contract,
        NativeGuardianBoostResources.Contract,
        BattleEnemyVariantResources.Contract,
        NativeGameplayRules.ExperienceDistributionCapability,
        NativeGameplayRules.CountedFieldItemsCapability,
        NativeMenuRuleMods.Contract,
        NativeMenuRuleMods.RefinementUnlockNotificationsCapability,
        NativeMenuRuleMods.MagazineLineSpacingCapability,
        NativeTutorialUnavailabilityMods.Contract,
        FieldScriptMods.Contract,
        BattleDrawMods.Contract,
        BattleStatusTimingMods.Contract,
        ScanTextContract,
        TripleTriadDefinitionsContract,
        TripleTriadTextContract,
        SeeDSalaryContract,
        PostActionHpCostContract,
        CommandSelectionContract,
        AngelWingContract,
        GuardianForceContract,
        JunctionEncodedResources.GuardianForceAbilityIdentityContract,
        NativeStockIdentityResources.Contract,
        DrawPointMods.Contract,
        DrawPointMods.DocumentContract,
        NativeActionFormulaResources.Contract,
        NativeActionFormulaResources.PrimaryDamageLimitContract,
        NativeActionFormulaResources.DamageStagesContract,
        NativeEnemyFixedLevelResources.Contract,
        NativeActionFormulaResources.WeaponDamageContract,
        NativeBattleCommandVariantResources.Contract,
        NativeBattleCommandVariantResources.RearFacingCapability,
        NativeBattleEffectScriptPolicies.Contract,
        NativeEffectPresentationPolicies.Contract,
        NativeEffectPresentationPolicies.EntityShatterCapability,
        NativeEffectProgramAliases.Contract,
        NativeEffectProgramAliases.HealingContract,
        NativeEffectProgramAliases.CannonSmokeContract,
        NativeEffectProgramAliases.IceWindContract,
        NativeCinematicProgramAliases.Contract,
        NativeBattleStageMotionResources.Contract,
        NativeBattlePresentationRateResources.Contract,
        NativeBattleStatusBarrierResources.Contract,
        NativeDamagePreparationResources.Contract
    };

    internal static bool TryParentRange(string? text, out string minimum, out string maximum)
    {
        minimum = maximum = "";
        Match match = Regex.Match(text ?? "", @"\A\[([0-9]{1,19}(?:\.[0-9]{1,9})?),(?:([0-9]{1,19}(?:\.[0-9]{1,9})?)\]|\))\z", RegexOptions.CultureInvariant);
        if (!match.Success || match.Groups[2].Success && RemoteModEntry.CompareRelease(match.Groups[1].Value, match.Groups[2].Value) is not <= 0)
        {
            return false;
        }
        minimum = match.Groups[1].Value;
        maximum = match.Groups[2].Value;
        return true;
    }

    internal static bool TryEngineRange(string? text, out VersionRange range)
    {
        return VersionRange.TryParse(text ?? "", out range!) && range is { MinVersion: not null, IsMinInclusive: true, Float: null };
    }

    internal static bool SameRelease(CompatibilityRelease first, CompatibilityRelease second)
    {
        return JsonSerializer.Serialize(first, OfficialModCatalog.CompatibilityJson) == JsonSerializer.Serialize(second, OfficialModCatalog.CompatibilityJson);
    }

    internal static bool AppliesTo(CompatibilityRelease release, ModPackage parent, string edition, string language)
    {
        return parent.Format == ModFormat.Junction && parent.JunctionMetadata is { Id: var id, Version: { } version } && id == release.Parent.Id
            && TryParentRange(release.Parent.VersionRange, out string minimum, out string maximum)
            && Regex.IsMatch(version, @"\A[0-9]{1,19}(?:\.[0-9]{1,9})?\z", RegexOptions.CultureInvariant)
            && RemoteModEntry.CompareRelease(version, minimum) is >= 0 && (maximum.Length == 0 || RemoteModEntry.CompareRelease(version, maximum) is <= 0)
            && OfficialModCatalog.TargetMatches(release.Target, edition, language)
            && release.TargetProfile == JunctionHext.ClassicEnglishNv
            && release.ExecutableSha256.Equals(NativeFieldRuntimeProfile.FF8EnExecutableHash, StringComparison.OrdinalIgnoreCase)
            && NuGetVersion.TryParse(EngineBuildMetadata.CompatibilityVersion, out NuGetVersion? engine)
            && TryEngineRange(release.Latest.EngineVersionRange, out VersionRange range) && range.Satisfies(engine)
            && release.RequiredCapabilities.All(Capabilities.Contains)
            && (release.ProfileAdmission is not { } admission || parent.JunctionArchiveSha256 is { } digest
                && (admission.SourceProfiles is not null ? MatchSourceProfile(admission, parent) is not null
                    : version == minimum && digest.Equals(admission.ParentArchiveSha256, StringComparison.OrdinalIgnoreCase)
                        && admission.SubstitutedRequirements!.All(parent.JunctionMetadata.RequiredMods.Contains)));
    }

    internal static CompatibilitySourceProfile? MatchSourceProfile(CompatibilityProfileAdmission admission, ModPackage parent)
    {
        if (admission.SourceProfiles is null || parent.JunctionMetadata is null || parent.JunctionHextDocuments.Any(document =>
            !document.IsComplete || document.SourceDigest is null || document.TargetProfile != JunctionHext.ClassicEnglishNv || document.Sections.Any(section => !section.IsValid)))
        {
            return null;
        }
        HashSet<string> digests = parent.JunctionHextDocuments.Select(document => document.SourceDigest!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return digests.Count != parent.JunctionHextDocuments.Count ? null : admission.SourceProfiles.SingleOrDefault(profile =>
            digests.SetEquals(profile.HextSha256) && profile.SubstitutedRequirements.All(parent.JunctionMetadata.RequiredMods.Contains));
    }

    internal static InstalledCompatibility BindSources(InstalledCompatibility installed, ModPackage parent, IReadOnlyList<JunctionReplacement> libraries)
    {
        CompatibilityProfileAdmission admission = installed.Release.ProfileAdmission!;
        if (admission.SourceProfiles is null)
        {
            return installed;
        }
        CompatibilitySourceProfile profile = MatchSourceProfile(admission, parent) ?? throw new InvalidDataException("The selected Junction patches have changed.");
        HashSet<string> verified = new(StringComparer.OrdinalIgnoreCase);
        long remaining = 128 * 1024 * 1024;
        byte[] buffer = new byte[16384];
        foreach (JunctionReplacement library in libraries)
        {
            if (!profile.LibrarySha256.TryGetValue(library.SourcePath.ToLowerInvariant(), out string? digest) || library.Length > remaining)
            {
                continue;
            }
            // LZS entries have no declared length. Bound the total decoded input for the selected profile.
            using Stream bytes = library.OpenRead();
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int count;
            while ((count = bytes.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining + 1))) > 0)
            {
                if (count > remaining)
                {
                    break;
                }
                remaining -= count;
                hash.AppendData(buffer, 0, count);
            }
            if (count != 0)
            {
                break;
            }
            if (Convert.ToHexString(hash.GetHashAndReset()).Equals(digest, StringComparison.OrdinalIgnoreCase))
            {
                verified.Add(library.SourcePath);
            }
        }
        return installed with { SourceProfile = profile, VerifiedLibraries = verified };
    }

    internal static IReadOnlyDictionary<string, JunctionHextSection> MatchSections(CompatibilityRelease release, ModPackage parent, bool includeConflictedEvidence = false)
    {
        if (parent.IsJunctionHextProfileIndeterminate(release.TargetProfile))
        {
            return new Dictionary<string, JunctionHextSection>();
        }
        HashSet<JunctionHextSection> conflicts = parent.JunctionHextConflicts
            .SelectMany(conflict => new[] { conflict.First, conflict.Second })
            .Where(owner => owner.PackageId == parent.Id)
            .Select(owner => owner.Section)
            .ToHashSet<JunctionHextSection>(ReferenceEqualityComparer.Instance);
        JunctionHextSection[] sections = parent.JunctionHextDocuments.Where(document => document.IsComplete && document.TargetProfile == release.TargetProfile)
            .SelectMany(document => document.Sections).Where(section => section.IsValid && (includeConflictedEvidence || !conflicts.Contains(section))).ToArray();
        Dictionary<string, JunctionHextSection> matches = new(StringComparer.Ordinal);
        foreach (CompatibilitySection requirement in release.Sections)
        {
            JunctionHextSection[] candidates = sections.Where(section => IsMatch(section, requirement)).Take(2).ToArray();
            if (candidates.Length == 1)
            {
                matches.Add(requirement.Id, candidates[0]);
            }
        }
        return matches;
    }

    private static bool IsMatch(JunctionHextSection section, CompatibilitySection requirement)
    {
        return string.Equals(section.WriteFingerprint, requirement.WriteFingerprint, StringComparison.OrdinalIgnoreCase)
            && string.Equals(section.DirectiveFingerprint, requirement.DirectiveFingerprint, StringComparison.OrdinalIgnoreCase)
            && section.Context.ImageBase == requirement.Context.ImageBase && section.Context.AddressOrigin == requirement.Context.AddressOrigin
            && section.Context.ProtectionRequests.SequenceEqual(requirement.Context.ProtectionRequests);
    }

    internal static string PathFor(string modsRoot, CompatibilityRelease release)
    {
        return Path.Combine(modsRoot, DirectoryName, release.Id, release.Latest.Artifact.Sha256.ToLowerInvariant());
    }

    internal static CompatibilityManifest ReadManifest(byte[] bytes, CompatibilityRelease release, IReadOnlyList<OfficialModFile> files)
    {
        if (bytes.Length > 1024 * 1024)
        {
            throw new InvalidDataException("A compatibility manifest exceeds its size limit.");
        }
        CompatibilityManifest? manifest = JsonSerializer.Deserialize<CompatibilityManifest>(bytes, OfficialModCatalog.CompatibilityJson);
        if (manifest is not { SchemaVersion: 1, Kind: "compatibility", Features: { Count: > 0 and <= 1024 } features } || manifest.Id != release.Id
            || manifest.Version != release.Latest.Version || manifest.Parent != release.Parent || manifest.TargetProfile != release.TargetProfile
            || manifest.ExecutableSha256 != release.ExecutableSha256 || manifest.FingerprintFormat != release.FingerprintFormat
            || manifest.RequiredCapabilities is null || !manifest.RequiredCapabilities.SequenceEqual(release.RequiredCapabilities)
            || JsonSerializer.Serialize(manifest.ProfileAdmission, OfficialModCatalog.CompatibilityJson) != JsonSerializer.Serialize(release.ProfileAdmission, OfficialModCatalog.CompatibilityJson)
            || JsonSerializer.Serialize(manifest.Sections, OfficialModCatalog.CompatibilityJson) != JsonSerializer.Serialize(release.Sections, OfficialModCatalog.CompatibilityJson))
        {
            throw new InvalidDataException("The compatibility manifest does not match the pinned release.");
        }

        HashSet<string> contracts = release.RequiredCapabilities.ToHashSet(StringComparer.Ordinal);
        HashSet<string> available = files.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        HashSet<string> sections = release.Sections.Select(section => section.Id).ToHashSet(StringComparer.Ordinal);
        HashSet<string> featureIds = new(StringComparer.Ordinal);
        HashSet<(string Profile, string Feature)> featureOwners = [];
        HashSet<string> usedPaths = new(StringComparer.Ordinal) { ManifestName, NativeModDescriptor.FileName };
        HashSet<string> claimedLibraries = new(StringComparer.Ordinal);
        HashSet<(string Profile, string Path)> libraryOwners = [];
        string[] profileIds = release.ProfileAdmission?.SourceProfiles?.Select(profile => profile.Id).ToArray() ?? [""];
        Dictionary<string, string> mountContracts = new(StringComparer.Ordinal);
        foreach (CompatibilityFeature feature in features)
        {
            if (feature is null || !NativeModDescriptor.IsId(feature.Id) || (feature.Profiles ?? profileIds).Any(id => !featureOwners.Add((id, feature.Id)))
                || feature.Profiles is { } profiles && (profiles.Count is 0 or > 16 || profiles.Distinct(StringComparer.Ordinal).Count() != profiles.Count
                    || profiles.Any(id => release.ProfileAdmission?.SourceProfiles?.Any(profile => profile.Id == id) != true))
                || feature.RequiresAll is null || feature.RequiresAll.Count == 0 && release.ProfileAdmission is null || feature.RequiresAll.Any(section => !sections.Contains(section))
                || feature.RequiresAll.Distinct(StringComparer.Ordinal).Count() != feature.RequiresAll.Count
                || feature.Covers is { } covers && (covers.Any(section => !feature.RequiresAll.Contains(section, StringComparer.Ordinal))
                    || covers.Distinct(StringComparer.Ordinal).Count() != covers.Count)
                || (feature.Notice is null ? feature.Mount is not { Count: > 0 } && feature.Decode is not { Count: > 0 }
                    : feature.DefaultEnabled || feature.Mount is { Count: > 0 } || feature.Decode is { Count: > 0 } || feature.Covers is { Count: > 0 })
                || feature.ReviewedEquivalent && feature.Notice is null
                || feature.UnusedEnemyOpcode is { } check && (!contracts.Contains(UnusedEnemyOpcodeCapability) || !feature.ReviewedEquivalent
                    || feature.RequiresAll.Count > 0 || feature.RequiresResources is { Count: > 0 } || feature.SourceLibraries is not null
                    || !OfficialModCatalog.IsDigest(check.DocumentSha256) || check.Opcode is 0 or > 61
                    || release.ProfileAdmission?.SourceProfiles is not { } reviewProfiles
                    || reviewProfiles.Any(source => (feature.Profiles is null || feature.Profiles.Contains(source.Id)) && !source.HextSha256.Contains(check.DocumentSha256, StringComparer.OrdinalIgnoreCase)))
                || feature.SourceLibraries is { } libraries && (release.ProfileAdmission is null || !contracts.Contains(SourceLibrariesCapability) || libraries.Count is 0 or > 64
                    || libraries.Any(path => !IsLibraryPath(path) || (feature.Profiles ?? profileIds).Any(id => !libraryOwners.Add((id, path)))))
                || feature.Mount is { } mounts && (mounts.Any(mount => mount is null || mount.Contract is DrawPointMods.DocumentContract or ProfileAdmissionContract or SourceProfilesCapability or SourceLibrariesCapability or SourceAttributionCapability or UnusedEnemyOpcodeCapability or BattleStatusTimingMods.ClassicWaitConfigCapability or BattleDrawMods.FixedRollCapability or NativeActionFormulaResources.DamageVarianceCapability || !contracts.Contains(mount.Contract) || !IsLogicalPath(mount.Path)
                    || !mount.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || mount.Path is ManifestName or NativeModDescriptor.FileName || !available.Contains(mount.Path))
                    || mounts.Distinct().Count() != mounts.Count)
                || feature.Decode is { } decoders && (decoders.Count > 8 || decoders.Any(decoder => decoder is null || !contracts.Contains(decoder.Contract)
                    || !IsDecoderContract(decoder.Contract) || !feature.RequiresAll.Contains(decoder.Section, StringComparer.Ordinal)
                    || (decoder.Contract == DrawPointMods.DocumentContract ? !OfficialModCatalog.IsDigest(decoder.DocumentSha256) : decoder.DocumentSha256 is not null))
                    || decoders.Distinct().Count() != decoders.Count)
                || feature.RequiresResources is { Count: > 64 } || feature.RequiresResources?.Any(resource => resource is null
                    || !IsLogicalPath(resource.Path) || !OfficialModCatalog.IsDigest(resource.Sha256)
                    || resource.AlternateSha256 is { } alternates && (alternates.Count > 8 || alternates.Any(value => !OfficialModCatalog.IsDigest(value) || value.Equals(resource.Sha256, StringComparison.OrdinalIgnoreCase))
                        || alternates.Distinct(StringComparer.OrdinalIgnoreCase).Count() != alternates.Count)) == true)
            {
                throw new InvalidDataException("A compatibility feature has invalid sections, selected resources or native payloads.");
            }
            featureIds.Add(feature.Id);
            ReadTranslations(feature.Name, "name");
            claimedLibraries.UnionWith(feature.SourceLibraries ?? []);
            ReadTranslations(feature.Description, "description");
            if (feature.Notice is { } notice)
            {
                ReadTranslations(notice, "notice");
            }
            foreach (CompatibilityMount mount in feature.Mount ?? [])
            {
                if (mountContracts.TryGetValue(mount.Path, out string? previous) && previous != mount.Contract)
                {
                    throw new InvalidDataException("A compatibility payload cannot be routed to multiple native contracts.");
                }
                mountContracts[mount.Path] = mount.Contract;
                usedPaths.Add(mount.Path);
            }
        }
        if (release.ProfileAdmission?.SourceProfiles is { } sources && sources.Any(source => libraryOwners.Any(owner => owner.Profile == source.Id && !source.LibrarySha256.ContainsKey(owner.Path))))
        {
            throw new InvalidDataException("A profile must pin each library used by its features.");
        }
        if (contracts.Contains(SourceAttributionCapability) != (manifest.SourceAttributions is not null) ||
            manifest.SourceAttributions is { } attributions && !ValidSourceAttributions(attributions, featureIds, claimedLibraries, release.ProfileAdmission))
        {
            throw new InvalidDataException("A compatibility source attribution requires an authenticated parent and distinct native features in the same receipt.");
        }
        if (!usedPaths.SetEquals(available))
        {
            throw new InvalidDataException("The compatibility payload includes files outside its declared feature mounts.");
        }
        return manifest;
    }

    private static bool IsDecoderContract(string contract)
    {
        return contract is AngelWingContract or DrawPointMods.Contract or DrawPointMods.DocumentContract or ScanTextContract or TripleTriadDefinitionsContract or TripleTriadTextContract or SeeDSalaryContract or NativeActionFormulaResources.Contract or NativeActionFormulaResources.DamageStagesContract or NativeActionFormulaResources.WeaponDamageContract or NativeBattleEffectScriptPolicies.Contract;
    }

    private static bool ValidSourceAttributions(IReadOnlyList<CompatibilitySourceAttribution> attributions, HashSet<string> featureIds, HashSet<string> claimedLibraries, CompatibilityProfileAdmission? admission)
    {
        if (admission is null || attributions.Count is < 1 or > 64)
        {
            return false;
        }
        HashSet<string> claimed = new(StringComparer.OrdinalIgnoreCase);
        foreach (CompatibilitySourceAttribution attribution in attributions)
        {
            if (attribution?.Source is not { Length: > 0 and <= 240 } source || !claimed.Add(source) ||
                attribution.RequiresFeatures is not { Count: > 0 and <= 64 } required || required.Any(id => !featureIds.Contains(id)) ||
                required.Distinct(StringComparer.Ordinal).Count() != required.Count)
            {
                return false;
            }
            const string loadLibrary = "LoadLibrary ";
            if (source.StartsWith(loadLibrary, StringComparison.Ordinal))
            {
                string path = source[loadLibrary.Length..];
                if (!IsLibraryPath(path) || claimedLibraries.Contains(path))
                {
                    return false;
                }
            }
            else if (source is not ("FFNx ff8_fps_limiter=2" or "FFNx use_external_sfx=true"))
            {
                return false;
            }
        }
        return true;
    }

    internal static JunctionHextDocument RequireReviewedDocument(CompatibilityDecode decoder, JunctionHextSection anchor, ModPackage parent)
    {
        if (decoder.Contract != DrawPointMods.DocumentContract || !OfficialModCatalog.IsDigest(decoder.DocumentSha256))
        {
            throw new InvalidDataException("A grouped compatibility decoder requires a valid source document fingerprint.");
        }
        JunctionHextDocument[] matches = parent.JunctionHextDocuments.Where(document => document.IsComplete &&
            string.Equals(document.SourceDigest, decoder.DocumentSha256, StringComparison.OrdinalIgnoreCase) &&
            document.Sections.Contains(anchor, ReferenceEqualityComparer.Instance)).ToArray();
        if (matches is not [var matched] || parent.JunctionHextConflicts.Any(conflict =>
            matched.Sections.Contains(conflict.First.Section, ReferenceEqualityComparer.Instance) ||
            matched.Sections.Contains(conflict.Second.Section, ReferenceEqualityComparer.Instance)))
        {
            throw new InvalidDataException("A grouped compatibility decoder requires its complete reviewed HEXT document without conflicting writes.");
        }
        return matched;
    }

    internal static (string Path, byte[] Content) DecodeReviewed(string contract, JunctionHextSection source)
    {
        return contract switch
        {
            AngelWingContract => AngelWingMods.DecodeReviewed(source),
            DrawPointMods.Contract => DrawPointMods.DecodeReviewed(source),
            NativeActionFormulaResources.Contract => DecodeReviewedActionFormula(source),
            NativeActionFormulaResources.DamageStagesContract => DecodeReviewedDamageStage(source),
            NativeActionFormulaResources.WeaponDamageContract => DecodeReviewedWeaponDamage(source),
            NativeBattleEffectScriptPolicies.Contract => DecodeReviewedEffectScript(source),
            ScanTextContract or TripleTriadDefinitionsContract or TripleTriadTextContract or SeeDSalaryContract => NativeTableMods.DecodeReviewed(contract, source),
            _ => throw new InvalidDataException($"Unsupported compatibility decoder '{contract}'.")
        };
    }

    private static (string Path, byte[] Content) DecodeReviewedDamageStage(JunctionHextSection source)
    {
        if (!source.IsValid || source.DirectiveFingerprint is not null)
        {
            throw new InvalidDataException("The damage stage decoder requires a valid reviewed write section.");
        }
        (string filename, byte[] bytes) = source.WriteFingerprint switch
        {
            "db945f9e7ddb64f572c12c310ea40959a1120dbb34709804b61dddd33773be36" => ("darkside-multiplier.json", """{"schemaVersion":1,"stage":"DarksideMultiplier","value":2}"""u8.ToArray()),
            "46b664bab59c5ba321f293526b23316fd5c5651e4a646c89777ff75185dbe508" => ("vit0-spirit.json", """{"schemaVersion":1,"stage":"Vit0SpiritShift","value":1}"""u8.ToArray()),
            "77673c07a09e55940b286a0c002f7cc821f7c31bb0d73c35ebf4f99d2c221313" => ("magic-power.json", """{"schemaVersion":1,"stage":"MagicPowerShift","value":7}"""u8.ToArray()),
            "1eb5371a400e3ced2336be8cac15f626a8496f43a95a4b4711ec43972f5fa26f" => ("shell-scale.json", """{"schemaVersion":1,"stage":"ShellScale","value":2,"multiplier":3}"""u8.ToArray()),
            "29e1cbc1963f018ef79a4369423c5ab15c434e7ead2ff1e39abecbf3ed5e8f6e" => ("protect-scale.json", """{"schemaVersion":1,"stage":"ProtectScale","value":2,"multiplier":3}"""u8.ToArray()),
            "fac850ce1388ab8325f282cbc1877610ca5e047ed623f98ec3a76df73022328b" => ("guardian-cure-power.json", """{"schemaVersion":1,"stage":"GuardianCurePower","value":10,"guardianForce":7}"""u8.ToArray()),
            _ => throw new InvalidDataException("The selected executable section has no reviewed battle damage stage mapping.")
        };
        return (NativeActionFormulaResources.DamageStagesDirectory + filename, bytes);
    }

    private static (string Path, byte[] Content) DecodeReviewedWeaponDamage(JunctionHextSection source)
    {
        if (!source.IsValid || source.DirectiveFingerprint is not null)
        {
            throw new InvalidDataException("The weapon damage decoder requires a valid reviewed write section.");
        }
        (string filename, byte[] bytes) = source.WriteFingerprint switch
        {
            "7496bca5d3e296697dc54f50dd67f49c106c674f89873800ec315af184a5990e" => ("physical-zombie-mitigation.json", """{"schemaVersion":1,"rules":{"ignorePhysicalZombieMitigation":[{"character":1,"weapon":9}]}}"""u8.ToArray()),
            "b60e36379c800049bfb39c6cff8016d88c448ce40c05c2567f622004f2cd176f" => ("trigger-power.json", """
                {"schemaVersion":1,"rules":{"triggerPower":[
                  {"equipped":{"character":0,"weapon":3},"command":251,"basePower":8,"resultPower":9},
                  {"equipped":{"character":0,"weapon":4},"command":251,"basePower":8,"resultPower":10},
                  {"equipped":{"character":0,"weapon":5},"command":251,"basePower":8,"resultPower":11},
                  {"equipped":{"character":0,"weapon":6},"command":251,"basePower":8,"resultPower":12}
                ]}}
                """u8.ToArray()),
            "ce3e38f0a45b25594457bf1bb7f02678cb972155fa4360102dd1ce8cddd90cf3" => ("physical-trigger-power.json", """
                {"schemaVersion":1,"rules":{"physicalTriggerPower":[
                  {"equipped":{"character":0,"weapon":4},"command":253,"targetEnemyType":"Beast","addPower":12},
                  {"equipped":{"character":0,"weapon":4},"command":243,"targetEnemyType":"Beast","addPower":12}
                ]}}
                """u8.ToArray()),
            "1d6627d483c041b61f2fd362467e2a57eebee0152f03a3552b9cdfeb2ccaf691" => ("physical-base-power.json", """
                {"schemaVersion":1,"rules":{"physicalBasePower":[
                  {"equipped":{"character":3,"weapon":17},"contactClass":1,"targetEnemyType":"Dragon","addPower":56},
                  {"equipped":{"character":3,"weapon":16},"contactClass":1,"targetEnemyType":"Humanoid","addPower":24},
                  {"equipped":{"character":10,"weapon":null},"contactClass":1,"targetEnemyType":"Dragon","addPower":36},
                  {"equipped":{"character":1,"weapon":9},"contactClass":1,"targetEnemyType":"Demon","addPower":16},
                  {"equipped":{"character":2,"weapon":12},"contactClass":32,"requiredTargetBattleStatus":8192,"addPower":18},
                  {"equipped":{"character":5,"weapon":26},"contactClass":1,"targetEnemyType":"Mechanical","addPower":56}
                ]}}
                """u8.ToArray()),
            "ab9262f2622b100ee701b1eaccacf1e2aa60cb0bd64c1fdad48536f4582dd191" => ("magic-base-power.json", """
                {"schemaVersion":1,"rules":{"magicBasePower":[
                  {"equipped":{"character":3,"weapon":18},"exceptCommand":15,"requiresElement":true,"addPower":8},
                  {"equipped":{"character":3,"weapon":18},"command":15,"element":1,"addPower":10},
                  {"equipped":{"character":3,"weapon":18},"command":15,"element":4,"addPower":44},
                  {"equipped":{"character":3,"weapon":18},"command":15,"element":16,"addPower":20},
                  {"equipped":{"character":3,"weapon":18},"command":15,"element":64,"addPower":20},
                  {"equipped":{"character":4,"weapon":23},"element":0,"minimumPower":10,"maximumPower":10,"addPower":2},
                  {"equipped":{"character":4,"weapon":23},"element":0,"minimumPower":11,"addPower":12},
                  {"equipped":{"character":5,"weapon":27},"command":4,"minimumPower":10,"addPower":18,"statusChance":254}
                ]}}
                """u8.ToArray()),
            _ => throw new InvalidDataException("The selected executable section has no reviewed weapon damage mapping.")
        };
        return (NativeActionFormulaResources.WeaponDamageDirectory + filename, bytes);
    }

    private static (string Path, byte[] Content) DecodeReviewedEffectScript(JunctionHextSection source)
    {
        if (!source.IsValid || source.DirectiveFingerprint is not null || source.WriteFingerprint != "55b133ab1ad6030425b25fbe3a67c4ef3d8d7ae7170687bb58454dfb4d0a527a")
        {
            throw new InvalidDataException("The selected executable section has no reviewed particle script restart.");
        }
        return (NativeBattleEffectScriptPolicies.Directory + "301.json", """{"schemaVersion":1,"effect":301,"restartOnEntry":true}"""u8.ToArray());
    }

    private static (string Path, byte[] Content) DecodeReviewedActionFormula(JunctionHextSection source)
    {
        const string reviewed = "47300f3603631c442939d041c102976cedeba9e4a702b0c57fd6401e3f2a8d77";
        if (!source.IsValid || source.DirectiveFingerprint is not null || source.WriteFingerprint != reviewed || source.Writes.Count != 6)
        {
            throw new InvalidDataException("The action formula decoder requires the complete reviewed magic damage and status removal contribution.");
        }
        return ("tables/action-formulas.json", """{"schemaVersion":1,"formulas":[{"attackType":37,"damage":"Magic","statuses":"Remove"}]}"""u8.ToArray());
    }

    private static void ReadTranslations(IReadOnlyDictionary<string, string>? values, string name)
    {
        JsonElement element = JsonSerializer.SerializeToElement(values, OfficialModCatalog.CompatibilityJson);
        NativeModDescriptor.ReadTranslations(element, name, multiline: name == "description");
    }

    internal static IReadOnlyDictionary<string, string> Translations(IReadOnlyDictionary<string, string> values)
    {
        return new ReadOnlyDictionary<string, string>(values.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal));
    }

    internal static bool IsLibraryPath(string path)
    {
        return IsLogicalPath(path) && path == path.ToLowerInvariant() && path.EndsWith(".dll", StringComparison.Ordinal);
    }

    internal static bool IsLogicalPath(string? path)
    {
        return path is { Length: > 0 and <= 240 } && !string.IsNullOrWhiteSpace(path)
            && !path.Contains(':') && !path.Contains('\\') && !path.Any(char.IsControl) && path.Split('/').All(part => part is not ("" or "." or ".."));
    }

    internal static bool CheckDigest(ReadOnlySpan<byte> content, string expected)
    {
        return Convert.ToHexString(SHA256.HashData(content)).Equals(expected, StringComparison.OrdinalIgnoreCase);
    }
}
