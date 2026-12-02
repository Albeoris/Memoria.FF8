using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

/// <summary>Engine behavior described by an individually reviewed external payload.</summary>
public enum JunctionBehavior
{
    SkipPublisherMovie,
    SkipSquareLogo,
    SkipCreditsPause,
    SkipCreditsImages,
    // Informational: immediate manual skipping is intrinsic and cannot be disabled.
    InstantManualSkip,
    SaveAnywhere,
    DreamJunctionCarry
}

public static partial class JunctionModImporter
{
    private const string ReviewedGroupFormat = "hext-complete-section-group-v1";
    private sealed record ReviewedCompatibilityManifest(int SchemaVersion, string TargetProfile, string ExecutableSha256, string GroupFormat, IReadOnlyList<ReviewedJunctionPayload> Reviews);
    private sealed record ReviewedJunctionPayload(string SectionGroupSha256, string ReviewedSourceSha256, JunctionBehavior? Behavior, IReadOnlyList<JunctionGameplayOverride>? Tuning, string? Denial)
    {
        [JsonIgnore]
        public bool Intrinsic => Behavior is JunctionBehavior.InstantManualSkip or JunctionBehavior.SaveAnywhere or JunctionBehavior.DreamJunctionCarry;
    }

    private static readonly IReadOnlyDictionary<string, ReviewedJunctionPayload> ReviewedBehaviors = ReadReviewedCompatibilityManifest();

