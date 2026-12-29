using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

/// <summary>FFVII keeps the selected native resources and stores translation preferences independently of FFVIII.</summary>
public static class Ff7LanguageSelection
{
    public static bool IsTranslation(ModPackage package)
    {
        return package.HasFf7Localization && !package.HasLocalization;
    }

    internal static bool Matches(ModPackage package, GameLanguageOffer offer)
    {
        return IsTranslation(package) && offer.Profile is { Edition: ModLibraryProfile.Ff7Edition } profile
            && string.Equals(package.Ff7SourceLanguage, profile.ResourceLanguage, StringComparison.OrdinalIgnoreCase)
            && LanguagePackages.DisplayTag(package.Ff7TargetLanguage) == offer.DisplayTag
            && GameLanguageInventory.ProviderIdentity(package, null) == offer.Id;
    }

    public static GameLanguageInventory CreateInventory(string language, IModService mods, ModLibrarySnapshot? library)
    {
        GameLanguageProfile profile = new(ModLibraryProfile.Ff7Edition, language);
        return GameLanguageInventory.Create([profile], profile, mods.InstalledPackages, [], library?.LanguageEntries ?? []);
    }

    public static bool IsCurrent(GameLanguageOffer offer, IModService mods)
    {
        if (offer.Profile is not { Edition: ModLibraryProfile.Ff7Edition } profile)
        {
            return false;
        }
        ModCatalogSnapshot catalog = mods.Catalog;
        bool Active(ModPackage package)
        {
            return IsTranslation(package) && package.Status == ModEffectiveStatus.Active
                && string.Equals(package.Ff7SourceLanguage, profile.ResourceLanguage, StringComparison.OrdinalIgnoreCase)
                && catalog.HasFf7Translation(package.Id);
        }
        return offer.IsOriginal ? !catalog.Packages.Any(Active) : catalog.Packages.Any(package => package.Id == offer.InstalledPackage?.Id && Active(package));
    }

    public static void Apply(ModRuntime runtime, GameLanguageOffer offer, string? packageId)
    {
        if (offer.Profile?.Edition != ModLibraryProfile.Ff7Edition)
        {
            throw new InvalidOperationException("An FFVII language profile is required.");
        }
        using LanguageSelectionChange change = runtime.StageLanguageSelection(offer, packageId, null);
        // The watcher may report our own preference write between preparation and publication.
        while (true)
        {
            bool prepared = runtime.PreparePending(force: true);
            if (!runtime.PendingFf7LanguageMatches(packageId))
            {
                break;
            }
            if (!prepared || runtime.CommitPending(out bool superseded))
            {
                change.Commit();
                return;
            }
            if (!superseded)
            {
                break;
            }
        }
        throw new InvalidOperationException(runtime.View.Diagnostics.FirstOrDefault(diagnostic => diagnostic.PackageId == packageId)?.Message ?? "The FFVII translation could not be activated.");
    }
}
