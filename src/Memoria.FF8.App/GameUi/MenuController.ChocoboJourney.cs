using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

internal sealed record ChocoboJourneyMenuStatus(bool ShowMainEntry, bool Resume, bool Attach, string? UnavailableReason, bool FallbackPresentation = false);
internal sealed record ChocoboJourneyAttachmentReview(int SlotBokoId, int CompanionBokoId, Action Confirm);

public sealed partial class MenuController
{
    internal const string ChocoboAttachmentReviewScreen = "chocobo-journey-attachment-review";
    private Func<ChocoboJourneyMenuStatus>? readChocoboJourney;
    private Func<string?, ChocoboJourneyAttachmentReview?>? enterChocoboJourney;
    private Func<ChocoboPresentationText?>? readChocoboJourneyRequirement;
    private Func<ChocoboPresentationText>? commitChocoboJourneyHome;
    private ChocoboJourneyAttachmentReview? chocoboJourneyAttachmentReview;

    internal void ConnectChocoboJourney(Func<ChocoboJourneyMenuStatus> read, Func<string?, ChocoboJourneyAttachmentReview?> enter, Func<ChocoboPresentationText> commitHome, Func<ChocoboPresentationText?>? readRequirement = null)
    {
        readChocoboJourney = read;
        enterChocoboJourney = enter;
        readChocoboJourneyRequirement = readRequirement;
        commitChocoboJourneyHome = commitHome;
    }

    private ChocoboJourneyMenuStatus? ChocoboJourneyStatus => IsFixtureContext || IsSettingsTitle?.Invoke() == true ? null : readChocoboJourney?.Invoke();

    internal IEnumerable<MenuEntry> MainChocoboJourneyEntries()
    {
        if (ChocoboJourneyStatus is { ShowMainEntry: true } status)
        {
            yield return ChocoboJourneyEntry("chocobo-journey", SystemText("chocobo.journey.title", "Chocobo World"), status, showFallbackHelp: false);
        }
    }

    private MenuEntry ChocoboJourneyEntry(string id, string label, ChocoboJourneyMenuStatus status, bool showFallbackHelp = true)
    {
        string help = ChocoboJourneyHelp(status, showFallbackHelp, attachment: false);
        return new(id, label, help, "chocobo-journey", Enabled: status.UnavailableReason is null) { DisabledReason = status.UnavailableReason };
    }

    private string ChocoboJourneyHelp(ChocoboJourneyMenuStatus status, bool showFallbackHelp, bool attachment)
    {
        if (status.UnavailableReason is { } reason)
        {
            return reason;
        }
        if (showFallbackHelp && status.FallbackPresentation)
        {
            return ChocoboJourneyFallbackHelp();
        }
        return attachment
            ? SystemText("chocobo.journey.attach.help", "Boko is already away. Choose the companion save for this journey.")
            : SystemText("chocobo.journey.help", "Open Boko's journey.");
    }

    private string ChocoboJourneyFallbackHelp()
    {
        return SystemText("chocobo.journey.fallback.help", "Simplified graphics without original music. Set MEMORIA_FF8_CHOCOBO_WORLD_EXE to the Classic Chocobo_EN.exe path and restart Memoria.");
    }

    private void RegisterChocoboJourneyScreen()
    {
        Register(new MenuScreenDefinition
        {
            Id = "chocobo-journey",
            Title = "Chocobo World",
            TitleText = menus => menus.SystemText("chocobo.journey.title", "Chocobo World"),
            Help = "Open Boko's journey.",
            HelpText = menus => menus.SystemText("chocobo.journey.help", "Open Boko's journey."),
            Entries = _ => ChocoboJourneyActions()
        });
        Register(new MenuScreenDefinition
        {
            Id = ChocoboAttachmentReviewScreen,
            Title = "Review Boko's ID",
            TitleText = menus => menus.SystemText("chocobo.journey.attach.review.title", "Review Boko's ID"),
            Help = "Confirm which Boko ID to use for this journey.",
            HelpText = menus => menus.SystemText("chocobo.journey.attach.review.help", "Confirm which Boko ID to use for this journey."),
            Entries = _ => [
                new("cancel", SystemText("ui.registerchocoboworldscreens.entry.label.cancel", "Cancel"), "", Action: new("menu-back")),
                new("attach", SystemText("chocobo.journey.attach.review.confirm", "Use companion's ID"), "", Action: new("chocobo-journey-attach-confirm"), Enabled: chocoboJourneyAttachmentReview is not null)
            ],
            Details = _ => chocoboJourneyAttachmentReview is { } review
                ? [ChocoboText.Create("chocobo.header.boko-ids", review.CompanionBokoId, review.SlotBokoId).Format(SystemText)]
                : [Message]
        });
        Register(new MenuScreenDefinition
        {
            Id = "chocobo-journey-home",
            Title = "Bring Boko home",
            TitleText = menus => menus.SystemText("chocobo.journey.home", "Bring Boko home"),
            Help = "Review Boko's finds.",
            HelpText = menus => menus.SystemText("chocobo.journey.home.review", "Review Boko's finds."),
            Entries = _ => [
                new("cancel", SystemText("ui.registerchocoboworldscreens.entry.label.cancel", "Cancel"), SystemText("chocobo.journey.resume", "Resume journey"), Action: new("menu-back")),
                new("home", SystemText("chocobo.journey.home", "Bring Boko home"), ChocoboImportReason(chocoboImport) ?? SystemText("chocobo.journey.home.review", "Review Boko's finds."), Action: new("chocobo-journey-home-commit"), Enabled: chocoboImport?.CanImport == true)
            ],
            BuildContent = (menus, root) => menus.BuildChocoboImportPreview(root)
        });
        Register(new MenuScreenDefinition
        {
            Id = "chocobo-journey-home-result",
            Title = "Chocobo World",
            TitleText = menus => menus.SystemText("chocobo.journey.title", "Chocobo World"),
            Help = "Boko is home.",
            HelpText = menus => menus.SystemText("chocobo.journey.home.complete", "Boko is home."),
            Entries = _ => [new("close", SystemText("ui.registerchocoboworldscreens.entry.label.close", "Close"), SystemText("chocobo.journey.home.complete", "Boko is home."), Action: new("menu-back"))],
            Details = _ => [Message]
        });
    }