    private static IReadOnlyDictionary<string, ReviewedJunctionPayload> ReadReviewedCompatibilityManifest()
    {
        using Stream data = typeof(JunctionModImporter).Assembly.GetManifestResourceStream("Memoria.Compatibility.ReviewedJunction")
            ?? throw new InvalidDataException("The bundled Junction compatibility manifest is missing.");
        JsonSerializerOptions json = new(OfficialModCatalog.CompatibilityJson)
        {
            Converters =
            {
                new JsonStringEnumConverter<JunctionBehavior>(allowIntegerValues: false),
                new JsonStringEnumConverter<JunctionGameplaySetting>(allowIntegerValues: false)
            }
        };
        ReviewedCompatibilityManifest? manifest = JsonSerializer.Deserialize<ReviewedCompatibilityManifest>(data, json);
        if (manifest is not { SchemaVersion: 1, GroupFormat: ReviewedGroupFormat, TargetProfile: JunctionHext.ClassicEnglishNv, Reviews.Count: > 0 }
            || !NativeFieldRuntimeProfile.FF8EnExecutableHash.Equals(manifest.ExecutableSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The bundled Junction compatibility manifest names an unsupported source profile or format.");
        }

        Dictionary<string, ReviewedJunctionPayload> groups = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> reviewedSource = new(StringComparer.OrdinalIgnoreCase);
        foreach (ReviewedJunctionPayload review in manifest.Reviews)
        {
            int operations = (review.Behavior is null ? 0 : 1) + (review.Tuning is { Count: > 0 } ? 1 : 0) + (review.Denial is null ? 0 : 1);
            if (operations != 1 || !OfficialModCatalog.IsDigest(review.SectionGroupSha256) || !OfficialModCatalog.IsDigest(review.ReviewedSourceSha256)
                || !reviewedSource.Add(review.ReviewedSourceSha256))
            {
                throw new InvalidDataException("The bundled Junction compatibility manifest contains invalid or duplicate review data.");
            }
            if (groups.TryGetValue(review.SectionGroupSha256, out ReviewedJunctionPayload? prior)
                && (prior.Behavior != review.Behavior || prior.Denial != review.Denial || !(prior.Tuning ?? []).SequenceEqual(review.Tuning ?? [])))
            {
                throw new InvalidDataException("Equivalent reviewed section groups must declare the same native operation.");
            }
            groups.TryAdd(review.SectionGroupSha256, review);
        }
        return groups;
    }

    private static ReviewedJunctionPayload? MatchReviewedGroup(JunctionHextDocument document)
    {
        if (document.TargetProfile != JunctionHext.ClassicEnglishNv || !document.IsComplete || document.Sections.Count == 0 || document.Sections.Any(section => !section.IsValid))
        {
            return null;
        }
        StringBuilder canonical = new();
        canonical.Append(document.TargetProfile).Append('\n');
        foreach (JunctionHextSection section in document.Sections)
        {
            canonical.Append(section.WriteFingerprint ?? "-").Append('|').Append(section.DirectiveFingerprint ?? "-").Append('|')
                .Append(section.Context.ImageBase.ToString("X8", CultureInfo.InvariantCulture)).Append('|')
                .Append(section.Context.AddressOrigin.ToString("X8", CultureInfo.InvariantCulture));
            foreach (JunctionHextProtection request in section.Context.ProtectionRequests)
            {
                canonical.Append('|').Append(request.Address.ToString("X8", CultureInfo.InvariantCulture)).Append(':')
                    .Append(request.Length.ToString("X8", CultureInfo.InvariantCulture));
            }
            canonical.Append('\n');
        }
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())));
        return ReviewedBehaviors.GetValueOrDefault(digest);
    }

    private static Dictionary<string, ReviewedJunctionPayload> ReadReviewedBehaviors(IReadOnlyList<JunctionReplacement> files, Func<JunctionReplacement, bool> isSelected, Dictionary<string, JunctionHextDocument> documents)
    {
        Dictionary<string, ReviewedJunctionPayload> reviewed = new(StringComparer.OrdinalIgnoreCase);
        const int fileLimit = 128;
        const int packageByteLimit = 8 * 1024 * 1024;
        int scannedFiles = 0;
        long scannedBytes = 0;
        bool reportedLimit = false;
        foreach (JunctionReplacement file in files.OrderByDescending(isSelected))
        {
            string[] parts = file.SourcePath.Split('/');
            string extension = Path.GetExtension(file.SourcePath);
            bool supportedExtension = extension.Equals(".hext", StringComparison.OrdinalIgnoreCase) || extension.Equals(".txt", StringComparison.OrdinalIgnoreCase);
            bool hext = IsHextPayload(file.SourcePath);
            if (!hext)
            {
                if (CodeExtensions.Contains(extension))
                {
                    throw new NotSupportedException($"Junction executable content is unsupported: {file.SourcePath}.");
                }
                continue;
            }
            if (parts.Length < 4 || !parts[^4].Equals("hext", StringComparison.OrdinalIgnoreCase) || !parts[^3].Equals("ff8", StringComparison.OrdinalIgnoreCase) || !parts[^2].Equals("en_nv", StringComparison.OrdinalIgnoreCase) || !supportedExtension)
            {
                throw new NotSupportedException($"Junction HEXT requires individual review for this target profile: {file.SourcePath}.");
            }
            bool selected = isSelected(file);
            if (scannedFiles == fileLimit || scannedBytes >= packageByteLimit)
            {
                if (selected && !reportedLimit)
                {
                    documents.Add(file.SourcePath, UnreadHext(file, "junction-hext-limit", "The package exceeds the HEXT discovery limit."));
                    reportedLimit = true;
                }
                continue;
            }
            scannedFiles++;
            JunctionHextDocument document = ReadHext(file);
            scannedBytes += document.Length;
            bool intrinsic = false;
            if (MatchReviewedGroup(document) is { } behavior)
            {
                reviewed.Add(file.SourcePath, behavior);
                intrinsic = behavior.Intrinsic;
            }
            if (selected || intrinsic)
            {
                documents.Add(file.SourcePath, document);
            }
        }
        return reviewed;
    }

    private static bool IsHextPayload(string path)
    {
        return path.StartsWith("hext/", StringComparison.OrdinalIgnoreCase) || path.Contains("/hext/", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".hext", StringComparison.OrdinalIgnoreCase);
    }

    private static JunctionHextDocument ReadHext(JunctionReplacement file)
    {
        if (file.Length > JunctionHext.MaximumFileBytes)
        {
            return UnreadHext(file, "junction-hext-limit", $"HEXT source exceeds the {JunctionHext.MaximumFileBytes}-byte limit.");
        }
        try
        {
            using Stream stream = file.OpenRead();
            return JunctionHext.Read(stream, file.SourcePath);
        }
        catch (IOException exception)
        {
            return UnreadHext(file, "junction-hext-read", exception.Message);
        }
    }

    private static JunctionHextDocument UnreadHext(JunctionReplacement file, string code, string message)
    {
        return new(file.SourcePath, JunctionHext.ClassicEnglishNv, file.Length ?? 0, null, [], [new(code, message, new(file.SourcePath, 1, 1))], false);
    }

    private static JunctionManifestMetadata ApplyReviewedBehaviors(JunctionManifestMetadata metadata, IReadOnlyDictionary<string, JunctionHextDocument> documents,
        IReadOnlyDictionary<string, ReviewedJunctionPayload> reviewed, JunctionHextAnalysis analysis, string packageId)
    {
        HashSet<JunctionBehavior> behaviors = [];
        Dictionary<JunctionGameplaySetting, decimal> gameplay = [];
        List<JunctionHextSection> reviewedSections = [];
        HashSet<string> conflicted = analysis.Conflicts.SelectMany(conflict => new[] { conflict.First, conflict.Second })
            .Where(owner => owner.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase))
            .Select(owner => owner.Document.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (JunctionHextDocument document in documents.Values)
        {
            if (!reviewed.TryGetValue(document.SourcePath, out ReviewedJunctionPayload? payload) || payload.Denial is not null)
            {
                continue;
            }
            if (payload.Behavior == JunctionBehavior.InstantManualSkip)
            {
                // Manual startup skipping is an intrinsic engine capability.
                behaviors.Add(JunctionBehavior.InstantManualSkip);
                if (!conflicted.Contains(document.SourcePath) && !analysis.IndeterminateProfiles.Contains(document.TargetProfile))
                {
                    reviewedSections.AddRange(document.Sections);
                }
                continue;
            }
            if (!document.IsComplete || document.Sections.Any(section => !section.IsValid) || analysis.IndeterminateProfiles.Contains(document.TargetProfile) || conflicted.Contains(document.SourcePath))
            {
                continue;
            }
            if (payload.Behavior is JunctionBehavior behavior)
            {
                behaviors.Add(behavior);
            }
            reviewedSections.AddRange(document.Sections);
            foreach (JunctionGameplayOverride setting in payload.Tuning ?? [])
            {
                if (gameplay.TryGetValue(setting.Setting, out decimal previous) && previous != setting.Value)
                {
                    throw new InvalidDataException($"Conflicting active Junction gameplay setting: {setting.Setting}.");
                }
                gameplay[setting.Setting] = setting.Value;
            }
        }
        return metadata with
        {
            Behaviors = Array.AsReadOnly(behaviors.Order().ToArray()),
            GameplayOverrides = Array.AsReadOnly(gameplay.OrderBy(pair => pair.Key).Select(pair => new JunctionGameplayOverride(pair.Key, pair.Value)).ToArray()),
            ReviewedHextSections = reviewedSections.AsReadOnly()
        };
    }

    private static IReadOnlyDictionary<string, int> ExcludeIntrinsicOptions(XElement root, IReadOnlyList<JunctionReplacement> files, IReadOnlyDictionary<string, ReviewedJunctionPayload> reviewed, Dictionary<string, int> options, JunctionManifestMetadata metadata)
    {
        HashSet<string> intrinsic = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> other = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement folder in root.Elements("ModFolder"))
        {
            string prefix = NormalizePath(RequiredAttribute(folder, "Folder")) + "/";
            JunctionReplacement[] contents = files.Where(file => file.SourcePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
            bool intrinsicOnly = contents.Length > 0 && contents.All(file => reviewed.TryGetValue(file.SourcePath, out ReviewedJunctionPayload? behavior) && behavior.Intrinsic);
            IEnumerable<string> conditions = folder.Descendants("Option").Select(element => element.Value);
            if (folder.Attribute("ActiveWhen") is XAttribute attribute)
            {
                conditions = conditions.Append(attribute.Value);
            }
            foreach (string condition in conditions)
            {
                System.Text.RegularExpressions.Match match = OptionCondition().Match(condition);
                if (match.Success)
                {
                    (intrinsicOnly ? intrinsic : other).Add(match.Groups[1].Value);
                }
            }
        }
        foreach (XAttribute attribute in root.Elements("FFNxConfig").Elements().Attributes())
        {
            other.Add(attribute.Name.LocalName);
        }
        foreach (JunctionSettingConstraint constraint in metadata.SettingConstraints)
        {
            if (constraint.MyId is string myId)
            {
                other.Add(myId);
            }
            if (constraint.ModId == metadata.Id)
            {
                other.Add(constraint.TheirId);
            }
        }
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(options.Where(pair => !intrinsic.Contains(pair.Key) || other.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase));
    }
}
