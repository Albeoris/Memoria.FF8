using System.Globalization;
using Memoria.FF8.Mods;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private const string Ff7LanguageGroup = "FINAL FANTASY VII";
    private string? selectedFf7Language;
    private LanguageAcquisition? ff7LanguageChange;

    internal void ConnectFf7Languages(ModRuntime service, string language, IModLibraryService library, string directory)
    {
        ConnectMods(service);
        ConnectModLibrary(library);
        GameLanguageInventory? inventory = null;
        IReadOnlyList<ModPackage>? packages = null;
        IReadOnlyList<RemoteModEntry>? releases = null;
        GameLanguageInventory ReadInventory()
        {
            ModLibrarySnapshot snapshot = library.View;
            if (inventory is null || !ReferenceEquals(packages, service.InstalledPackages) || !ReferenceEquals(releases, snapshot.LanguageEntries))
            {
                packages = service.InstalledPackages;
                releases = snapshot.LanguageEntries;
                inventory = Ff7LanguageSelection.CreateInventory(language, service, snapshot);
            }
            return inventory;
        }

        void BeginChange(GameLanguageOffer offer, bool update, IProgress<LanguageAcquisitionProgress> progress)
        {
            try
            {
                ff7LanguageChange = new(offer, update, progress, directory, service, library);
            }
            catch (Exception exception) when (LanguageAcquisition.IsFailure(exception))
            {
                FinishLanguageChange(exception.Message);
            }
        }

        void Remove(GameLanguageOffer offer)
        {
            if (offer.Release is not null && !Ff7LanguageSelection.IsCurrent(offer, service))
            {
                try
                {
                    library.Uninstall(offer.Release);
                }
                catch (Exception exception) when (LanguageAcquisition.IsFailure(exception))
                {
                    ShowLanguageRemovalFailure(exception.Message);
                }
            }
        }

        ConnectLanguages(ReadInventory, offer => Ff7LanguageSelection.IsCurrent(offer, service), () => true, BeginChange, Remove, () => { }, () => ff7LanguageChange?.Cancellation.Cancel());
    }

    internal bool UpdateFf7LanguageChange()
    {
        if (ff7LanguageChange is not { Package.IsCompleted: true } completed)
        {
            return false;
        }
        ff7LanguageChange = null;
        using LanguageAcquisition acquisition = completed;
        try
        {
            string? packageId = acquisition.Package.GetAwaiter().GetResult();
            acquisition.Cancellation.Token.ThrowIfCancellationRequested();
            BeginApplyingLanguage();
            Ff7LanguageSelection.Apply(acquisition.Mods, acquisition.Offer, packageId);
            FinishLanguageChange(null);
            return true;
        }
        catch (OperationCanceledException)
        {
            FinishLanguageChange(null, cancelled: true);
        }
        catch (Exception exception) when (LanguageAcquisition.IsFailure(exception))
        {
            FinishLanguageChange(exception.Message);
        }
        return false;
    }

    internal void CancelFf7LanguageChange()
    {
        if (ff7LanguageChange is not { } change)
        {
            return;
        }
        ff7LanguageChange = null;
        change.Cancellation.Cancel();
        change.Dispose();
        FinishLanguageChange(null, cancelled: true);
    }

    private bool SupportsFf7Language(ModPackage package)
    {
        string? language = localizationAuthoring?.Ff7Language;
        return language is null || package.Ff7SourceLanguage is null || package.Ff7SourceLanguage.Equals(language, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsFf7LanguageActive(ModPackageView view)
    {
        return view.CommittedStatus == ModEffectiveStatus.Active && SupportsFf7Language(view.Package) && modService!.Catalog.HasFf7Translation(view.Package.Id);
    }

    private ModPackageView[] Ff7LanguagePackages()
    {
        // The shared language settings can change the FFVII translation from the FFVIII title screen.
        return (modService?.View.Packages ?? []).SelectMany(view => view.Package.IsSettingsGroup ? view.Components : [view])
            .Where(view => Ff7LanguageSelection.IsTranslation(view.Package))
            .OrderBy(view => view.Package.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static string Ff7LanguageRow(string id) => id.Length == 0 ? "language-ff7-original" : "language-ff7-package-" + id;

    private IEnumerable<string> ActiveFf7Languages(ModPackageView[] packages)
    {
        return packages.Where(IsFf7LanguageActive).Select(view => view.Package.Id).DefaultIfEmpty("");
    }

    private string Ff7LanguageHelp => LanguageText("ff7.help", "Install a FINAL FANTASY VII translation from the mod catalog, then select it here.");

    private static string Ff7LanguageLabel(ModPackage package)
    {
        if (LanguagePackages.DisplayTag(package.Ff7TargetLanguage) is not { } target)
        {
            return package.Name;
        }
        CultureInfo culture = CultureInfo.GetCultureInfo(target);
        string language = culture.TextInfo.ToTitleCase(culture.NativeName);
        return $"{language} · {package.Name}";
    }

    private void AddFf7Languages(List<MenuEntry> rows)
    {
        ModPackageView[] packages = Ff7LanguagePackages();
        string original = LanguageText("original", "Original game");
        string current = string.Join(", ", packages.Where(IsFf7LanguageActive).Select(view => Ff7LanguageLabel(view.Package)).DefaultIfEmpty(original));
        rows.Add(new("language-ff7-group", $"{Ff7LanguageGroup} · {current}", Ff7LanguageHelp, Action: new("language-expand", Ff7LanguageGroup)));
        if (!expandedLanguageGroups.Contains(Ff7LanguageGroup))
        {
            return;
        }
        rows.Add(new(Ff7LanguageRow(""), original, LanguageText("source-installed-game", "Installed game"), Action: new("language-ff7-choose")));
        foreach (ModPackageView package in packages)
        {
            rows.Add(new(Ff7LanguageRow(package.Package.Id), Ff7LanguageLabel(package.Package), ModStatusText(package), Action: new("language-ff7-choose", package.Package.Id), Enabled: SupportsFf7Language(package.Package)));
        }
        if (modLibrary is not null)
        {
            rows.Add(new("language-ff7-catalog", SystemText("mods.library.catalog", "Catalog"), Ff7LanguageHelp, Destination: "mods-catalog"));
        }
    }

    private IReadOnlyList<string> Ff7LanguageDetails(string? id)
    {
        if (id is null)
        {
            return [Ff7LanguageHelp];
        }
        ModPackageView[] packages = Ff7LanguagePackages();
        ModPackageView? view = packages.FirstOrDefault(entry => entry.Package.Id == id);
        List<string> details = [Ff7LanguageGroup, view is null ? LanguageText("original", "Original game") : Ff7LanguageLabel(view.Package)];
        if (ActiveFf7Languages(packages).Contains(id))
        {
            details.Add(LanguageText("selected", "Current choice"));
        }
        if (view is not null)
        {
            details.Add(ModStatusText(view));
            if (view.Package.Ff7SourceLanguage is { } source)
            {
                details.Add(FormatSystemText("language.requires-native-base", "Requires {0} game data.", NativeLanguageName(source)));
            }
            if ((modService!.GetPackageLockReason(id) ?? ModProblemText(view)) is { Length: > 0 } issue)
            {
                details.Add(issue);
            }
        }
        if (!canManageLanguages!())
        {
            details.Add(LanguageText("title-only", "Return to the title screen to apply a language edition."));
        }
        return details;
    }

    private ModPackageView[] Ff7LanguageChanges(string id)
    {
        ModPackageView[] packages = Ff7LanguagePackages();
        if (id.Length > 0 && !packages.Any(view => view.Package.Id == id && SupportsFf7Language(view.Package)))
        {
            return [];
        }
        return packages.Where(view => view.Package.RequestedEnabled != (view.Package.Id == id)).OrderBy(view => view.Package.RequestedEnabled).ToArray();
    }

    private void AddFf7LanguageConfirmation(List<MenuEntry> entries, string id)
    {
        ModPackageView[] changes = Ff7LanguageChanges(id);
        if (changes.Length > 0)
        {
            ModPackageView? locked = changes.FirstOrDefault(view => !CanToggleInstalled(view));
            string? help = locked is null ? null : modService!.GetPackageLockReason(locked.Package.Id) ?? ModProblemText(locked);
            entries.Insert(0, new("apply", LanguageText("apply", "Apply"), help ?? "", Action: new("language-ff7-apply", id), Enabled: canManageLanguages!() && locked is null));
        }
    }

    private void ApplyFf7Language(string id)
    {
        ModPackageView[] changes = Ff7LanguageChanges(id);
        if (changes.Length == 0 || !changes.All(CanToggleInstalled))
        {
            return;
        }
        Stack<ModPackage> applied = new();
        foreach (ModPackageView change in changes)
        {
            ModPackage package = change.Package;
            ModOperationResult result = modService!.SetEnabled(package.Id, package.Id == id);
            if (!result.Success)
            {
                languageFailure = result.Error ?? SystemText("ui.executemodaction.message.the.change.could.not.be.saved", "The change could not be saved.");
                while (applied.TryPop(out ModPackage? previous))
                {
                    ModOperationResult restored = modService.SetEnabled(previous.Id, previous.RequestedEnabled);
                    if (!restored.Success)
                    {
                        languageFailure += "\n" + previous.Name + " · " + restored.Error;
                    }
                }
                return;
            }
            applied.Push(package);
        }
        BackCore(playSound: false);
    }
}