    private IReadOnlyList<MenuEntry> ChocoboJourneyActions()
    {
        if (ChocoboJourneyStatus is not { } status)
        {
            return [];
        }
        bool enabled = status.UnavailableReason is null;
        string help = ChocoboJourneyHelp(status, showFallbackHelp: true, attachment: status.Attach);
        if (status.Attach)
        {
            return [new("chocobo-journey-attach", SystemText("chocobo.journey.attach", "Choose companion save…"), help, Action: new("chocobo-journey-attach"), Enabled: enabled) { DisabledReason = status.UnavailableReason }];
        }
        string label = status.Resume ? SystemText("chocobo.journey.resume", "Resume journey") : SystemText("chocobo.journey.depart", "Send Boko into the world");
        return [new("chocobo-journey-enter", label, help, Action: new("chocobo-journey-enter"), Enabled: enabled) { DisabledReason = status.UnavailableReason }];
    }

    private void EnterChocoboJourney(bool attach)
    {
        if (enterChocoboJourney is not { } enter || !IsOpen || ScreenId != "chocobo-journey" || ChocoboJourneyStatus is not { UnavailableReason: null } status || status.Attach != attach)
        {
            return;
        }
        if (readChocoboJourneyRequirement?.Invoke() is { } requirement)
        {
            ShowChocoboWorldRequirement(requirement);
            return;
        }
        if (attach)
        {
            BrowseChocoboSaveAsync(path =>
            {
                if (ChocoboJourneyStatus is { Attach: true, UnavailableReason: null } && enter(path) is { } review)
                {
                    ShowChocoboJourneyAttachmentReview(review);
                }
            });
            return;
        }
        try
        {
            enter(null);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ShowChocoboJourneyError(exception);
        }
    }

    private void ShowChocoboJourneyError(Exception exception)
    {
        ChocoboPresentationText reason = ChocoboPresentationText.FromException(exception);
        if (reason.SemanticId == "chocobo.journey.required-files")
        {
            ShowChocoboWorldRequirement(reason);
            return;
        }
        SetSystemMessage(() => reason.Format(SystemText));
    }

    private void ShowChocoboJourneyAttachmentReview(ChocoboJourneyAttachmentReview review)
    {
        Push(ChocoboAttachmentReviewScreen);
        chocoboJourneyAttachmentReview = review;
        Select(0, Entries.Count);
        void ClearReview(string _)
        {
            chocoboJourneyAttachmentReview = null;
            ScreenOpened -= ClearReview;
        }
        ScreenOpened += ClearReview;
    }

    private void ConfirmChocoboJourneyAttachment()
    {
        if (!IsOpen || ScreenId != ChocoboAttachmentReviewScreen || chocoboJourneyAttachmentReview is not { } review)
        {
            return;
        }
        chocoboJourneyAttachmentReview = null;
        try
        {
            review.Confirm();
            Back();
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ShowChocoboJourneyError(exception);
            Select(0, Entries.Count);
        }
    }

    internal void ShowChocoboJourneyHome(ChocoboImportReview review)
    {
        chocoboImport = review;
        Push("chocobo-journey-home");
        Select(0, Entries.Count);
    }

    private void CommitChocoboJourneyHome()
    {
        if (ScreenId != "chocobo-journey-home" || chocoboImport?.CanImport != true || commitChocoboJourneyHome is null)
        {
            return;
        }
        try
        {
            ChocoboPresentationText result = commitChocoboJourneyHome();
            chocoboImport = null;
            Back();
            Push("chocobo-journey-home-result");
            SetSystemMessage(() => result.Format(SystemText));
            InvalidateLiveData();
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
        {
            SetSystemMessage(() => ChocoboPresentationText.FromException(exception).Format(SystemText));
        }
    }
}
