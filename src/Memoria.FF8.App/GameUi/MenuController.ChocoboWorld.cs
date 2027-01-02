using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed record ChocoboImportSource(string Path, string Label)
{
    public ChocoboPresentationText? LabelText { get; init; }
}
public sealed record ChocoboRewardRow(string Name, string Details, UiImageSource? Icon = null, bool Obtained = false, bool Exclusive = false)
{
    public ChocoboPresentationText? NameText { get; init; }
    public ChocoboPresentationText? DetailsText { get; init; }
}
public sealed record ChocoboImportReview(IReadOnlyList<string> Header, IReadOnlyList<ChocoboRewardRow> Items, bool CanImport, string? Reason = null, bool RequiresAssociationReview = false)
{
    public IReadOnlyList<ChocoboPresentationText>? HeaderText { get; init; }
    public ChocoboPresentationText? ReasonText { get; init; }
}
public sealed record ChocoboClaimReview(IReadOnlyList<ChocoboRewardRow> Items, bool CanClaim, string? Reason = null)
{
    public ChocoboPresentationText? ReasonText { get; init; }
}

public sealed partial class MenuController
{
    internal const string ChocoboWorldRequirementScreen = "chocobo-world-requirement";

    private bool RejectUnavailableChocoboWorldMode(MenuAction action)
    {
        if (IsDemo || IsFixtureContext || readChocoboJourneyRequirement is null)
        {
            return false;
        }
        bool selectsMemoria = action is { Kind: "config", SubjectId: "Chocobo World", Value: "Memoria" };
        bool startsWithMemoria = action.Kind is "new-game-start" or "new-game-crossworld" or "ng-begin" && ConfigValue("Chocobo World") == "Memoria";
        if ((selectsMemoria || startsWithMemoria) && readChocoboJourneyRequirement() is { } requirement)
        {
            ShowChocoboWorldRequirement(requirement);
            return true;
        }
        return false;
    }

    internal void ShowChocoboWorldRequirement(ChocoboPresentationText requirement)
    {
        Register(new MenuScreenDefinition
        {
            Id = ChocoboWorldRequirementScreen,
            Title = "Chocobo World",
            TitleText = menus => menus.SystemText("chocobo.journey.title", "Chocobo World"),
            Help = "",
            Details = menus => [requirement.Format(menus.SystemText)],
            Entries = menus => [new("close", menus.SystemText("ui.registerchocoboworldscreens.entry.label.close", "Close"), "", Action: new("menu-back"))],
            BuildContent = (menus, root) =>
            {
                UiGrid content = Grid([4, 1], [1], 12);
                Place(content, menus.Label(requirement.Format(menus.SystemText), 24, UiTextFlow.Wrap), 0);
                Place(content, menus.Commands(36, 24), 1);
                UiPanel panel = menus.Panel(menus.SystemText("chocobo.journey.title", "Chocobo World"), content);
                panel.Anchors = new UiAnchors(0.06f, 0.14f, 0.94f, 0.86f);
                UiAnchorPanel anchor = new();
                anchor.Children.Add(panel);
                root.Children.Add(anchor);
            }
        });
        Push(ChocoboWorldRequirementScreen);
        SetActionSound(MenuSound.Error);
    }

    private Func<IReadOnlyList<ChocoboImportSource>>? discoverChocoboSaves;
    private Func<Task<string?>>? browseChocoboSave;
    private Func<string, ChocoboImportReview>? previewChocoboImport;
    private Func<string>? commitChocoboImport;
    private Func<ChocoboClaimReview>? previewChocoboClaim;
    private Func<string>? commitChocoboClaim;
    private Func<ChocoboImportReview>? reviewChocoboAssociation;
    private long chocoboPickerRequest;
    private IReadOnlyList<ChocoboImportSource> chocoboSources = [];
    private ChocoboImportReview? chocoboImport;
    private ChocoboClaimReview? chocoboClaim;
    private Func<ChocoboPresentationText?>? readChocoboResultText;

    public void ConnectChocoboWorld(Func<IReadOnlyList<ChocoboImportSource>> discover, Func<string?> browse, Func<string, ChocoboImportReview> preview, Func<string> commit, Func<ChocoboClaimReview> claimPreview, Func<string> claim, Func<ChocoboImportReview>? reviewAssociation = null, Func<ChocoboPresentationText?>? lastResultText = null)
    {
        ConnectChocoboWorldAsync(discover, () => Task.FromResult(browse()), preview, commit, claimPreview, claim, reviewAssociation, lastResultText);
    }

