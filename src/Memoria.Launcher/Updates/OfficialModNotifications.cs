using System.Security.Cryptography;
using System.Text;
using Memoria.FF8.Mods;
using NuGet.Versioning;

namespace Memoria.Launcher;

internal sealed record OfficialModNotice(OfficialModComponent Component, ModPackageInstallResult? Installation, OfficialModCompatibilityIssue? Compatibility, string? AcknowledgementKey, bool Reviewed)
{
    public string Describe()
    {
        OfficialModRelease? latest = Component.Latest;
        string installed = Installation switch
        {
            { RestartRequired: true } => Ui.Get("Updates.OfficialStaged", Installation.Version),
            { Installed: true, Version.Length: 0 } => Ui.Get("Updates.OfficialLegacy"),
            { Installed: true } => Ui.Get("Updates.OfficialInstalled", Installation.Version),
            { Error: not null } => Ui.Get("Updates.OfficialAttention", Installation.Error),
            _ => Ui.Get("Updates.OfficialNotInstalled")
        };
        string available = latest is null ? Ui.Get("Updates.OfficialNoRelease") : Ui.Get("Updates.OfficialLatest", latest.Version, FormatSize(latest.Artifact.Size));
        string target = Compatibility is { } reason
            ? DescribeCompatibility(reason)
            : Ui.Get(latest is null ? "Updates.OfficialSupportsTarget" : "Updates.OfficialSupportsEngine");
        return $"{Component.Name}\n{installed} · {available}\n{target}\n{Component.Description}" + (string.IsNullOrWhiteSpace(latest?.ReleaseNotes) ? "" : $"\n{latest.ReleaseNotes}");
    }

    internal static string DescribeCompatibility(OfficialModCompatibilityIssue issue)
    {
        return issue.Kind switch
        {
            OfficialModCompatibilityKind.WrongTarget => Ui.Get("Updates.OfficialWrongTarget"),
            OfficialModCompatibilityKind.UnknownEngineVersion => Ui.Get("Updates.OfficialUnknownEngine"),
            OfficialModCompatibilityKind.RequiresNewerEngine => Ui.Get("Updates.OfficialRequires", issue.MinimumEngineVersion),
            _ => throw new ArgumentOutOfRangeException(nameof(issue))
        };
    }

    private static string FormatSize(long bytes)
    {
        return bytes switch
        {
            < 1024 => Ui.Get("Updates.OfficialBytes", bytes),
            < 1048576 => Ui.Get("Updates.OfficialKib", bytes / 1024d),
            _ => Ui.Get("Updates.OfficialMib", bytes / 1048576d)
        };
    }
}

internal sealed record OfficialModNotifications(string? Error, string ProfileStateDirectory, IReadOnlyList<OfficialModNotice> Notices)
{
    public string Summary
    {
        get
        {
            List<string> summaries = [];
            if (Error is not null)
            {
                summaries.Add(Ui.Get("Updates.OfficialCached"));
            }
            OfficialModNotice[] pending = Notices.Where(notice => notice is { AcknowledgementKey: not null, Reviewed: false }).ToArray();
            int updates = pending.Count(notice => notice.Installation is not null && notice.Compatibility is null);
            int added = pending.Count(notice => notice.Installation is null && notice.Compatibility is null);
            if (updates > 0)
            {
                summaries.Add(updates == 1 ? Ui.Get("Updates.OfficialOneUpdate") : Ui.Get("Updates.OfficialUpdates", updates));
            }
            if (added > 0)
            {
                summaries.Add(added == 1 ? Ui.Get("Updates.OfficialOneNew") : Ui.Get("Updates.OfficialNew", added));
            }
            foreach (var blocked in pending.Where(notice => notice.Compatibility is not null).GroupBy(notice => (HasInstallation: notice.Installation is not null, Reason: notice.Compatibility!)))
            {
                int count = blocked.Count();
                summaries.Add(DescribeBlocked(blocked.Key.HasInstallation, count, blocked.Key.Reason));
            }
            if (summaries.Count != 0)
            {
                return string.Join(" · ", summaries);
            }
            return Notices.Any(notice => notice.Reviewed) ? Ui.Get("Updates.OfficialReviewed") : Ui.Get("Updates.OfficialCurrent");
        }
    }

