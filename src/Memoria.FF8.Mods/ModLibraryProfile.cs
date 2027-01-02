using System.Security.Cryptography;
using System.Text;
using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

public static class ModLibraryProfile
{
    public const string Ff9Edition = "FFIX";
    public const string Ff7Edition = "FFVII";

    public static string Identity(string root, string gameDirectory, string edition, string language)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root + "\0" + Path.GetFullPath(gameDirectory) + "\0" + edition + "\0" + language)))[..16].ToLowerInvariant();
    }

    public static ModPackageInstaller CreateInstaller(string root, string gameDirectory, string edition, string language, bool junctionSupported, string preferenceRoot)
    {
        string profile = $"{edition}/{language}/{Identity(root, gameDirectory, edition, language)}";
        return new(ModPackageInstaller.StateDirectoryFor(root), root, profile, junctionSupported, preferenceRoot: preferenceRoot)
        {
            JunctionReceiptProfiles = edition is "Classic" or "Remastered"
                ? GameResourceLanguages.Supported.Select(locale => $"{edition}/{locale}/{Identity(root, gameDirectory, edition, locale)}").ToHashSet(StringComparer.Ordinal)
                : null
        };
    }

    public static HashSet<string> AcceptedPackages(ModServiceView view, string root)
    {
        return view.Packages
            .Where(package => !package.Package.RequestedEnabled || package.CommittedStatus == ModEffectiveStatus.JunctionCompatibilityBlocked || package.CommittedStatus == ModEffectiveStatus.Active && !package.NeedsAttention)
            .Where(package => !package.Package.Format.IsCatalogPackage() || !package.Package.Id.StartsWith(package.Package.Format + "/managed-", StringComparison.OrdinalIgnoreCase) || ApplicationInstallation.ModPathComparer.Equals(Path.GetFullPath(package.Package.RootDirectory), Path.GetFullPath(Path.Combine(root, package.Package.Id.Replace('/', Path.DirectorySeparatorChar)))))
            .Select(package => package.Package.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static string? OfficialDownloadsDirectory(string legacyRoot, ApplicationPaths paths)
    {
        if (Path.GetDirectoryName(legacyRoot) is null)
        {
            return null;
        }
        string state = ModPackageInstaller.StateDirectoryFor(legacyRoot);
        string legacy = Path.Combine(state, "official-downloads");
        return Directory.Exists(legacy) ? legacy : Path.Combine(paths.Cache, "mod-library", Path.GetFileName(state), "official-downloads");
    }
}