    public void ConnectChocoboWorldAsync(Func<IReadOnlyList<ChocoboImportSource>> discover, Func<Task<string?>> browse, Func<string, ChocoboImportReview> preview, Func<string> commit, Func<ChocoboClaimReview> claimPreview, Func<string> claim, Func<ChocoboImportReview>? reviewAssociation = null, Func<ChocoboPresentationText?>? lastResultText = null)
    {
        discoverChocoboSaves = discover;
        browseChocoboSave = browse;
        previewChocoboImport = preview;
        commitChocoboImport = commit;
        previewChocoboClaim = claimPreview;
        commitChocoboClaim = claim;
        reviewChocoboAssociation = reviewAssociation;
        readChocoboResultText = lastResultText;
    }

    private string ChocoboSourceLabel(ChocoboImportSource source) => source.LabelText?.Format(SystemText) ?? source.Label;
    private string ChocoboRewardName(ChocoboRewardRow row) => row.NameText?.Format(SystemText) ?? row.Name;
    private string ChocoboRewardDetails(ChocoboRewardRow row) => row.DetailsText?.Format(SystemText) ?? row.Details;
    private string? ChocoboImportReason(ChocoboImportReview? review) => review?.ReasonText?.Format(SystemText) ?? review?.Reason;
    private string? ChocoboClaimReason(ChocoboClaimReview? review) => review?.ReasonText?.Format(SystemText) ?? review?.Reason;
    private IReadOnlyList<string> ChocoboHeader(ChocoboImportReview? review) => review?.HeaderText is { } text ? text.Select(row => row.Format(SystemText)).ToArray() : review?.Header ?? [];

    private bool ChocoboClaimComplete => chocoboClaim?.Items.All(item => item.Obtained) != false;

    private IEnumerable<ChocoboRewardRow> ChocoboClaimRows()
    {
        IReadOnlyList<ChocoboRewardRow> items = chocoboClaim?.Items ?? [];
        return ChocoboClaimComplete ? items : items.Where(item => !item.Obtained);
    }

    private string ChocoboClaimStatus() => ChocoboClaimComplete
        ? SystemText("ui.buildchocoboclaim.items.all.exclusive.items.have.already.been.obtained", "All exclusive items have already been obtained.")
        : SystemText("ui.buildchocoboclaim.items.would.you.like.to.receive.all.remaining.chocobo", "Would you like to receive all remaining Chocobo World-exclusive items now?");

    private IEnumerable<MenuEntry> ChocoboWorldActions()
    {
        if (IsFixtureContext || IsSettingsTitle?.Invoke() == true)
        {
            yield break;
        }
        string mode = ConfigValue("Chocobo World");
        if (mode == "Native Import")
        {
            yield return new("chocobo-import", SystemText("ui.chocoboworldactions.entry.label.import.chocobo.world", "Import Chocobo World…"), SystemText("ui.chocoboworldactions.entry.help.preview.a.native.save.without.changing.the.source", "Preview a native save without changing the source file."), Action: new("chocobo-import-open"), Enabled: previewChocoboImport is not null);
        }
        if (mode == "Memoria" && ChocoboJourneyStatus is { } status)
        {
            yield return ChocoboJourneyEntry("chocobo-play", SystemText("chocobo.journey.play", "Play"), status);
        }
    }

