using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private string pendingAngeloOwner = "";

    private bool PendingAngeloIsValid()
    {
        return Character?.Id == pendingAngeloOwner && (IsDemo || Data.SupportedActions.Contains("angelo-learn") && MenuCatalog.VisibleLimitMoves(this, MenuCatalog.LimitCharacter(this, "Combine")).Any(move => move.Id == PendingAngeloMove && move.Learned == true));
    }

    private void RefreshStatusSelection(string? selected, int previousIndex)
    {
        if (ScreenId == "status-angelo-warning" && !PendingAngeloIsValid() || MenuCatalog.LimitFamilyForScreen(ScreenId) is not null && !MenuCatalog.HasStatusRoute(this, ScreenId))
        {
            ReconcileStatusSubject();
            return;
        }
        int index = Entries.ToList().FindIndex(entry => entry.Id == selected);
        _selections[ScreenId] = index >= 0 ? index : Math.Clamp(previousIndex, 0, Math.Max(0, Entries.Count - 1));
    }

    private void ReconcileStatusSubject()
    {
        if (!ScreenId.StartsWith("status", StringComparison.Ordinal))
        {
            return;
        }
        Message = "";
        PendingAngeloMove = "";
        pendingAngeloOwner = "";
        if (ScreenId == "status-angelo-warning" || MenuCatalog.LimitFamilyForScreen(ScreenId) is not null && !MenuCatalog.HasStatusRoute(this, ScreenId))
        {
            while (_history.Count > 0 && _history.Peek().StartsWith("status-", StringComparison.Ordinal) && _history.Peek() != "status-limit")
            {
                _history.Pop();
            }
            if (_history.Count > 0 && _history.Peek() == "status-limit")
            {
                _history.Pop();
            }
            ScreenId = "status-limit";
            ScreenOpened?.Invoke(ScreenId);
        }
        _selections[ScreenId] = Math.Clamp(SelectedIndex, 0, Math.Max(0, Entries.Count - 1));
    }

    private UiElement BuildNativeStatus()
    {
        bool overview = ScreenId == "status";
        bool stats = ScreenId == "status-stats";
        bool information = ScreenId == "status-info";
        bool summary = overview || stats || information;
        string title = overview ? SystemText("ui.buildnativestatus.nativecollectionpage.status", "Status") : stats ? SystemText("ui.register.entry.help.stats", "Stats") : information ? SystemText("ui.register.entry.help.information", "Information") : MenuCatalog.StatusPageTitle(this);
        string help = Message.Length > 0 ? Message : ScreenId == "status-angel-wing" ? string.Join("\n", MenuCatalog.AngelWingDetails(this)) : SelectedEntry?.Help ?? SystemText("status.help.browse", "View recorded character information.");
        if (Message.Length == 0 && SelectedEntry is null)
        {
            help = stats ? SystemText("ui.register.entry.help.view.stats.and.equipped.junctions", "View stats and equipped junctions.") : information ? SystemText("ui.register.entry.help.weapon.experience.and.conditions", "Weapon, experience and conditions.") : ScreenId == "status-angel-wing" ? help : SystemText("status.limit.no-known-techniques", "No known techniques.");
        }
        if (ScreenId == "status-angelo-warning")
        {
            help = CurrentScreen.Help + "\n" + help;
        }
        UiLabel? selectedTitle = null;
        if (!summary && ScreenId != "status-angelo-warning" && SelectedEntry is { } selected)
        {
            selectedTitle = Label(selected.Label, 29, UiTextFlow.Wrap);
            selectedTitle.Id = "status-selected-title";
        }
        UiLabel description = Label(help, 21, UiTextFlow.Wrap);
        description.Id = "status-help";
        UiScrollPanel helpScroll = new() { Id = "status-help-scroll", MeasureContent = true };
        helpScroll.Children.Add(description);
        UiElement helpContent = new StatusHelpContent(selectedTitle, helpScroll, summary ? null : BuildStatusIdentity(true), TextScale);
        UiPanel helpPanel = Panel(SystemText("ui.nativecollectionpage.panel.help", "HELP"), helpContent);
        helpPanel.DrawBackground = false;
        helpPanel.CaptionHeight = Math.Max(helpPanel.CaptionHeight, CreateTheme().CaptionContentHeight(helpPanel.CaptionFontSize));
        UiLabel titleLabel = Label(title, 27, UiTextFlow.Wrap);
        titleLabel.Id = "status-title";
        titleLabel.HorizontalAlignment = UiAlignment.End;
        UiScrollPanel titleScroll = new() { Id = "status-title-scroll", MeasureContent = true };
        titleScroll.Children.Add(titleLabel);
        UiLabel[] referenceTitles =
        [
            Label(SystemText("ui.buildnativestatus.nativecollectionpage.status", "Status"), 27),
            Label(SystemText("ui.register.entry.help.stats", "Stats"), 27),
            Label(SystemText("ui.register.entry.help.information", "Information"), 27),
            Label(SystemText("ui.buildnativestatus.panel.limit.break", "Limit Break"), 27)
        ];
        UiElement hero = summary ? new StatusHero(BuildStatusPortrait(), BuildStatusIdentity(false), TextScale) : BuildStatusPortrait();
        hero.Id = "status-hero";
        UiPanel titlePanel = Panel(null, titleScroll);
        titlePanel.DrawBackground = false;
        StatusHeader header = new(helpPanel, titlePanel, titleLabel, referenceTitles, summary ? null : hero, TextScale) { ExpandPortrait = !summary && Entries.Count == 0 };
        UiElement body = overview ? BuildStatusOverview() : stats ? BuildStatusStats() : information ? BuildStatusInformation() : BuildStatusTechniques();
        UiElement bodyContainer = new() { Id = "status-body" };
        bodyContainer.Children.Add(body);
        return new StatusComposition(header, summary ? hero : null, bodyContainer, BuildStatusFooter(), TextScale) { Id = "status-composition" };
    }

    private UiElement BuildStatusFooter()
    {
        string character = CharacterChoices.Count > 1 ? CurrentBindingText(ControlAction.RotateLeft) + " " + CurrentBindingText(ControlAction.RotateRight) + "  " + SystemText("guardian.category.character", "Character") : "";
        List<string> actions = [];
        if (Entries.Count > 1)
        {
            string directions = CurrentBindingText(ControlAction.MoveUp) + " " + CurrentBindingText(ControlAction.MoveDown);
            if (ScreenId != "status")
            {
                directions += " " + CurrentBindingText(ControlAction.MoveLeft) + " " + CurrentBindingText(ControlAction.MoveRight);
            }
            actions.Add(directions + "  " + SystemText("status.controls.select", "Select"));
        }
        if (SelectedEntry is { Enabled: true } selected && (selected.Action is not null || selected.Destination is not null))
        {
            actions.Add(CurrentBindingText(ControlAction.Confirm) + "  " + SystemText("status.controls.confirm", "Confirm"));
        }
        actions.Add(CurrentBindingText(ControlAction.Cancel) + "  " + SystemText("common.back", "Back"));
        UiScrollPanel footer = new() { Id = "status-footer", MeasureContent = true };
        footer.Children.Add(new StatusFooter(Label(character, 16, UiTextFlow.Wrap), Label(string.Join("   ", actions), 16, UiTextFlow.Wrap), TextScale));
        return footer;
    }

    private UiElement BuildStatusIdentity(bool compact)
    {
        UiStack identity = new() { Id = "status-identity-content", UseMeasuredSizes = true, Gap = 3 * TextScale };
        UiLabel name = Label(Character?.Name ?? "--", compact ? 23 : 36, UiTextFlow.Wrap);
        name.Id = "status-name";
        identity.Children.Add(name);
        UiLabel vitals = HitPointLabel(FormatSystemText("status.identity.level-hp", "Lv {0}   HP {1}", Number(Character?.Level), Character is null ? "--" : Hp(Character)), compact ? 18 : 24, Character);
        vitals.Id = "status-vitals";
        vitals.TextFlow = UiTextFlow.Wrap;
        identity.Children.Add(vitals);
        UiScrollPanel identityScroll = new() { Id = "status-identity", MeasureContent = true };
        identityScroll.Children.Add(identity);
        bool angelo = ScreenId == "status-angelo" && MenuCatalog.VisibleLimitMoves(this, MenuCatalog.LimitCharacter(this, "Combine")).Any();
        if (angelo)
        {
            UiImage dog = Artwork(UiImageKind.AngeloPortrait, 0);
            dog.Source = dog.Source is { } source ? source with { Treatment = UiImageTreatment.FeatheredPortrait } : null;
            dog.Id = "status-angelo-portrait";
            dog.Height = 48 * TextScale;
            return new StatusCompanionIdentity(identityScroll, dog, TextScale);
        }
        return identityScroll;
    }
}
