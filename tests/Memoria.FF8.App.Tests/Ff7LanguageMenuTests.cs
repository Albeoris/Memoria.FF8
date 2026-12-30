using System.Text.Json;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class Ff7LanguageMenuTests
{
    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void TheTitlePickerSwitchesOnlyFf7PackagesAndCanReturnToOriginal(MenuPresentation presentation)
    {
        Packages packages = new();
        MenuController menu = Open(packages, presentation);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id is "language-ff7-package-ff8" or "language-ff7-package-combined");
        Assert.Contains("First", menu.SelectedEntry!.Label);
        menu.SelectEntry("language", "language-ff7-package-second");
        Assert.Contains("Русский", menu.SelectedEntry!.Label);
        Assert.Contains(menu.CurrentScreen.Details(menu), line => line.Contains("English", StringComparison.Ordinal));
        UiList list = Assert.IsType<UiList>(menu.BuildView().FocusedElement);
        Assert.Equal((1, null), list.TreeRow!(menu.SelectedIndex));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("language-confirm", menu.ScreenId);
        Assert.Equal("cancel", menu.SelectedEntry!.Id);
        menu.Navigate(MenuInput.Cancel);
        Assert.Empty(packages.Changes);

        Apply(menu, "language-ff7-package-second");
        Assert.Equal([("second", true), ("first", false)], packages.Changes);
        Assert.Contains("Second", menu.Entries.Single(entry => entry.Id == "language-ff7-group").Label);
        list = Assert.IsType<UiList>(menu.BuildView().FocusedElement);
        Assert.NotNull(list.ItemTextColor!(menu.Entries.ToList().FindIndex(entry => entry.Id == "language-ff7-package-second")));
        Apply(menu, "language-ff7-original");
        Assert.Contains("Original game", menu.Entries.Single(entry => entry.Id == "language-ff7-group").Label);
        Assert.Equal([("second", true), ("first", false), ("second", false)], packages.Changes);
        Assert.All(packages.Catalog.Packages.Where(package => package.HasLocalization), package => Assert.True(package.RequestedEnabled));
    }

    [Fact]
    public void StandalonePickerRejectsPackagesForAnotherResourceLanguage()
    {
        using Ff7LanguageFixture fixture = new();
        Assert.True(SpinWait.SpinUntil(() => fixture.Library.View.LanguageEntries.Count > 0, TimeSpan.FromSeconds(10)));
        MenuController menu = new(() => new MenuData(), _ => { }) { Ff7Settings = true };
        menu.ConnectFf7Languages(fixture.Mods, "fr", fixture.Library, fixture.Directory);
        menu.Open("language");
        OpenProvider(menu, "ru");
        Assert.Contains("English", menu.Entries.Single(entry => entry.Id == "apply").Help);
        Assert.False(menu.Entries.Single(entry => entry.Id == "apply").Enabled);
        Assert.Equal(0, fixture.Downloads);
        menu.DisconnectMods();
    }

    [Fact]
    public void CancellingAnAcquisitionLeavesOriginalSelected()
    {
        using Ff7LanguageFixture fixture = new();
        Assert.True(SpinWait.SpinUntil(() => fixture.Library.View.LanguageEntries.Count > 0, TimeSpan.FromSeconds(10)));
        MenuController menu = new(() => new MenuData(), _ => { }) { Ff7Settings = true };
        menu.ConnectFf7Languages(fixture.Mods, "en", fixture.Library, fixture.Directory);
        menu.Open("language");
        OpenProvider(menu, "ru");
        menu.SelectEntry("language-confirm", "apply");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Cancel);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            Assert.False(menu.UpdateFf7LanguageChange());
            return menu.Entries.Any(entry => entry.Id == "apply");
        }, TimeSpan.FromSeconds(10)));
        Assert.Contains("cancelled", menu.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fixture.Mods.InstalledPackages, package => package.HasFf7Localization && package.RequestedEnabled);
        menu.DisconnectMods();
    }

    [Fact]
    public void RejectedTranslationRestoresThePreviousSelectionOnDiskAndInMemory()
    {
        DirectoryInfo directory = TestResources.CreatePhysicalTempSubdirectory("memoria-ff7-language-");
        try
        {
            foreach (string target in new[] { "ru", "fr" })
            {
                LocalizationProject project = new()
                {
                    Manifest = new() { TargetLanguage = target, MappingVersion = "ff7-1", CompatibleVariants = ["FF7:en"] },
                    Entries = [new() { Category = "FF7", File = "ff7.credits", Key = "$en_ff7.credits_6", Source = "Credits", Target = target }]
                };
                Ff7Localization.WriteNew(project, Path.Combine(directory.FullName, "Mods", "Memoria", target), "json", "single", TestContext.Current.CancellationToken);
            }
            using ModRuntime mods = new(directory.FullName, prepare: snapshot => snapshot.Packages.Any(item => item.Ff7TargetLanguage == "fr" && item.RequestedEnabled)
                ? new ModPreparationResult(false, Diagnostics: [new("rejected", "Rejected translation")]) : ModPreparationResult.Accepted, watch: false, edition: ModLibraryProfile.Ff7Edition);
            Assert.True(mods.PreparePending(force: true));
            Assert.True(mods.CommitPending());
            GameLanguageInventory inventory = Ff7LanguageSelection.CreateInventory("en", mods, null);
            GameLanguageOffer russian = inventory.Groups.Single(group => group.DisplayTag == "ru").Offers.Single();
            GameLanguageOffer french = inventory.Groups.Single(group => group.DisplayTag == "fr").Offers.Single();
            Ff7LanguageSelection.Apply(mods, russian, russian.InstalledPackage!.Id);
            Assert.Throws<InvalidOperationException>(() => Ff7LanguageSelection.Apply(mods, french, french.InstalledPackage!.Id));
            Assert.True(Ff7LanguageSelection.IsCurrent(russian, mods));
            using ModRuntime reopened = new(directory.FullName, watch: false, edition: ModLibraryProfile.Ff7Edition);
            Assert.True(reopened.PreparePending(force: true));
            Assert.True(reopened.CommitPending());
            Assert.True(Ff7LanguageSelection.IsCurrent(russian, reopened));
            Assert.False(Ff7LanguageSelection.IsCurrent(french, reopened));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThePickerActivatesAnExportedPackageAndTracksPublication(bool standalone)
    {
        DirectoryInfo directory = TestResources.CreatePhysicalTempSubdirectory("memoria-ff7-language-");
        try
        {
            LocalizationProject project = new()
            {
                Manifest = new() { TargetLanguage = "ru", MappingVersion = "ff7-1", CompatibleVariants = ["FF7:en"], ExtensionData = new() { ["packageName"] = JsonSerializer.SerializeToElement("Translation") } },
                Entries = [new() { Category = "FF7", File = "ff7.credits", Key = "$en_ff7.credits_6", Source = "Credits", Target = "Титры" }]
            };
            Ff7Localization.WriteNew(project, Path.Combine(directory.FullName, "Mods", "Memoria", "Translation"), "json", "single", TestContext.Current.CancellationToken);
            using ModRuntime runtime = new(directory.FullName, watch: false, debounce: TimeSpan.Zero);
            Publish();
            MenuController menu;
            if (standalone)
            {
                menu = new(() => new MenuData(), _ => { }) { Ff7Settings = true };
                menu.ConnectFf7Languages(runtime, "en", new Library(), directory.FullName);
                menu.Open("config-interface");
                menu.SelectEntry("config-interface", "language");
                menu.Navigate(MenuInput.Confirm);
                Assert.Equal("language", menu.ScreenId);
            }
            else
            {
                menu = Open(runtime);
            }
            ModPackage package = Assert.Single(runtime.InstalledPackages, item => item.HasFf7Localization);
            Assert.False(package.RequestedEnabled);
            if (standalone)
            {
                Assert.Contains("Русский", menu.Entries.Single(entry => entry.Id == "language-group-ru").Label);
                ApplyProvider(menu, "ru");
                Assert.True(runtime.Catalog.HasFf7Translation(package.Id));
                using (ModRuntime reopened = new(directory.FullName, watch: false, edition: ModLibraryProfile.Ff7Edition))
                {
                    Assert.True(reopened.PreparePending(force: true));
                    Assert.True(reopened.CommitPending());
                    Assert.True(reopened.Catalog.HasFf7Translation(package.Id));
                }
                menu.Open("language");
                Assert.Equal("language-group-ru", menu.SelectedEntry!.Id);
                ApplyProvider(menu, "en");
                Assert.False(runtime.Catalog.HasFf7Translation(package.Id));
                return;
            }
            string row = "language-ff7-package-" + package.Id;
            Assert.Contains("Русский", menu.Entries.Single(entry => entry.Id == row).Label);
            Apply(menu, row);
            Assert.True(runtime.InstalledPackages.Single(item => item.Id == package.Id).RequestedEnabled);
            Publish();
            Assert.Contains("Translation", menu.Entries.Single(entry => entry.Id == "language-ff7-group").Label);
            Apply(menu, "language-ff7-original");
            Publish();
            Assert.Contains("Original game", menu.Entries.Single(entry => entry.Id == "language-ff7-group").Label);

            void Publish()
            {
                Assert.True(runtime.PreparePending(force: true));
                Assert.True(runtime.CommitPending());
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void AFailedSwitchRestoresThePreviouslyRequestedPackages()
    {
        Packages packages = new() { FailDisable = true };
        MenuController menu = Open(packages);
        Apply(menu, "language-ff7-package-second", succeeds: false);
        Assert.Equal([("second", true), ("first", false), ("second", false)], packages.Changes);
        Assert.True(packages.Catalog.Packages.Single(package => package.Id == "first").RequestedEnabled);
        Assert.False(packages.Catalog.Packages.Single(package => package.Id == "second").RequestedEnabled);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void SwitchingHonorsTitleAndPackageLocks(bool atTitle, bool locked)
    {
        Packages packages = new() { Locked = locked };
        MenuController menu = Open(packages, atTitle: atTitle);
        menu.SelectEntry("language", "language-ff7-package-second");
        menu.Navigate(MenuInput.Confirm);
        Assert.False(menu.Entries.Single(entry => entry.Id == "apply").Enabled);
        Assert.Empty(packages.Changes);
    }

    [Fact]
    public void TheCatalogLinkOpensTheRegularLibraryAndReturnsToLanguage()
    {
        MenuController menu = Open(new Packages());
        menu.SelectEntry("language", "language-ff7-catalog");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("mods-catalog", menu.ScreenId);
        Assert.Equal("FFVII · Seven", Assert.Single(menu.Entries).Label);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("language", menu.ScreenId);
        menu.Open("mods-catalog");
        Assert.Equal("Eight", Assert.Single(menu.Entries).Label);
    }

    private static void OpenProvider(MenuController menu, string tag)
    {
        menu.SelectEntry("language", "language-group-" + tag);
        menu.Navigate(MenuInput.Confirm);
        MenuEntry entry = Assert.Single(menu.Entries, entry => entry.Id.StartsWith("language-provider-" + tag + "/", StringComparison.Ordinal));
        menu.SelectEntry("language", entry.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("language-confirm", menu.ScreenId);
    }

    private static void ApplyProvider(MenuController menu, string tag)
    {
        OpenProvider(menu, tag);
        menu.SelectEntry("language-confirm", "apply");
        menu.Navigate(MenuInput.Confirm);
        Assert.True(menu.UpdateFf7LanguageChange(), menu.Message);
    }

    private static void Apply(MenuController menu, string id, bool succeeds = true)
    {
        menu.SelectEntry("language", id);
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry("language-confirm", "apply");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(succeeds ? "language" : "language-confirm", menu.ScreenId);
    }

    private static MenuController Open(IModService packages, MenuPresentation presentation = MenuPresentation.Classic, bool atTitle = true)
    {
        GameLanguageProfile english = new("Remastered", "en");
        GameLanguageInventory inventory = GameLanguageInventory.Create([english], english, [], [], []);
        MenuController menu = new() { Presentation = presentation };
        menu.ConnectMods(packages);
        menu.ConnectModLibrary(new Library());
        menu.ConnectLanguages(() => inventory, offer => offer.IsOriginal, () => atTitle, (_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException(), () => throw new InvalidOperationException());
        menu.Open("language");
        menu.SelectEntry("language", "language-ff7-group");
        menu.Navigate(MenuInput.Confirm);
        return menu;
    }

    private sealed class Packages : IModService
    {
        public ModCatalogSnapshot Catalog { get; private set; } = new(0,
        [
            new("ff8", "FFVIII", ModFormat.Memoria, true, true, ModEffectiveStatus.Active, "") { HasLocalization = true },
            new("combined", "Combined", ModFormat.Memoria, true, true, ModEffectiveStatus.Active, "") { HasLocalization = true, HasFf7Localization = true },
            new("first", "First", ModFormat.Memoria, true, true, ModEffectiveStatus.Active, "") { HasFf7Localization = true },
            new("second", "Second", ModFormat.Memoria, false, false, ModEffectiveStatus.Disabled, "") { HasFf7Localization = true, Ff7SourceLanguage = "en", Ff7TargetLanguage = "ru" }
        ], []);
        public List<(string, bool)> Changes { get; } = [];
        public bool Locked { get; init; }
        public bool FailDisable { get; init; }
        public bool AutoEnableNewMods => true;
        public bool IsReloadPending => false;
        public IReadOnlyList<ModDiagnostic> Diagnostics => [];
        public string? GetPackageLockReason(string packageId) => Locked && packageId == "first" ? "Locked" : null;

        public ModOperationResult SetEnabled(string packageId, bool enabled)
        {
            Changes.Add((packageId, enabled));
            if (FailDisable && packageId == "first" && !enabled)
            {
                return new(false, "Write failed.");
            }
            Catalog = new(Catalog.Generation + 1, Catalog.Packages.Select(package => package.Id == packageId
                ? package with { RequestedEnabled = enabled, Status = enabled ? ModEffectiveStatus.Active : ModEffectiveStatus.Disabled }
                : package), []);
            return ModOperationResult.Completed;
        }

        public ModOperationResult SetAutoEnableNewMods(bool enabled) => throw new InvalidOperationException();
        public void Refresh() => throw new InvalidOperationException();
        public IDisposable Subscribe(Action<ModCatalogSnapshot> changed) => new CancellationTokenSource();
    }

    private sealed class Library : IModLibraryService
    {
        public ModLibrarySnapshot View { get; } = new(1, new([
            new(SeventhHeavenCatalog.SourceId, Guid.NewGuid(), "Seven", "1.0"),
            new("junction", Guid.NewGuid(), "Eight", "1.0")
        ], DateTimeOffset.UtcNow, false, false, null), [], "Classic/en/test", true);
        public void RefreshCatalog() => throw new InvalidOperationException();
        public void Queue(RemoteModEntry entry) => throw new InvalidOperationException();
        public void Pause(Guid id) => throw new InvalidOperationException();
        public void Resume(Guid id) => throw new InvalidOperationException();
        public void Cancel(Guid id) => throw new InvalidOperationException();
        public void Install(Guid id) => throw new InvalidOperationException();
        public void Retry(Guid id) => throw new InvalidOperationException();
    }
}