    private void RegisterChocoboWorldScreens()
    {
        Register(new MenuScreenDefinition
        {
            Id = "chocobo-sources",
            Title = "Import Chocobo World",
            Help = "Select a detected save or browse for a file. Source files are read only.",
            Entries = _ => [.. chocoboSources.Select(source => new MenuEntry(source.Path, ChocoboSourceLabel(source), source.Path, Action: new("chocobo-import-preview", source.Path))), new("browse", SystemText("ui.registerchocoboworldscreens.entry.label.browse", "Browse…"), SystemText("ui.registerchocoboworldscreens.entry.help.choose.any.native.chocobo.world.save.file", "Choose any native Chocobo World save file."), Action: new("chocobo-import-browse")), new("cancel", SystemText("ui.registerchocoboworldscreens.entry.label.cancel", "Cancel"), SystemText("ui.registerchocoboworldscreens.entry.help.return.without.importing", "Return without importing."), Action: new("menu-back"))],
            Details = _ => chocoboSources.Count == 0 ? [SystemText("ui.registerchocoboworldscreens.details.no.saves.found.use.browse.to.choose.a", "No saves found. Use Browse to choose a file.")] : [SystemText("ui.registerchocoboworldscreens.details.detected.saves", "Detected saves"), SelectedEntry?.Help ?? ""]
        });
        Register(new MenuScreenDefinition
        {
            Id = "chocobo-import-preview",
            Title = "Chocobo World · Preview",
            Help = "Review the incoming items and progression, then confirm Import.",
            Entries = _ => [new("cancel", SystemText("ui.registerchocoboworldscreens.entry.label.cancel", "Cancel"), SystemText("ui.registerchocoboworldscreens.entry.help.leave.the.source.and.game.unchanged", "Leave the source and game unchanged."), Action: new("menu-back")), .. chocoboImport?.RequiresAssociationReview == true ? new[] { new MenuEntry("review-association", SystemText("ui.registerchocoboworldscreens.entry.label.review.world.association", "Review world association…"), SystemText("ui.registerchocoboworldscreens.entry.help.this.source.belongs.to.a.different.world.explicit", "Compare the world and Boko identifiers before using this source."), Action: new("chocobo-association-open")) } : Array.Empty<MenuEntry>(), new("import", SystemText("ui.registerchocoboworldscreens.entry.label.import", "Import"), ChocoboImportReason(chocoboImport) ?? SystemText("ui.registerchocoboworldscreens.entry.help.commit.this.unchanged.preview", "Commit this unchanged preview."), Action: new("chocobo-import-commit"), Enabled: chocoboImport?.CanImport == true)],
            Details = _ => [.. ChocoboHeader(chocoboImport), .. chocoboImport?.Items.Select(item => ChocoboRewardName(item) + " · " + ChocoboRewardDetails(item)) ?? [], ChocoboImportReason(chocoboImport) ?? ""],
            BuildContent = (menus, root) => menus.BuildChocoboImportPreview(root)
        });
        Register(new MenuScreenDefinition
        {
            Id = "chocobo-association-review",
            Title = "Review Chocobo World association",
            Help = "Review the world and Boko identifiers before allowing this source.",
            Entries = _ => [new("no", SystemText("ui.registerchocoboworldscreens.entry.label.no", "No"), SystemText("ui.registerchocoboworldscreens.entry.help.keep.the.current.association.and.return.to.preview", "Keep the current association and return to preview."), Action: new("menu-back")), new("use-source", SystemText("ui.registerchocoboworldscreens.entry.label.use.this.source", "Use this source"), SystemText("ui.registerchocoboworldscreens.entry.help.authorize.this.foreign.source.for.the.preview.import", "Authorize this foreign source for the preview. Import still requires confirmation."), Action: new("chocobo-association-confirm"), Enabled: reviewChocoboAssociation is not null)],
            Details = _ => [.. ChocoboHeader(chocoboImport), ChocoboImportReason(chocoboImport) ?? SystemText("ui.registerchocoboworldscreens.details.the.selected.source.has.a.different.world.identity", "The world or Boko identifier differs from this save."), SystemText("ui.registerchocoboworldscreens.details.the.external.source.file.will.remain.unchanged", "The external source file will remain unchanged.")]
        });
        Register(new MenuScreenDefinition
        {
            Id = "chocobo-claim",
            Title = "Cheat · Chocobo World rewards",
            TitleText = menus => menus.SystemText("chocobo.journey.cheat.title", "Cheat · Chocobo World rewards"),
            Help = "Review the remaining exclusive items.",
            HelpText = menus => menus.SystemText("chocobo.journey.cheat.help", "Review the remaining exclusive items."),
            Entries = _ => ChocoboClaimComplete
                ? [new("close", SystemText("ui.registerchocoboworldscreens.entry.label.close", "Close"), SystemText("ui.registerchocoboworldscreens.entry.help.all.exclusive.items.have.already.been.obtained", "All exclusive items have already been obtained."), Action: new("menu-back"))]
                : [new("no", SystemText("ui.registerchocoboworldscreens.entry.label.no", "No"), SystemText("ui.registerchocoboworldscreens.entry.help.leave.inventory.and.acquisition.history.unchanged", "Leave inventory and acquisition history unchanged."), Action: new("menu-back")), new("yes", SystemText("ui.registerchocoboworldscreens.entry.label.yes", "Yes"), ChocoboClaimReason(chocoboClaim) ?? SystemText("ui.registerchocoboworldscreens.entry.help.receive.all.remaining.exclusive.items.once", "Receive all remaining exclusive items once."), Action: new("chocobo-claim-commit"), Enabled: chocoboClaim?.CanClaim == true)],
            Details = _ => [ChocoboClaimStatus(), .. ChocoboClaimRows().Select(item => item.Obtained ? ChocoboRewardName(item) : ChocoboRewardName(item) + " · " + ChocoboRewardDetails(item)), .. ChocoboClaimReason(chocoboClaim) is { Length: > 0 } reason ? new[] { reason } : Array.Empty<string>()],
            BuildContent = (menus, root) => menus.BuildChocoboClaim(root)
        });
        Register(new MenuScreenDefinition
        {
            Id = "chocobo-claim-result",
            Title = "Cheat · Chocobo World rewards",
            TitleText = menus => menus.SystemText("chocobo.journey.cheat.title", "Cheat · Chocobo World rewards"),
            Help = "Resume journey",
            HelpText = menus => menus.SystemText("chocobo.journey.resume", "Resume journey"),
            Entries = _ => [new("close", SystemText("ui.registerchocoboworldscreens.entry.label.close", "Close"), SystemText("chocobo.journey.resume", "Resume journey"), Action: new("menu-back"))],
            Details = _ => [Message]
        });
        Register(new MenuScreenDefinition
        {
            Id = "chocobo-result",
            Title = "Chocobo World · Result",
            Help = "The external source file has not been changed.",
            Entries = _ => [new("close", SystemText("ui.registerchocoboworldscreens.entry.label.close", "Close"), SystemText("ui.registerchocoboworldscreens.entry.help.return.to.chocobo.world.settings", "Return to Chocobo World settings."), Action: new("menu-back"))],
            Details = _ => [Message]
        });
    }