    private static string DescribeBlocked(bool hasInstallation, int count, OfficialModCompatibilityIssue reason)
    {
        if (reason is { Kind: OfficialModCompatibilityKind.RequiresNewerEngine, MinimumEngineVersion: { } minimum })
        {
            if (count == 1)
            {
                return Ui.Get(hasInstallation ? "Updates.OfficialOneUpdateRequires" : "Updates.OfficialOneNewRequires", minimum);
            }
            return Ui.Get(hasInstallation ? "Updates.OfficialUpdatesRequire" : "Updates.OfficialNewRequire", count, minimum);
        }

        string description = OfficialModNotice.DescribeCompatibility(reason);
        if (count == 1)
        {
            return Ui.Get(hasInstallation ? "Updates.OfficialOneUpdateBlocked" : "Updates.OfficialOneNewBlocked", description);
        }
        return Ui.Get(hasInstallation ? "Updates.OfficialUpdatesBlocked" : "Updates.OfficialNewBlocked", count, description);
    }

    public static OfficialModNotifications Create(OfficialCatalogSnapshot catalog, string profileStateDirectory, string? engineVersion, string edition, string language, IReadOnlyDictionary<string, ModPackageInstallResult> installed)
    {
        IEnumerable<OfficialModComponent> localOnly = installed.Values.Select(installation => installation.Official).OfType<OfficialModComponent>().Select(component => component with { Latest = null });
        IEnumerable<OfficialModComponent> components = catalog.Components.Concat(localOnly);
        if (edition == ModLibraryProfile.Ff7Edition)
        {
            ModCatalogScope scope = new(ModCatalogGame.Ff7, null);
            components = components.Where(scope.Includes);
        }
        var installations = installed.Values.ToLookup(installation => installation.Official?.CatalogId);
        OfficialModNotice[] notices = components.Where(component => !component.IsLanguageDependency && component.LanguageOffers?.Count is not > 0).DistinctBy(component => component.CatalogId).Select(component =>
        {
            ModPackageInstallResult? installation = installations[component.CatalogId].FirstOrDefault();
            OfficialModCompatibilityIssue? compatibility = OfficialModCatalog.CheckCompatibility(component, engineVersion, edition, language);
            string? key = null;
            if (component.Latest is { } latest && OfficialModCatalog.TargetMatches(component, edition, language))
            {
                if (installation is null)
                {
                    key = Digest(OfficialModCatalog.SourceId, component.Id, "new");
                }
                else if (NuGetVersion.TryParse(installation.Version, out NuGetVersion? current) && NuGetVersion.TryParse(latest.Version, out NuGetVersion? candidate) && VersionComparer.VersionRelease.Compare(candidate, current) > 0)
                {
                    key = Digest(OfficialModCatalog.SourceId, component.Id, "update", candidate.ToNormalizedString().ToLowerInvariant());
                }
            }
            return new OfficialModNotice(component, installation, compatibility, key, key is not null && File.Exists(Path.Combine(profileStateDirectory, key)));
        }).OrderBy(notice => notice.Component.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return new(catalog.Error, profileStateDirectory, Array.AsReadOnly(notices));
    }

    public static string StateDirectory(string configuration, string modsRoot, string gameDirectory, string edition, string language)
    {
        string profile = Digest(IdentityPath(modsRoot), IdentityPath(gameDirectory), edition, language);
        return Path.Combine(configuration, "official-mod-notifications", profile);
    }

    public OfficialModNotifications Acknowledge()
    {
        Directory.CreateDirectory(ProfileStateDirectory);
        foreach (OfficialModNotice notice in Notices.Where(notice => notice is { AcknowledgementKey: not null, Reviewed: false }))
        {
            using FileStream marker = new(Path.Combine(ProfileStateDirectory, notice.AcknowledgementKey!), FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
        }
        return this with { Notices = Array.AsReadOnly(Notices.Select(notice => notice with { Reviewed = notice.AcknowledgementKey is not null }).ToArray()) };
    }

    private static string IdentityPath(string path)
    {
        string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return OperatingSystem.IsWindows() ? normalized.ToUpperInvariant() : normalized;
    }

    private static string Digest(params string[] values) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', values))));
}
