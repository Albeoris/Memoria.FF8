using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

internal sealed record ChocoboJourneyMenuStatus(bool ShowMainEntry, bool Resume, bool Attach, string? UnavailableReason);

public sealed partial class MenuController
{
    private Func<ChocoboJourneyMenuStatus>? readChocoboJourney;
    private Action<string?>? enterChocoboJourney;
    private Func<string>? commitChocoboJourneyHome;

    internal void ConnectChocoboJourney(Func<ChocoboJourneyMenuStatus> read, Action<string?> enter, Func<string> commitHome)
    {
        readChocoboJourney = read;
        enterChocoboJourney = enter;
        commitChocoboJourneyHome = commitHome;
    }

    private ChocoboJourneyMenuStatus? ChocoboJourneyStatus => IsFixtureContext || IsSettingsTitle?.Invoke() == true ? null : readChocoboJourney?.Invoke();

    internal IEnumerable<MenuEntry> MainChocoboJourneyEntries()
    {
        if (ChocoboJourneyStatus is { ShowMainEntry: true } status)
        {
            yield return ChocoboJourneyEntry("chocobo-journey", SystemText("chocobo.journey.title", "Chocobo World"), status);
        }
    }

    private MenuEntry ChocoboJourneyEntry(string id, string label, ChocoboJourneyMenuStatus status)
    {
        return new(id, label, status.UnavailableReason ?? SystemText("chocobo.journey.help", "Open Boko's journey."), "chocobo-journey", Enabled: status.UnavailableReason is null) { DisabledReason = status.UnavailableReason };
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
        if (status.Attach)
        {
            return [new("chocobo-journey-attach", SystemText("chocobo.journey.attach", "Choose companion save…"), status.UnavailableReason ?? SystemText("chocobo.journey.attach.help", "Boko is already away. Choose the companion save for this journey."), Action: new("chocobo-journey-attach"), Enabled: enabled) { DisabledReason = status.UnavailableReason }];
        }
        string label = status.Resume ? SystemText("chocobo.journey.resume", "Resume journey") : SystemText("chocobo.journey.depart", "Send Boko into the world");
        return [new("chocobo-journey-enter", label, status.UnavailableReason ?? SystemText("chocobo.journey.help", "Open Boko's journey."), Action: new("chocobo-journey-enter"), Enabled: enabled) { DisabledReason = status.UnavailableReason }];
    }

    private async void EnterChocoboJourneyAsync(bool attach)
    {
        if (enterChocoboJourney is null || ScreenId != "chocobo-journey" || ChocoboJourneyStatus is not { UnavailableReason: null } status || status.Attach != attach)
        {
            return;
        }
        try
        {
            if (!attach)
            {
                enterChocoboJourney(null);
                return;
            }
            if (browseChocoboSave is not null && await browseChocoboSave() is { } path)
            {
                enterChocoboJourney(path);
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            SetSystemMessage(() => ChocoboPresentationText.FromException(exception).Format(SystemText));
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
            string result = commitChocoboJourneyHome();
            chocoboImport = null;
            Back();
            Push("chocobo-journey-home-result");
            SetSystemMessage(() => readChocoboResultText?.Invoke()?.Format(SystemText) ?? result);
            InvalidateLiveData();
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
        {
            SetSystemMessage(() => ChocoboPresentationText.FromException(exception).Format(SystemText));
        }
    }
}