    private void BuildChocoboImportPreview(UiPanel root)
    {
        UiGrid content = Grid([2.3f, 4.5f, 1.4f], [1], 8);
        Place(content, Panel(SystemText("ui.buildchocoboimportpreview.panel.source.and.progression", "Source and progression"), new UiList
        {
            Id = "chocobo-progression",
            Items = [.. ChocoboHeader(chocoboImport), ChocoboImportReason(chocoboImport) ?? ""],
            Paginated = true,
            TextFlow = UiTextFlow.Wrap,
            FontSize = 18 * TextScale,
            RowHeight = 30 * TextScale
        }), 0);
        IReadOnlyList<ChocoboRewardRow> rows = (chocoboImport?.Items ?? []).OrderByDescending(row => row.Exclusive).ToArray();
        Place(content, Panel(SystemText("ui.buildchocoboimportpreview.panel.incoming.items.tab.to.inspect.arrows.to.scroll", "Incoming items · Tab to inspect / arrows to scroll"), new UiList
        {
            Id = "chocobo-items",
            Items = rows.Count == 0 ? [SystemText("ui.buildchocoboimportpreview.items.no.new.rewards", "No new rewards.")] : rows.Select(row => (row.Exclusive ? SystemText("chocobo.import.exclusive", "Exclusive · ") : SystemText("chocobo.import.ordinary", "Ordinary · ")) + ChocoboRewardName(row) + "\n" + ChocoboRewardDetails(row)).ToList(),
            Images = rows.Select(row => row.Icon).ToList(),
            Paginated = true,
            TextFlow = UiTextFlow.Wrap,
            FontSize = 19 * TextScale,
            RowHeight = 52 * TextScale
        }), 1);
        Place(content, Panel(null, Commands(30, 22)), 2);
        root.Children.Add(content);
    }

    private void BuildChocoboClaim(UiPanel root)
    {
        UiAnchorPanel anchor = new();
        UiGrid content = new() { Columns = 1, Gap = 12 };
        content.RowDefinitions.Add(UiGridLength.Auto);
        content.RowDefinitions.Add(UiGridLength.Star());
        content.RowDefinitions.Add(UiGridLength.Auto);
        string message = ChocoboClaimStatus();
        if (ChocoboClaimReason(chocoboClaim) is { Length: > 0 } reason)
        {
            message += "\n" + reason;
        }
        UiLabel header = Label(message, 20, UiTextFlow.Wrap);
        header.Margin = new UiThickness(CommandTextInset, 8, 8, 0);
        Place(content, header, 0);
        ChocoboRewardRow[] rows = ChocoboClaimRows().ToArray();
        UiList items = ItemStockList("chocobo-claim-items", rows.Select(ChocoboRewardName).ToList(), rows.Select(row => row.Icon).ToList());
        items.Paginated = true;
        if (!ChocoboClaimComplete)
        {
            items.SecondaryItems = rows.Select(ChocoboRewardDetails).ToList();
            items.SecondaryWidth = 0.58f;
            items.TextFlow = UiTextFlow.Wrap;
        }
        Place(content, items, 1);
        Place(content, Commands(28, 22), 2);
        UiPanel panel = Panel(SystemText("chocobo.journey.cheat.title", "Cheat · Chocobo World rewards"), content);
        panel.Anchors = new UiAnchors(0.08f, 0.06f, 0.92f, 0.94f);
        anchor.Children.Add(panel);
        root.Children.Add(anchor);
    }

