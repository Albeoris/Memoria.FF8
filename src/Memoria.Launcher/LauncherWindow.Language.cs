using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Mods;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private readonly Button gameLanguage = new() { IsEnabled = false, MinHeight = 32, Padding = new Thickness(12, 4), Background = LauncherBackground };
    private readonly TextBlock gameLanguageTitle = new() { Text = Ui.Get("Mods.ChooseLanguage"), Foreground = LauncherText };
    private readonly TextBlock gameLanguageUpdate = new() { IsVisible = false, FontSize = 11, Foreground = LauncherSuccess };

    private GameLanguageProfile? LauncherLanguageProfile => EffectiveResourceLanguage is { } language ? new(selectedResourceLanguages.Edition.ToString(), language) : null;

    private Control CreateGameLanguageControl()
    {
        gameLanguage.Content = new StackPanel { Spacing = 2, Children = { gameLanguageTitle, gameLanguageUpdate } };
        gameLanguage.Click += async (_, _) => await OpenGameLanguagesAsync();
        ToolTip.SetTip(gameLanguage, Ui.Get("Mods.LanguageHelp"));
        TextBlock label = new() { Text = Ui.Get("Mods.Language"), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
        AutomationProperties.SetLabeledBy(gameLanguage, label);
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { label, gameLanguage } };
    }

    private void UpdateGameLanguageControl()
    {
        GameLanguageProfile? profile = LauncherLanguageProfile;
        gameLanguage.IsEnabled = !busy && profile is not null;
        string? tag = selectedLanguageChoice?.Profile == profile ? selectedLanguageChoice?.DisplayTag : profile?.ResourceLanguage;
        gameLanguageTitle.Text = tag is not null ? LanguageName(tag) + "…" : Ui.Get("Mods.ChooseLanguage");

        string? update = null;
        if (selectedLanguageChoice?.PackageId is not null && profile is not null && launcherModTarget is { } target && target.Profile == profile
            && installations.SelectedItem is GameInstallation installation && LauncherCapabilities.PathComparer.Equals(target.Directory, installation.Directory)
            && launcherModLibrary?.View.LanguageEntries is { Count: > 0 } entries)
        {
            GameLanguageOffer? offer = CreateLauncherLanguageInventory(profile, entries).Groups.SelectMany(group => group.Offers)
                .FirstOrDefault(offer => offer.CanUpdate && IsCurrentGameLanguage(offer));
            if (offer is { Release: { } release, Version: { } version })
            {
                update = release.CompareVersion(version) is > 0 ? Ui.Get("Mods.UpdateTo", release.Version) : Ui.Get("Mods.UpdateAvailable");
            }
        }
        gameLanguageUpdate.Text = update;
        gameLanguageUpdate.IsVisible = update is not null;
        AutomationProperties.SetName(gameLanguage, update is null ? gameLanguageTitle.Text : $"{gameLanguageTitle.Text} {update}");
    }

    private GameLanguageInventory CreateLauncherLanguageInventory(GameLanguageProfile profile, IReadOnlyList<RemoteModEntry> entries)
    {
        return GameLanguageInventory.Create(selectedResourceLanguages.NativeProfiles, profile, launcherMods?.InstalledPackages ?? [], [], entries);
    }

    private async Task OpenGameLanguagesAsync()
    {
        if (busy || installations.SelectedItem is not GameInstallation installation || LauncherLanguageProfile is null)
        {
            return;
        }
        ReadSelectedLanguage();
        await InitializeLauncherModsAsync();
        if (busy || !Equals(installation, installations.SelectedItem) || LauncherLanguageProfile is not { } profile)
        {
            return;
        }
        launcherMods?.RequestRefresh();
        PollLauncherMods();
        Window dialog = new() { Title = Ui.Get("Mods.GameLanguage"), Width = 690, Height = 560, MinWidth = 410, MinHeight = 300, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        StackPanel branches = new() { Spacing = 8 };
        TextBlock notice = LauncherDescription("");
        Button refresh = LauncherModButton(Ui.Get("Mods.RefreshLanguages"));
        Button close = LauncherModButton(Ui.Get("Mods.Close"));
        close.IsCancel = true;
        close.Click += (_, _) => dialog.Close();
        refresh.Click += (_, _) =>
        {
            launcherMods?.RequestRefresh();
            PollLauncherMods();
            launcherModLibrary?.RefreshCatalog();
        };
        DockPanel layout = new() { Margin = new Thickness(20) };
        DockPanel.SetDock(notice, Dock.Top);
        layout.Children.Add(notice);
        StackPanel actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 12, 0, 0), Children = { refresh, close } };
        DockPanel.SetDock(actions, Dock.Bottom);
        layout.Children.Add(actions);
        layout.Children.Add(new ScrollViewer { Content = branches });
        dialog.Content = layout;

        IReadOnlyList<RemoteModEntry>? lastEntries = null;
        long lastGeneration = -1;
        bool interacting = false;
        bool changed = false;
        void Render()
        {
            if (interacting)
            {
                return;
            }
            ModLibrarySnapshot? snapshot = launcherModLibrary?.View;
            refresh.IsEnabled = snapshot is not null && !snapshot.Catalog.IsRefreshing;
            notice.Text = !selectedInstallationPlayable ? Ui.Get("Mods.InspectionOnly")
                : snapshot?.Catalog.IsRefreshing == true ? Ui.Get("Mods.RefreshingLanguages")
                : snapshot?.Catalog.Error is not null ? Ui.Get("Mods.IncompleteRefresh")
                : launcherModInitializationError ?? "";
            notice.IsVisible = notice.Text.Length > 0;
            IReadOnlyList<RemoteModEntry> entries = snapshot?.LanguageEntries ?? [];
            long generation = launcherMods?.Catalog.Generation ?? 0;
            if (ReferenceEquals(lastEntries, entries) && generation == lastGeneration)
            {
                return;
            }
            var expanded = branches.Children.OfType<Expander>().Where(branch => branch.IsExpanded).Select(branch => branch.Tag as string).ToHashSet();
            bool initial = lastEntries is null;
            lastEntries = entries;
            lastGeneration = generation;
            branches.Children.Clear();
            GameLanguageInventory inventory = CreateLauncherLanguageInventory(profile, entries);
            foreach (GameLanguageGroup group in inventory.Groups)
            {
                bool activeLanguage = group.Offers.Any(IsCurrentGameLanguage);
                StackPanel editions = new() { Spacing = 8, Margin = new Thickness(12, 4, 4, 4) };
                TextBlock heading = new() { Text = LanguageGroupLabel(group), Foreground = activeLanguage ? LauncherSuccess : LauncherText };
                Expander branch = new() { Header = heading, Tag = group.DisplayTag, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = editions };
                branch.IsExpanded = expanded.Contains(group.DisplayTag) || initial && activeLanguage;
                foreach (GameLanguageOffer offer in group.Offers)
                {
                    bool active = IsCurrentGameLanguage(offer);
                    bool canApply = selectedInstallationPlayable && offer.CanSelect && launcherMods is not null;
                    TextBlock summary = LauncherDescription(LanguageEditionSummary(offer, active));
                    if (active)
                    {
                        summary.Foreground = LauncherSuccess;
                    }
                    StackPanel row = new() { Spacing = 5, Children = { summary } };
                    StackPanel commands = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
                    if (!active)
                    {
                        Button select = LauncherModButton(offer.RequiresAcquisition ? Ui.Get("Mods.DownloadAndSelect") : Ui.Get("Mods.SelectLanguage"));
                        select.IsEnabled = canApply;
                        select.Click += async (_, _) => await ReviewAndApplyAsync(offer, update: false);
                        commands.Children.Add(select);
                    }
                    if (offer.CanUpdate)
                    {
                        Button update = LauncherModButton(Ui.Get("Mods.UpdateAndSelect"));
                        update.IsEnabled = canApply;
                        update.Click += async (_, _) => await ReviewAndApplyAsync(offer, update: true);
                        commands.Children.Add(update);
                    }
                    if (offer.InstalledPackage is { Status: not ModEffectiveStatus.Active } package && package.Id != selectedLanguageChoice?.PackageId
                        && offer.Release is { } release && snapshot?.LanguageInstallations.Any(item => item.SourceId == release.SourceId && item.Id == release.Id && item.CanUninstall) == true)
                    {
                        Button remove = LauncherModButton(Ui.Get("Mods.UninstallLanguage"));
                        remove.Click += async (_, _) =>
                        {
                            if (await LauncherDialogs.ConfirmAsync(dialog, Ui.Get("Mods.UninstallLanguageTitle"), Ui.Get("Mods.UninstallLanguageBody", release.Name)))
                            {
                                launcherModLibrary?.Uninstall(release);
                            }
                        };
                        commands.Children.Add(remove);
                    }
                    if (commands.Children.Count > 0)
                    {
                        row.Children.Add(commands);
                    }
                    editions.Children.Add(row);
                }
                branches.Children.Add(branch);
            }
        }

        async Task ReviewAndApplyAsync(GameLanguageOffer offer, bool update)
        {
            if (interacting || !update && IsCurrentGameLanguage(offer))
            {
                return;
            }
            interacting = true;
            try
            {
                if (!await LauncherDialogs.ConfirmAsync(dialog, Ui.Get("Mods.ReviewLanguageChange"), LanguageConfirmation(offer, profile, update)))
                {
                    return;
                }
                using CancellationTokenSource cancellation = new();
                Window progress = new() { Title = Ui.Get("Mods.ChangingLanguage"), Width = 450, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
                Button stop = LauncherModButton(Ui.Get("Mods.Cancel"));
                TextBlock detail = LauncherDescription(Ui.Get("Mods.PreparingLanguage"));
                TextBlock package = LauncherDescription(LanguageOfferTitle(offer));
                TextBlock amount = LauncherDescription("");
                amount.IsVisible = false;
                ProgressBar bar = new() { IsIndeterminate = true };
                progress.Content = new StackPanel { Margin = new Thickness(20), Spacing = 10, Children = { detail, package, bar, amount, stop } };
                bool finished = false;
                bool applying = false;
                void RequestCancellation()
                {
                    if (cancellation.IsCancellationRequested)
                    {
                        return;
                    }
                    stop.IsEnabled = false;
                    detail.Text = Ui.Get("Mods.CancellingLanguage");
                    if (bar.IsIndeterminate)
                    {
                        bar.IsVisible = false;
                    }
                    cancellation.Cancel();
                }
                IProgress<LanguageAcquisitionProgress> report = new Progress<LanguageAcquisitionProgress>(transfer =>
                {
                    if (finished || applying || cancellation.IsCancellationRequested)
                    {
                        return;
                    }
                    detail.Text = transfer.Phase switch
                    {
                        LanguageAcquisitionPhase.Downloading => Ui.Get("Mods.DownloadingLanguages"),
                        LanguageAcquisitionPhase.Verifying => Ui.Get("Mods.VerifyingLanguage"),
                        LanguageAcquisitionPhase.Installing => Ui.Get("Mods.InstallingLanguage"),
                        _ => Ui.Get("Mods.PreparingLanguage")
                    };
                    package.Text = transfer.MemberName.Length > 0 ? Ui.Get("Mods.LanguageTransferPackage", transfer.MemberName) : LanguageOfferTitle(offer);
                    double receivedMiB = transfer.DownloadedBytes / 1048576d;
                    if (transfer.TotalBytes is > 0)
                    {
                        double fraction = Math.Clamp((double)transfer.DownloadedBytes / transfer.TotalBytes.Value, 0, 1);
                        bar.Value = fraction * 100;
                        bar.IsIndeterminate = false;
                        amount.Text = Ui.Get("Mods.LanguageTransferProgress", receivedMiB, transfer.TotalBytes.Value / 1048576d, fraction);
                    }
                    else
                    {
                        bar.IsIndeterminate = true;
                        amount.Text = Ui.Get("Mods.LanguageTransferReceived", receivedMiB);
                    }
                    amount.IsVisible = true;
                });
                void ShowApplying()
                {
                    applying = true;
                    detail.Text = Ui.Get("Mods.ApplyingLanguage");
                    package.Text = offer.Title;
                    bar.IsIndeterminate = true;
                    amount.IsVisible = false;
                }
                stop.Click += (_, _) => RequestCancellation();
                progress.Closing += (_, args) =>
                {
                    if (!finished)
                    {
                        args.Cancel = true;
                        RequestCancellation();
                    }
                };
                Task progressDialog = progress.ShowDialog(dialog);
                SetBusy(true);
                string? error = null;
                try
                {
                    await ApplyGameLanguageAsync(installation, offer, update, cancellation.Token, report, ShowApplying);
                    changed = true;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or NotSupportedException or ArgumentException or System.Text.Json.JsonException or FormatException or OverflowException)
                {
                    error = exception.Message;
                }
                finally
                {
                    SetBusy(false);
                    finished = true;
                    progress.Close();
                    await progressDialog;
                }
                if (error is not null)
                {
                    await LauncherDialogs.ShowAsync(dialog, Ui.Get("Mods.LanguageChangeFailed"), error);
                }
                if (changed)
                {
                    dialog.Close();
                }
            }
            finally
            {
                interacting = false;
                lastGeneration = -1;
                if (dialog.IsVisible)
                {
                    Render();
                }
            }
        }

        Render();
        DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) => Render();
        timer.Start();
        try
        {
            await dialog.ShowDialog(this);
        }
        finally
        {
            timer.Stop();
        }
        if (changed)
        {
            await RecheckOfficialModSelectionAsync();
            status.Foreground = LauncherSuccess;
            status.Text = Ui.Get("Mods.LanguageApplied");
        }
    }

    private async Task ApplyGameLanguageAsync(GameInstallation installation, GameLanguageOffer offer, bool update, CancellationToken cancellationToken, IProgress<LanguageAcquisitionProgress> progress, Action showApplying)
    {
        if (!selectedInstallationPlayable || !offer.CanSelect || offer.Profile is not { } profile || launcherMods is not { } mods || launcherModLibrary is not { } library)
        {
            throw new InvalidOperationException(LanguageRequirement(offer) ?? Ui.Get("Mods.LanguageUnavailable"));
        }
        if (await Task.Run(IsAnotherGameRunning, cancellationToken))
        {
            throw new InvalidOperationException(Ui.Get("Mods.ChangeLanguageInGame"));
        }
        bool junction = profile.Edition == "Classic" && profile.ResourceLanguage == "en";
        ModPackageInstaller installer = ModLibraryProfile.CreateInstaller(mods.PrimaryModsDirectory, installation.Directory, profile.Edition, profile.ResourceLanguage, junction, mods.PreferencesDirectory);
        string? packageId = await library.AcquireLanguageAsync(offer, installer, cancellationToken, update, progress);
        cancellationToken.ThrowIfCancellationRequested();
        showApplying();
        string settingsPath = LauncherSettings.DefaultPath;
        LauncherSettings settings = LauncherSettings.Load(settingsPath);
        GameLanguageChoice? previous = settings.LanguageChoiceFor(installation.Directory);
        ApplicationPaths paths = ApplicationPaths.Current;
        ModDirectories locations = ApplicationInstallation.ResolveModDirectories(AppContext.BaseDirectory, installation.Directory, paths, settings);
        launcherModTimer.Stop();
        try
        {
            using LanguageSelectionChange staged = mods.StageLanguageSelection(offer, packageId, previous);
            await Task.Run(() => ValidateGameLanguage(installation.Directory, locations, profile, packageId, previous?.PackageId, cancellationToken), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            LauncherSettings.Load(settingsPath).WithLanguageChoice(offer.ToChoice(packageId), installation.Directory).Save(settingsPath);
            staged.Commit();
            ReadSelectedLanguage();
        }
        finally
        {
            launcherModTimer.Start();
        }
    }

    private static void ValidateGameLanguage(string directory, ModDirectories locations, GameLanguageProfile profile, string? packageId, string? previousId, CancellationToken cancellationToken)
    {
        using IResourceSource source = GameDataSourceFactory.Open(directory, null, profile.ResourceLanguage);
        if (new GameLanguageProfile(source.Descriptor.Edition.ToString(), GameResourceLanguages.Normalize(source.Descriptor.Language) ?? source.Descriptor.Language) != profile)
        {
            throw new InvalidDataException(Ui.Get("Mods.LanguageProfileOpenFailed"));
        }
        using ModRuntime validation = new(ApplicationInstallation.DataDirectory, format => ModCompatibility.IsCompatible(source.Descriptor.Edition, format), watch: false, edition: profile.Edition, language: profile.ResourceLanguage, modLocations: locations);
        bool prepared = validation.PreparePending(force: true);
        if (!validation.PendingLanguageMatches(packageId, previousId) || prepared && !validation.CommitPending())
        {
            throw new InvalidOperationException(validation.View.Diagnostics.FirstOrDefault(diagnostic => diagnostic.PackageId == packageId)?.Message ?? Ui.Get("Mods.LanguagePreparationFailed"));
        }
        ModPackage? selected = validation.Catalog.Packages.FirstOrDefault(package => package.Id == packageId);
        if (selected?.Format == ModFormat.Junction)
        {
            if (!JunctionEncodedResources.TryPrepare(validation.Catalog, out _, out IReadOnlyList<ModDiagnostic> encodedIssues))
            {
                throw new InvalidDataException(encodedIssues.First().Message);
            }
            if (!JunctionTextResources.TryPrepare(validation.Catalog, out _, out IReadOnlyList<ModDiagnostic> textIssues))
            {
                throw new InvalidDataException(textIssues.First().Message);
            }
        }
        if (selected?.HasLocalization == true)
        {
            LocalizationSourceCatalog? native = null;
            LocalizationPreparation localization = LocalizationRuntime.Prepare(validation.Catalog, validation.LocalizationOrder, source.Descriptor, cancellationToken, watchForPublication: true,
                nativeCatalog: () => native ??= LocalizationSourceExporter.Read(directory, source.Descriptor.Language, cancellationToken),
                keyCatalog: () => LocalizationSourceExporter.Read(directory, source.Descriptor.Language, cancellationToken, includeFingerprints: false));
            using LocalizationInputRevision? inputs = localization.InputRevision;
            if (localization.RequiresSelection || !localization.RequestedOrder.Contains(selected.Id, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(Ui.Get("Mods.LanguageApplyFailed"));
            }
            var knownEntries = LocalizationBindingValidation.RequiresNonFieldSourceCatalog(localization)
                ? (native ?? LocalizationSourceExporter.ReadNonFields(directory, source.Descriptor.Language, cancellationToken)).Entries.Where(row => row.Category != "Fields").ToDictionary(row => row.Key, StringComparer.Ordinal) : null;
            LocalizationBindingValidation.Validate(localization, source, cancellationToken, knownEntries);
            if (localization.Catalog.Artwork.Count > 0)
            {
                var artwork = LocalizationArtworkExporter.Read(directory, source.Descriptor.Language, cancellationToken).ToDictionary(image => image.Key);
                foreach (var image in localization.Catalog.Artwork.Values)
                {
                    if (!artwork.TryGetValue(image.Key, out var original) || !original.SourceSha256.Equals(image.SourceSha256, StringComparison.OrdinalIgnoreCase) || original.Width != image.LogicalWidth || original.Height != image.LogicalHeight)
                    {
                        throw new InvalidDataException(Ui.Get("Mods.LanguageArtworkMismatch", image.Key));
                    }
                }
            }
            inputs?.ValidatePublication();
        }
    }

    private bool IsCurrentGameLanguage(GameLanguageOffer offer)
    {
        return offer.Profile == LauncherLanguageProfile && (selectedLanguageChoice is { } choice && choice.Profile == offer.Profile
            ? choice.DisplayTag == offer.DisplayTag && choice.ProviderId == offer.Id && choice.Option == offer.Option
                && (offer.IsOriginal || !offer.RequiresAcquisition && offer.InstalledPackage?.Id == choice.PackageId && launcherMods?.PendingLanguageMatches(choice.PackageId, null) == true)
            : offer.IsOriginal);
    }

    internal static string LanguageEditionSummary(GameLanguageOffer offer, bool active)
    {
        string version = offer.Version is { Length: > 0 } value ? " " + value : "";
        string availability = !offer.CanSelect ? Ui.Get("Mods.Unavailable") : offer.IsInstalled ? Ui.Get("Mods.Installed") : Ui.Get("Mods.LanguageDownloadAvailable");
        string download = offer.RequiresAcquisition || offer.CanUpdate ? " · " + LanguageDownloadSize(offer, offer.CanUpdate) : "";
        string update = offer.CanUpdate ? " · " + Ui.Get("Mods.UpdateAvailable") : "";
        string selection = active ? " · " + Ui.Get("Mods.LanguageCurrent") : "";
        return $"{LanguageOfferTitle(offer)}{version} · {LanguageOfferSource(offer)} · {availability}{update}{download}{selection}" + (LanguageRequirement(offer) is { } required ? "\n" + required : "");
    }

    internal static string LanguageConfirmation(GameLanguageOffer offer, GameLanguageProfile current, bool update)
    {
        string nativeBase = offer.Profile is { } next ? LanguageNativeEdition(next.Edition, next.ResourceLanguage) : Ui.Get("Mods.Unavailable");
        string baseChange = offer.Profile != current ? "\n" + Ui.Get("Mods.LanguageSwitchBase", LanguageNativeEdition(current.Edition, current.ResourceLanguage)) : "";
        string version = offer.Version is { Length: > 0 } value ? " " + value : "";
        string status = offer.IsInstalled ? Ui.Get("Mods.Installed") : Ui.Get("Mods.LanguageDownloadAvailable");
        List<string> lines = [$"{LanguageName(offer.DisplayTag)} · {LanguageOfferTitle(offer)}{version} · {LanguageOfferSource(offer)} · {status}", Ui.Get("Mods.LanguageNativeBase", nativeBase) + baseChange, Ui.Get("Mods.LanguageTotalDownload", LanguageDownloadSize(offer, update))];
        foreach (GameLanguageDownloadMember member in offer.DownloadMembers)
        {
            bool download = DownloadLanguageMember(offer, member, update);
            bool provider = member == offer.DownloadMembers[0];
            string? memberVersion = provider && !download ? offer.Version : member.Version;
            string size = Ui.Get("Mods.LanguageMemberInstalled");
            if (download)
            {
                size = member.Bytes is long bytes ? FormatLanguageBytes(bytes) : (provider ? PublishedLanguageSize(offer) : null) ?? Ui.Get("Mods.LanguageMemberSizeUnknown");
            }
            else if (!provider && !member.IsInstalled)
            {
                memberVersion = null;
                size = Ui.Get("Mods.LanguageMemberInUse");
            }
            lines.Add($"• {member.Name}{(memberVersion is { Length: > 0 } ? " " + memberVersion : "")} · {size}");
        }
        return string.Join('\n', lines);
    }

    private static bool DownloadLanguageMember(GameLanguageOffer offer, GameLanguageDownloadMember member, bool update)
    {
        return !member.IsInstalled && (update || offer.RequiresAcquisition && (offer.InstalledPackage is null || member != offer.DownloadMembers[0]));
    }

    private static string LanguageDownloadSize(GameLanguageOffer offer, bool update)
    {
        GameLanguageDownloadMember[] downloads = offer.DownloadMembers.Where(member => DownloadLanguageMember(offer, member, update)).ToArray();
        if (downloads.Length == 0)
        {
            return Ui.Get("Mods.LanguageNoDownload");
        }
        if (downloads.All(member => member.Bytes.HasValue))
        {
            return FormatLanguageBytes(downloads.Sum(member => member.Bytes!.Value));
        }
        return downloads.Length == 1 && downloads[0] == offer.DownloadMembers[0] ? PublishedLanguageSize(offer) ?? Ui.Get("Mods.LanguageDownloadSizeUnknown") : Ui.Get("Mods.LanguageDownloadSizeUnknown");
    }

    private static string? PublishedLanguageSize(GameLanguageOffer offer) => string.IsNullOrWhiteSpace(offer.PublishedSize) ? null : offer.PublishedSize;

    private static string FormatLanguageBytes(long bytes) => bytes < 1024 ? Ui.Get("Mods.LanguageBytes", bytes) : bytes < 1048576 ? Ui.Get("Mods.LanguageKiB", bytes / 1024d) : Ui.Get("Mods.LanguageMiB", bytes / 1048576d);

    private static string LanguageOfferTitle(GameLanguageOffer offer) => offer.IsOriginal ? Ui.Get("Mods.LanguageOriginal") : offer.Title;

    private static string LanguageOfferSource(GameLanguageOffer offer)
    {
        return offer.Source switch
        {
            "Installed game" => Ui.Get("Mods.LanguageSourceGame"),
            "Installed mod" => Ui.Get("Mods.LanguageSourceMod"),
            _ => offer.Source
        };
    }

    private static string? LanguageRequirement(GameLanguageOffer offer)
    {
        return offer.CompatibilityRequirement switch
        {
            { Kind: GameLanguageRequirementKind.NativeBase, NativeVariants.Count: > 0 } requirement => Ui.Get("Mods.LanguageNeedsBase", requirement.NativeVariants.Select(variant => LanguageNativeEdition(variant.Edition, variant.Language)).Aggregate((left, right) => Ui.Get("Mods.LanguageNativeAlternative", left, right))),
            { Kind: GameLanguageRequirementKind.UnsupportedBase } => Ui.Get("Mods.LanguageBaseUnsupported"),
            { Kind: GameLanguageRequirementKind.EngineVersion } requirement => Ui.Get("Mods.LanguageNeedsEngine", requirement.MinimumEngineVersion),
            { Kind: GameLanguageRequirementKind.UnknownEngineVersion } => Ui.Get("Mods.LanguageEngineUnknown"),
            { Kind: GameLanguageRequirementKind.UnreviewedMapping } => Ui.Get("Mods.LanguageUnreviewedMapping"),
            { Kind: GameLanguageRequirementKind.JunctionBase } => Ui.Get("Mods.LanguageJunctionBase"),
            { Kind: GameLanguageRequirementKind.MissingOption } => Ui.Get("Mods.LanguageMissingOption"),
            { Kind: GameLanguageRequirementKind.MissingDependencies } => Ui.Get("Mods.LanguageMissingDependencies"),
            _ => offer.Requirement
        };
    }

    private static string LanguageNativeEdition(string edition, string tag) => Ui.Get("Mods.LanguageNativeEdition", edition, LanguageName(tag));

    private static string LanguageGroupLabel(GameLanguageGroup group)
    {
        string name = LanguageName(group.DisplayTag);
        return name.Equals(group.SelfName, StringComparison.OrdinalIgnoreCase) ? name : $"{name} ({group.SelfName})";
    }

    private static string LanguageName(string tag)
    {
        return LanguagePackages.DisplayTag(tag) switch
        {
            "en" => Ui.Get("Mods.LanguageNameEnglish"),
            "fr" => Ui.Get("Mods.LanguageNameFrench"),
            "de" => Ui.Get("Mods.LanguageNameGerman"),
            "es" => Ui.Get("Mods.LanguageNameSpanish"),
            "it" => Ui.Get("Mods.LanguageNameItalian"),
            "ja" => Ui.Get("Mods.LanguageNameJapanese"),
            "ru" => Ui.Get("Mods.LanguageNameRussian"),
            "pl" => Ui.Get("Mods.LanguageNamePolish"),
            "zh-Hans" => Ui.Get("Mods.LanguageNameChineseSimplified"),
            "zh-Hant" => Ui.Get("Mods.LanguageNameChineseTraditional"),
            "ko" => Ui.Get("Mods.LanguageNameKorean"),
            "pt" => Ui.Get("Mods.LanguageNamePortuguese"),
            { } language => CultureInfo.GetCultureInfo(language).EnglishName,
            _ => tag
        };
    }
}
