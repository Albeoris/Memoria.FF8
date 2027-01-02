namespace Memoria.FF8.Mods;

public enum ModCatalogGame
{
    Ff8,
    Ff7,
    Ff9,
    CrossWorld
}

/// <summary>Filters the shared library for a particular game without changing installation or transfer ownership.</summary>
public sealed class ModCatalogScope(ModCatalogGame game, string? targetProfile)
{
    private readonly string[]? profile = targetProfile?.Split('/', 3);
    public ModCatalogGame Game { get; } = game;
    private bool IncludesFf7 => Game is ModCatalogGame.Ff7 or ModCatalogGame.CrossWorld;
    private bool IncludesFf8 => Game is ModCatalogGame.Ff8 or ModCatalogGame.CrossWorld;

    public bool Includes(ModFormat format) => format switch
    {
        ModFormat.SeventhHeaven => IncludesFf7,
        ModFormat.MemoriaIX => Game == ModCatalogGame.Ff9,
        ModFormat.Memoria => IncludesFf7 || IncludesFf8,
        _ => IncludesFf8
    };

    public bool Includes(OfficialModComponent component)
    {
        if (OfficialModCatalog.IsFf7Component(component))
        {
            return IncludesFf7 && (profile is not [ModLibraryProfile.Ff7Edition, var language, ..] || OfficialModCatalog.TargetMatches(component, ModLibraryProfile.Ff7Edition, language));
        }
        if (!IncludesFf8 || component.Target.Game != "FFVIII")
        {
            return false;
        }
        return profile is not { Length: >= 2 } || OfficialModCatalog.TargetMatches(component, profile[0], profile[1]);
    }

    public bool Includes(RemoteModEntry entry) => entry.Official is { } component ? Includes(component) : IncludesSource(entry.SourceId);

    public IEnumerable<string> HiddenSettings(IEnumerable<ModPackage> packages)
    {
        foreach (ModPackage package in packages.Where(package => package.Format == ModFormat.Memoria && !Includes(package)))
        {
            yield return package.Id;
            yield return package.Descriptor?.Id ?? package.Id;
            yield return package.Official?.SettingsKey ?? Path.GetFileName(package.Id);
        }
        foreach (OfficialModComponent component in OfficialModCatalog.SeedComponents.Where(component => !Includes(component)))
        {
            yield return component.SettingsKey;
            yield return component.Id;
        }
    }

    public bool Includes(ModPackage package)
    {
        if (package.Format != ModFormat.Memoria)
        {
            return Includes(package.Format);
        }
        if (package.Official is { } component)
        {
            return Includes(component);
        }
        bool ff7 = HasFf7Content(package.Id, package.HasFf7Gameplay, package.HasFf7Localization);
        bool ff8 = !ff7 || package.HasLocalization || package.HasAdditionalFf8Content;
        return IncludesFf7 && ff7 || IncludesFf8 && ff8;
    }

    internal static bool HasFf7Content(string packageId, bool hasFf7Gameplay, bool hasFf7Localization) =>
        hasFf7Gameplay || hasFf7Localization || packageId.Equals(ModRuntime.Ff7EnemyIntegrationPackageId, StringComparison.OrdinalIgnoreCase);

    public IEnumerable<ModPackageView> VisiblePackages(IEnumerable<ModPackageView> packages)
    {
        foreach (ModPackageView view in packages)
        {
            if (!view.Package.IsSettingsGroup || view.Components.Count == 0)
            {
                if (Includes(view.Package))
                {
                    yield return view;
                }
                continue;
            }
            ModPackageView[] components = view.Components.Where(item => Includes(item.Package)).ToArray();
            if (components.Length == view.Components.Count)
            {
                yield return view;
            }
            else if (components.Length > 0)
            {
                yield return view with
                {
                    Package = view.Package with { RequestedEnabled = components.Any(item => item.Package.RequestedEnabled) },
                    Components = components,
                    NeedsAttention = components.Any(item => item.NeedsAttention)
                };
            }
        }
    }

    public ModLibrarySnapshot Filter(ModLibrarySnapshot snapshot)
    {
        return snapshot with
        {
            Catalog = snapshot.Catalog with { Entries = snapshot.Catalog.Entries.Where(Includes).ToArray() },
            Jobs = snapshot.Jobs.Where(job => Includes(job.Entry)).ToArray(),
            Installations = snapshot.Installations.Where(installation => installation.Entry is { } entry ? Includes(entry)
                : installation.PackageId == ModRuntime.Ff7EnemyIntegrationPackageId ? IncludesFf7 : IncludesSource(installation.SourceId)).ToArray(),
            TargetLabel = Game switch
            {
                ModCatalogGame.Ff9 => "FFIX",
                ModCatalogGame.Ff7 => "FFVII",
                ModCatalogGame.CrossWorld => "FFVII · FFVIII",
                _ => snapshot.TargetLabel
            }
        };
    }

    private bool IncludesSource(string sourceId) => sourceId switch
    {
        Ff9ModCatalog.SourceId => Game == ModCatalogGame.Ff9,
        SeventhHeavenCatalog.SourceId => IncludesFf7,
        _ => IncludesFf8
    };
}