    internal void ShowChocoboClaim()
    {
        if (previewChocoboClaim is null || !IsOpen || ScreenId != "chocobo-journey" || IsFixtureContext || IsSettingsTitle?.Invoke() == true)
        {
            return;
        }
        try
        {
            chocoboClaim = previewChocoboClaim();
            Push("chocobo-claim");
            Select(0, Entries.Count);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            Push("chocobo-claim-result");
            SetSystemMessage(() => ChocoboPresentationText.FromException(exception).Format(SystemText));
        }
    }

    private async void BrowseChocoboSaveAsync(Action<string> accept)
    {
        if (browseChocoboSave is null || !IsOpen)
        {
            return;
        }
        long request = ++chocoboPickerRequest;
        string source = ScreenId;
        bool leftSource = false;
        void ScreenChanged(string _) => leftSource = true;
        bool IsCurrent() => request == chocoboPickerRequest && !leftSource && IsOpen && ScreenId == source && !IsFixtureContext && IsSettingsTitle?.Invoke() != true;
        ScreenOpened += ScreenChanged;
        try
        {
            if (await browseChocoboSave() is { } path && IsCurrent())
            {
                accept(path);
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (IsCurrent())
            {
                ShowChocoboJourneyError(exception);
                _view = null;
            }
        }
        finally
        {
            ScreenOpened -= ScreenChanged;
        }
    }

    private bool ExecuteChocoboWorldAction(MenuAction action)
    {
        if (!action.Kind.StartsWith("chocobo-", StringComparison.Ordinal))
        {
            return false;
        }
        if (IsFixtureContext || IsSettingsTitle?.Invoke() == true)
        {
            SetSystemMessage(() => SystemText("settings.chocobo.playthrough-required", "Chocobo World reward transfers require an active playthrough."));
            return true;
        }
        try
        {
            switch (action.Kind)
            {
                case "chocobo-journey-enter":
                    EnterChocoboJourney(false);
                    break;
                case "chocobo-journey-attach":
                    EnterChocoboJourney(true);
                    break;
                case "chocobo-journey-attach-confirm":
                    ConfirmChocoboJourneyAttachment();
                    break;
                case "chocobo-journey-home-commit":
                    CommitChocoboJourneyHome();
                    break;
                case "chocobo-import-open":
                    chocoboSources = discoverChocoboSaves?.Invoke() ?? [];
                    Push("chocobo-sources");
                    break;
                case "chocobo-import-browse" when ScreenId == "chocobo-sources":
                    BrowseChocoboSaveAsync(path => Execute(new("chocobo-import-preview", path)));
                    break;
                case "chocobo-import-preview":
                    chocoboImport = previewChocoboImport?.Invoke(action.SubjectId);
                    Push("chocobo-import-preview");
                    Select(0, Entries.Count);
                    break;
                case "chocobo-association-open" when ScreenId == "chocobo-import-preview" && chocoboImport?.RequiresAssociationReview == true:
                    Push("chocobo-association-review");
                    Select(0, Entries.Count);
                    break;
                case "chocobo-association-confirm" when ScreenId == "chocobo-association-review" && reviewChocoboAssociation is not null:
                    chocoboImport = reviewChocoboAssociation();
                    Back();
                    Select(0, Entries.Count);
                    break;
                case "chocobo-import-commit" when ScreenId == "chocobo-import-preview" && chocoboImport?.CanImport == true:
                    string importMessage = commitChocoboImport?.Invoke() ?? SystemText("ui.executechocoboworldaction.importmessage.import.is.unavailable", "Import is unavailable.");
                    chocoboImport = null;
                    Back();
                    Push("chocobo-result");
                    SetSystemMessage(() => readChocoboResultText?.Invoke()?.Format(SystemText) ?? importMessage);
                    _liveData = null;
                    break;
                case "chocobo-claim-commit" when ScreenId == "chocobo-claim" && chocoboClaim?.CanClaim == true:
                    string claimMessage = commitChocoboClaim?.Invoke() ?? SystemText("ui.executechocoboworldaction.claimmessage.claim.is.unavailable", "Claim is unavailable.");
                    chocoboClaim = null;
                    Back();
                    Push("chocobo-claim-result");
                    SetSystemMessage(() => readChocoboResultText?.Invoke()?.Format(SystemText) ?? claimMessage);
                    _liveData = null;
                    break;
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            Push(action.Kind == "chocobo-claim-commit" ? "chocobo-claim-result" : "chocobo-result");
            SetSystemMessage(() => ChocoboPresentationText.FromException(exception).Format(SystemText));
        }
        return true;
    }
}
