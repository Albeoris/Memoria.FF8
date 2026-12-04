using Memoria.FF8.Mods;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private IEnumerable<RemoteModEntry> OfficialEntries => OrdinaryCatalogEntries.Where(entry => entry.Official is not null)
        .DistinctBy(entry => entry.Official!.CatalogId);

    private IEnumerable<RemoteModEntry> OfficialSettingsEntries()
    {
        IEnumerable<RemoteModEntry> retained = (modLibrarySnapshot?.Installations ?? []).Select(installation => installation.Entry).OfType<RemoteModEntry>()
            .Concat(OrdinaryJobs.Select(job => job.Entry)).Where(entry => entry.Official is not null && !LanguagePackages.IsLanguage(entry))
            .Select(entry => entry with { IsStale = true });
        return OfficialEntries.Concat(retained).DistinctBy(entry => entry.Official!.CatalogId);
    }

    private bool ApplicableOfficialComponent(RemoteModEntry entry)
    {
        string[] profile = modLibrarySnapshot!.TargetProfile.Split('/');
        return profile.Length >= 2 && OfficialModCatalog.TargetMatches(entry.Official!.Target, profile[0], profile[1]);
    }

    private static bool MatchesOfficialComponent(ModPackage package, OfficialModComponent component)
    {
        return OfficialModCatalog.SameComponent(package.Official?.Id, component.Id) || OfficialModCatalog.SameComponent(package.Descriptor?.Id, component.Id)
            || package.IsBundled && (package.Id == component.RuntimePackageId || component.Id == OfficialModCatalog.GirlNextDoor.Id && package.Id == OfficialModCatalog.LegacyGirlNextDoorRuntimePackageId);
    }

    private NativeModDescriptor? InstalledOfficialDescriptor(OfficialModComponent component)
    {
        return OrdinaryInstalledMods.FirstOrDefault(package => MatchesOfficialComponent(package, component))?.Descriptor;
    }

    private RemoteModEntry PresentCatalogEntry(RemoteModEntry entry)
    {
        return entry.Official is { } component && InstalledOfficialDescriptor(component) is { } descriptor
            ? entry with { Name = descriptor.Name, Description = descriptor.DescriptionForLanguage(interfaceLanguage?.Invoke()) }
            : entry;
    }

    private static string OfficialSettingsId(OfficialModComponent component)
    {
        return "official-" + (OfficialModCatalog.SameComponent(component.Id, OfficialModCatalog.GirlNextDoor.Id) ? OfficialModCatalog.GirlNextDoor.Id : component.Id);
    }

    private static bool MatchesOfficialComponent(BehaviorModSetting setting, OfficialModComponent component)
    {
        return setting is { Behavior: "component", ParentComponent: null }
            && (setting.Parameter.Equals(component.SettingsKey, StringComparison.OrdinalIgnoreCase)
                || OfficialModCatalog.SameComponent(setting.Descriptor?.Id, component.Id)
                || OfficialModCatalog.SameComponent(setting.Parameter, component.Id)
                || OfficialModCatalog.SameComponent(component.Id, OfficialModCatalog.GirlNextDoor.Id)
                    && setting.Parameter.Equals(OfficialModCatalog.LegacyGirlNextDoorSettingsKey, StringComparison.OrdinalIgnoreCase));
    }

    private int FindOfficialComponentSettingIndex(OfficialModComponent component)
    {
        string canonicalId = OfficialModCatalog.SameComponent(component.Id, OfficialModCatalog.GirlNextDoor.Id) ? OfficialModCatalog.GirlNextDoor.Id : component.Id;
        return Enumerable.Range(0, modSettings.Length).Where(index => MatchesOfficialComponent(modSettings[index], component))
            .OrderByDescending(index => modSettings[index].Descriptor?.Id == canonicalId)
            .ThenByDescending(index => modSettings[index].Descriptor is not null)
            .ThenByDescending(index => modSettings[index].Parameter == component.SettingsKey).FirstOrDefault(-1);
    }

    private ModSettingsRow OfficialComponentRow(RemoteModEntry entry, int depth)
    {
        OfficialModComponent component = entry.Official!;
        NativeModDescriptor? descriptor = InstalledOfficialDescriptor(component);
        string label = descriptor?.Name ?? entry.Name;
        string description = descriptor?.DescriptionForLanguage(interfaceLanguage?.Invoke())
            ?? LocalizedOfficialDescription(component, string.IsNullOrWhiteSpace(entry.Description) ? component.Description : entry.Description);
        return new(new(OfficialSettingsId(component), label, description, Action: new("official-component-actions")), Depth: depth, Official: entry);
    }

    private string LocalizedOfficialDescription(OfficialModComponent component, string description)
    {
        return OfficialModCatalog.SameComponent(component.Id, OfficialModCatalog.GirlNextDoor.Id) && description == OfficialModCatalog.GirlNextDoor.Description
            ? SystemText("mods.settings.component.girl-next-door.description", description) : description;
    }

    private string OfficialComponentStatus(RemoteModEntry entry, bool installed)
    {
        ModLibraryInstallation? installation = ManagedMod(entry);
        ModLibraryJob? job = EntryJob(entry);
        string status = installed && installation is null && job is null
            ? SystemText("mods.library.installed-manually", "Installed manually")
            : CatalogStatus(entry);
        return job is { CanPause: true } or { CanResume: true } or { CanRetry: true } or { CanCancel: true }
            ? status + " · " + DownloadProgress(job) : status;
    }

    private void OpenComponentActions(ModSettingsRow row)
    {
        if (!row.HasComponentActions)
        {
            return;
        }
        if (!_screens.ContainsKey(CatalogActionsScreen))
        {
            RegisterCatalogWorkspaceScreens();
        }
        OpenCatalogOverlay(CatalogActionsScreen, buildActions: () =>
        {
            ModSettingsRow current = ModSettingsRows().FirstOrDefault(candidate => candidate.Entry.Id == row.Entry.Id) ?? row;
            return BuildComponentActions(current);
        });
    }

    private CatalogActionMenu BuildComponentActions(ModSettingsRow row)
    {
        List<CatalogAction> actions = [];
        void Add(string id, string label, Action execute, bool mutation = true)
        {
            actions.Add(new(id, label, () =>
            {
                Back();
                if (!mutation || !RejectCatalogMutation())
                {
                    execute();
                }
            }, !mutation || !IsFixtureContext));
        }
        if (row is { SettingIndex: int toggleIndex, Entry.Enabled: true } && modSettings[toggleIndex] is { Control: "toggle" } setting)
        {
            string label = setting.Value != 0 ? CatalogWorkspaceText("disable", "Disable") : CatalogWorkspaceText("enable", "Enable");
            Add("component-action-toggle", label, () =>
            {
                if (ModSettingsRows().FirstOrDefault(candidate => candidate.Entry.Id == row.Entry.Id) is { SettingIndex: int index } current)
                {
                    ApplyModSetting(index, setting.Value != 0 ? 0 : 1, current.Expanded.HasValue);
                }
            });
        }
        if (row.Expanded is bool expanded)
        {
            Add("component-action-expand", ModSettingsExpansionLabel(expanded), () =>
            {
                if (ModSettingsRows().FirstOrDefault(candidate => candidate.Entry.Id == row.Entry.Id) is { SettingIndex: int settingIndex })
                {
                    SetModSettingsComponentExpanded(settingIndex, !expanded);
                }
            }, mutation: false);
        }
        if (row.LocalPackage is { } package && modService?.CanDeleteLocalPackage(package) == true && localModDeletion is null)
        {
            Add("component-action-delete", SystemText("mods.package.confirm-delete", "Delete local mod"), () => ConfirmLocalModDeletion(package));
        }
        if (row.Official is not { } entry)
        {
            if (row.LocalPackage is { } local && HasInstalledModPreview(local))
            {
                Add("component-action-preview", SystemText("mods.library.preview", "Preview changes"), () => OpenModPreview(null, local), mutation: false);
            }
            return new(row.Entry.Label, row.Warning ?? "", actions);
        }

        void AddPackageAction(string id, string label, bool mutation = true)
        {
            Add("official-action-" + id, label, () => ExecuteOfficialSettingsAction(new("official-setting", CatalogIdentity(entry), Value: id)), mutation);
        }
        OfficialModComponent component = entry.Official!;
        ModLibraryInstallation? installation = ManagedMod(entry);
        ModLibraryJob? job = EntryJob(entry);
        bool hasToggle = row.SettingIndex is not null;
        if (job is { CanInstall: true } && installation is not { Pending: true })
        {
            AddPackageAction("install", job.Replacement is not null || component.RequiresExplicitEnable || job.VersionWarning is not null
                ? InstallJobLabel(job) : SystemText("mods.official.install-enable", "Install & enable"));
        }
        AddCatalogTransferActions(entry with { Name = row.Entry.Label }, job, Add);
        if (job is not null)
        {
            Add("official-action-transfer", SystemText("mods.library.view-download", "View download"), () =>
            {
                selectedDownloadId = job.Id;
                Push("mods-downloads");
            }, mutation: false);
        }
        if (installation is { Pending: true })
        {
            if (installation.PendingEnable)
            {
                AddPackageAction("cancel-enable", SystemText("mods.official.cancel-enable", "Cancel enable request"));
            }
        }
        else if (job is null)
        {
            if (ReplacementFor(entry) is { } replacement)
            {
                AddPackageAction(replacement == ModPackageReplacement.Update ? "update" : "reinstall", ReplacementLabel(replacement));
            }
            else if (CanDownload(entry) && (!hasToggle && installation is null || installation is { Available: false } or { Version.Length: 0 }))
            {
                bool repair = installation is { Available: false, FailedInitialInstall: false } or { Version.Length: 0 };
                bool enable = !component.RequiresExplicitEnable && !hasToggle && installation is null;
                if (enable)
                {
                    AddPackageAction("enable", SystemText("mods.official.download-enable", "Download & enable"));
                }
                string label = repair ? SystemText("mods.library.repair", "Download & check repair")
                    : hasToggle || installation is { FailedInitialInstall: false } ? SystemText("mods.official.download-update", "Download update")
                    : SystemText("mods.official.download", "Download");
                AddPackageAction("download", label);
            }
        }
        if (installation is { CanUninstall: true, Pending: false, PendingRemoval: false })
        {
            AddPackageAction("uninstall", SystemText("mods.package.uninstall", "Uninstall"));
        }
        if (HasModPreview(entry))
        {
            Add("component-action-preview", SystemText("mods.library.preview", "Preview changes"), () => ExecuteOfficialSettingsAction(new("official-setting", CatalogIdentity(entry), Value: "preview")), mutation: false);
        }
        string status = OfficialComponentStatus(entry, hasToggle);
        string description = string.Join("\n", new[] { status, entry.CompatibilityError, installation?.LastChangeError }.Where(line => !string.IsNullOrWhiteSpace(line)).Distinct());
        return new(row.Entry.Label, description, actions);
    }

    private static string FormatOfficialSize(long bytes)
    {
        return $"{bytes / 1048576d:0.0} MiB";
    }

    private RemoteModEntry[] OfficialBatch(bool updates) => OfficialEntries.Where(entry => CanDownload(entry) && EntryJob(entry) is null
        && (updates ? ManagedMod(entry) is { Available: true, Pending: false } && CatalogUpdateAvailable(entry)
            : ManagedMod(entry) is null && !OrdinaryInstalledMods.Any(package => MatchesOfficialComponent(package, entry.Official!))))
        .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private void AddBatchRow(List<ModSettingsRow> rows, bool updates)
    {
        RemoteModEntry[] entries = OfficialBatch(updates);
        if (entries.Length == 0)
        {
            return;
        }
        string action = updates ? "updates" : "missing";
        string label = updates ? SystemText("mods.official.update-installed", "Update installed") : SystemText("mods.official.download-missing", "Download missing");
        rows.Add(new(new("official-batch-" + action, label, string.Join(", ", entries.Select(entry => entry.Name)), Action: new("official-batch", action))));
    }

    private bool ExecuteOfficialSettingsAction(MenuAction action)
    {
        if (modLibrary is null)
        {
            return false;
        }
        if ((action.Kind is "official-batch" or "official-confirm" || action.Kind == "official-setting" && action.Value != "preview") && RejectCatalogMutation())
        {
            return true;
        }
        if (action.Kind == "official-batch")
        {
            RemoteModEntry[] entries = OfficialBatch(action.SubjectId == "updates");
            if (entries.Length > 0)
            {
                string[] summary = entries.Select(entry => entry.Name + " · " + FormatOfficialSize(entry.Official!.Latest!.Artifact.Size)).ToArray();
                string title = FormatSystemText("mods.official.confirm", "Download {0} components · {1}", entries.Length, FormatOfficialSize(entries.Sum(entry => entry.Official!.Latest!.Artifact.Size)));
                Register(new MenuScreenDefinition
                {
                    Id = "official-download-confirm",
                    Title = title,
                    Help = string.Join("\n", summary),
                    Entries = _ => [new("official-confirm", SystemText("mods.official.download", "Download"), title, Action: new("official-confirm")), new("official-cancel", SystemText("mods.official.cancel", "Cancel"), "", Action: new("menu-back"))],
                    Details = _ => summary
                });
                officialDownloadSelection = entries;
                Push("official-download-confirm");
            }
            return true;
        }
        if (action.Kind == "official-confirm")
        {
            foreach (RemoteModEntry entry in officialDownloadSelection)
            {
                if (ReplacementFor(entry) == ModPackageReplacement.Update)
                {
                    modLibrary.QueueReplacement(entry, ModPackageReplacement.Update);
                }
                else if (ManagedMod(entry) is null)
                {
                    modLibrary.Queue(entry);
                }
            }
            officialDownloadSelection = [];
            Back();
            return true;
        }
        if (action.Kind != "official-setting")
        {
            return false;
        }
        RemoteModEntry? selected = OfficialSettingsEntries().FirstOrDefault(entry => CatalogIdentity(entry) == action.SubjectId);
        if (action.Value == "preview" && selected is not null && HasModPreview(selected))
        {
            OpenModPreview(selected);
            return true;
        }
        if (selected is null)
        {
            return true;
        }
        if (action.Value == "enable" && CanDownload(selected) && EntryJob(selected) is null && ManagedMod(selected) is null)
        {
            modLibrary.DownloadAndEnable(selected);
        }
        else if (action.Value == "download" && CanDownload(selected) && EntryJob(selected) is null && ManagedMod(selected) is not { Pending: true })
        {
            modLibrary.Queue(selected);
        }
        else if (action.Value == "install" && EntryJob(selected) is { CanInstall: true } installJob && ManagedMod(selected) is not { Pending: true })
        {
            if (installJob.Replacement is null && installJob.VersionWarning is null && !selected.Official!.RequiresExplicitEnable)
            {
                modLibrary.DownloadAndEnable(selected);
            }
            else
            {
                ConfirmCheckedInstall(installJob);
            }
        }
        else if (action.Value == "update" && ReplacementFor(selected) == ModPackageReplacement.Update && EntryJob(selected) is null)
        {
            modLibrary.QueueReplacement(selected, ModPackageReplacement.Update);
        }
        else if (action.Value == "reinstall" && ReplacementFor(selected) == ModPackageReplacement.Reinstall && EntryJob(selected) is null)
        {
            modLibrary.QueueReplacement(selected, ModPackageReplacement.Reinstall);
        }
        else if (action.Value == "uninstall" && ManagedMod(selected) is { CanUninstall: true, Pending: false, PendingRemoval: false })
        {
            ConfirmManagedUninstall(selected);
        }
        else if (action.Value == "cancel-enable" && ManagedMod(selected) is { Pending: true, PendingEnable: true })
        {
            modLibrary.CancelPendingEnable(selected);
        }
        return true;
    }

    private RemoteModEntry[] officialDownloadSelection = [];
}
