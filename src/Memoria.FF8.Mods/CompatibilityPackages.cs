using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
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

internal sealed record CompatibilityDecode(string Contract, string Section);

internal sealed record CompatibilityFeature(string Id, IReadOnlyDictionary<string, string> Name, IReadOnlyDictionary<string, string> Description, IReadOnlyList<string> RequiresAll, IReadOnlyList<CompatibilityResource>? RequiresResources, IReadOnlyList<CompatibilityMount>? Mount, bool DefaultEnabled, IReadOnlyList<CompatibilityDecode>? Decode = null);

internal sealed record CompatibilityManifest(int SchemaVersion, string Kind, string Id, string Version, CompatibilityParent Parent, string TargetProfile, string ExecutableSha256, string FingerprintFormat, IReadOnlyList<string> RequiredCapabilities, IReadOnlyList<CompatibilitySection> Sections, IReadOnlyList<CompatibilityFeature> Features);

internal sealed record InstalledCompatibility(CompatibilityRelease Release, CompatibilityManifest Manifest, NativeModDescriptor Descriptor, IReadOnlyDictionary<string, byte[]> Files);

internal static class CompatibilityPackages
{
    internal const string FingerprintFormat = "hext-rva-write-le-v1";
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
        NativeGameplayRules.Contract,
        BattleDrawMods.Contract,
        ScanTextContract,
        TripleTriadDefinitionsContract,
        TripleTriadTextContract,
        SeeDSalaryContract,
        PostActionHpCostContract,
        CommandSelectionContract,
        AngelWingContract,
        GuardianForceContract,
        DrawPointMods.Contract
    };

    internal static bool TryParentRange(string? text, out string minimum, out string maximum)
    {
        minimum = maximum = "";
        Match match = Regex.Match(text ?? "", @"\A\[([0-9]{1,19}(?:\.[0-9]{1,9})?),([0-9]{1,19}(?:\.[0-9]{1,9})?)\]\z", RegexOptions.CultureInvariant);
        if (!match.Success || RemoteModEntry.CompareRelease(match.Groups[1].Value, match.Groups[2].Value) is not <= 0)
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
            && RemoteModEntry.CompareRelease(version, minimum) is >= 0 && RemoteModEntry.CompareRelease(version, maximum) is <= 0
            && OfficialModCatalog.TargetMatches(release.Target, edition, language)
            && release.TargetProfile == JunctionHext.ClassicEnglishNv
            && release.ExecutableSha256.Equals(NativeFieldRuntimeProfile.FF8EnExecutableHash, StringComparison.OrdinalIgnoreCase)
            && NuGetVersion.TryParse(EngineBuildMetadata.CompatibilityVersion, out NuGetVersion? engine)
            && TryEngineRange(release.Latest.EngineVersionRange, out VersionRange range) && range.Satisfies(engine)
            && release.RequiredCapabilities.All(Capabilities.Contains);
    }

    internal static IReadOnlyDictionary<string, JunctionHextSection> MatchSections(CompatibilityRelease release, ModPackage parent)
    {
        if (parent.JunctionHextIndeterminateProfiles.Contains(release.TargetProfile))
        {
            return new Dictionary<string, JunctionHextSection>();
        }
        HashSet<JunctionHextSection> conflicts = parent.JunctionHextConflicts
            .SelectMany(conflict => new[] { conflict.First, conflict.Second })
            .Where(owner => owner.PackageId == parent.Id)
            .Select(owner => owner.Section)
            .ToHashSet<JunctionHextSection>(ReferenceEqualityComparer.Instance);
        JunctionHextSection[] sections = parent.JunctionHextDocuments.Where(document => document.IsComplete && document.TargetProfile == release.TargetProfile)
            .SelectMany(document => document.Sections).Where(section => section.IsValid && !conflicts.Contains(section)).ToArray();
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
            || JsonSerializer.Serialize(manifest.Sections, OfficialModCatalog.CompatibilityJson) != JsonSerializer.Serialize(release.Sections, OfficialModCatalog.CompatibilityJson))
        {
            throw new InvalidDataException("The compatibility manifest does not match the pinned release.");
        }

        HashSet<string> contracts = release.RequiredCapabilities.ToHashSet(StringComparer.Ordinal);
        HashSet<string> available = files.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        HashSet<string> sections = release.Sections.Select(section => section.Id).ToHashSet(StringComparer.Ordinal);
        HashSet<string> featureIds = new(StringComparer.Ordinal);
        HashSet<string> usedPaths = new(StringComparer.Ordinal) { ManifestName, NativeModDescriptor.FileName };
        Dictionary<string, string> mountContracts = new(StringComparer.Ordinal);
        foreach (CompatibilityFeature feature in features)
        {
            if (feature is null || !NativeModDescriptor.IsId(feature.Id) || !featureIds.Add(feature.Id)
                || feature.RequiresAll is not { Count: > 0 } || feature.RequiresAll.Any(section => !sections.Contains(section))
                || feature.RequiresAll.Distinct(StringComparer.Ordinal).Count() != feature.RequiresAll.Count
                || (feature.Mount is not { Count: > 0 } && feature.Decode is not { Count: > 0 })
                || feature.Mount is { } mounts && (mounts.Any(mount => mount is null || !contracts.Contains(mount.Contract) || !IsLogicalPath(mount.Path)
                    || !mount.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || mount.Path is ManifestName or NativeModDescriptor.FileName || !available.Contains(mount.Path))
                    || mounts.Distinct().Count() != mounts.Count)
                || feature.Decode is { } decoders && (decoders.Count > 8 || decoders.Any(decoder => decoder is null || !contracts.Contains(decoder.Contract)
                    || !IsDecoderContract(decoder.Contract) || !feature.RequiresAll.Contains(decoder.Section, StringComparer.Ordinal))
                    || decoders.Distinct().Count() != decoders.Count)
                || feature.RequiresResources is { Count: > 64 } || feature.RequiresResources?.Any(resource => resource is null
                    || !IsLogicalPath(resource.Path) || !OfficialModCatalog.IsDigest(resource.Sha256)
                    || resource.AlternateSha256 is { } alternates && (alternates.Count > 8 || alternates.Any(value => !OfficialModCatalog.IsDigest(value) || value.Equals(resource.Sha256, StringComparison.OrdinalIgnoreCase))
                        || alternates.Distinct(StringComparer.OrdinalIgnoreCase).Count() != alternates.Count)) == true)
            {
                throw new InvalidDataException("A compatibility feature has invalid sections, selected resources or native payloads.");
            }
            ReadTranslations(feature.Name, "name");
            ReadTranslations(feature.Description, "description");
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
        if (!usedPaths.SetEquals(available))
        {
            throw new InvalidDataException("The compatibility payload includes files outside its declared feature mounts.");
        }
        return manifest;
    }

    private static bool IsDecoderContract(string contract)
    {
        return contract is DrawPointMods.Contract or ScanTextContract or TripleTriadDefinitionsContract or TripleTriadTextContract or SeeDSalaryContract;
    }

    internal static (string Path, byte[] Content) DecodeReviewed(string contract, JunctionHextSection source)
    {
        return contract switch
        {
            DrawPointMods.Contract => DrawPointMods.DecodeReviewed(source),
            ScanTextContract or TripleTriadDefinitionsContract or TripleTriadTextContract or SeeDSalaryContract => NativeTableMods.DecodeReviewed(contract, source),
            _ => throw new InvalidDataException($"Unsupported compatibility decoder '{contract}'.")
        };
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

    internal static bool IsLogicalPath(string? path)
    {
        return path is { Length: > 0 and <= 240 } && path == ModCatalogSnapshot.NormalizePath(path)
            && !path.Contains(':') && !path.Any(char.IsControl) && path.Split('/').All(part => part is not ("" or "." or ".."));
    }

    internal static bool CheckDigest(ReadOnlySpan<byte> content, string expected)
    {
        return Convert.ToHexString(SHA256.HashData(content)).Equals(expected, StringComparison.OrdinalIgnoreCase);
    }
}
