using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal sealed record SettingsAction(string Label, Action Invoke);

    private IReadOnlyList<SettingsAction> settingsActions = [];
    private IReadOnlyList<SettingsAction>? settingsActionChoices;
    private string? settingsModelOption;
    private string? settingsModalFocus;
    private bool settingsModelCloseUp;
    private UiElement? settingsFullscreenModel;
    private bool restoreSettingsModalScroll;

    internal int SettingsModalVersion { get; private set; }
    internal bool IsSettingsModalOpen => settingsModelOption is not null || settingsActionChoices is not null;

    private SettingsAction BindingSettingsAction(MenuAction binding) => new(SettingsText("binding-options", "Binding options"), () => OpenBindingOptions(binding));

    internal void InvokeSettingsActions(IReadOnlyList<SettingsAction> actions)
    {
        switch (actions.Count)
        {
            case 0:
                return;
            case 1:
                actions[0].Invoke();
                return;
            default:
                settingsActionChoices = actions;
                SettingsModalChanged();
                SoundRequested?.Invoke(MenuSound.Confirm);
                return;
        }
    }

    private void OpenSettingsModel(string id)
    {
        if (SelectedEntry is not { Enabled: true } entry || entry.Id != id || !TryGetSettingsModel(id, out SettingsModelKind model) || !SettingsModelAvailable(model))
        {
            return;
        }
        settingsModelOption = id;
        settingsModelCloseUp = false;
        settingsModalFocus = null;
        SettingsModalChanged();
        SoundRequested?.Invoke(MenuSound.Confirm);
    }

    private void SettingsModalChanged()
    {
        SettingsModalVersion++;
        _view = null;
    }

    private bool DismissSettingsModal(bool returnToSettings = true)
    {
        if (!IsSettingsModalOpen)
        {
            return false;
        }
        settingsModelOption = null;
        settingsActionChoices = null;
        settingsModalFocus = null;
        settingsFullscreenModel = null;
        restoreSettingsModalScroll = returnToSettings;
        SettingsModalChanged();
        return true;
    }

    private bool NavigateSettingsModal(MenuInput input)
    {
        if (!IsSettingsModalOpen)
        {
            return false;
        }
        if (input == MenuInput.Cancel)
        {
            Back();
            return true;
        }
        if (settingsModelOption is not null && input is MenuInput.Left or MenuInput.Right)
        {
            ChangeSettingsModelValue(input == MenuInput.Left ? -1 : 1);
            return true;
        }
        UiView view = BuildView();
        switch (input)
        {
            case MenuInput.Confirm:
                view.Key(UiKey.Confirm);
                break;
            case MenuInput.Tab:
            case MenuInput.ReverseTab:
            case MenuInput.Up:
            case MenuInput.Down:
                UiElement[] controls = FocusableDescendants(view.Root).ToArray();
                int current = Array.IndexOf(controls, view.FocusedElement);
                int direction = input is MenuInput.ReverseTab or MenuInput.Up ? -1 : 1;
                view.Focus(controls[(current + direction + controls.Length) % controls.Length]);
                break;
        }
        return true;
    }

    private void ChangeSettingsModelValue(int direction)
    {
        if (SelectedEntry?.Id == settingsModelOption)
        {
            ChangeSetting(direction);
        }
    }

    private void SetSettingsModelCloseUp(bool closeUp)
    {
        if (settingsModelCloseUp == closeUp)
        {
            return;
        }
        settingsModelCloseUp = closeUp;
        _view = null;
    }

    private bool TryGetSettingsModel(string id, out SettingsModelKind model)
    {
        if (id == "Anti-aliasing")
        {
            model = Ff7Settings ? SettingsModelKind.BattleCloud : SettingsModelKind.BattleSquall;
            return true;
        }
        model = SettingsModelKind.FieldSquall;
        return !Ff7Settings && id == "Native field shadows";
    }

    private bool SettingsModelAvailable(SettingsModelKind model) => DrawSettingsModel is not null && IsSettingsModelAvailable?.Invoke(model) != false;

    private int RequestedSettingsModelSamples() => ConfigValue("Anti-aliasing") switch { "MSAA 2x" => 2, "MSAA 4x" => 4, "MSAA 8x" => 8, _ => 0 };

    private string SettingsModelValue(string id)
    {
        string value = ConfigValue(id);
        string localized = LocalizeSettingValue(id, value);
        if (id == "Anti-aliasing" && ReadEffectiveMsaaSamples is { } readEffective)
        {
            int requested = RequestedSettingsModelSamples();
            int effective = readEffective(requested);
            if (effective < requested)
            {
                string effectiveLabel = effective > 1 ? FormatSystemText("settings.preview.msaa-value", "MSAA {0}\u00d7", effective) : LocalizeSettingValue(id, "Off");
                return FormatSystemText("settings.preview.msaa-limited", "{0} ({1} active)", localized, effectiveLabel);
            }
        }
        return localized;
    }

    private UiElement BuildSettingsModel(string option, SettingsModelKind model, bool closeUp)
    {
        int requested = RequestedSettingsModelSamples();
        bool shadows = ConfigValue("Native field shadows") == "On";
        return new SettingsModelSurface((canvas, bounds) =>
        {
            if (SettingsModelAvailable(model))
            {
                DrawSettingsModel?.Invoke(canvas, bounds, model, requested, shadows, closeUp);
            }
            else
            {
                string unavailable = SystemText("settings.preview.model-unavailable", "Model preview unavailable");
                canvas.Text(unavailable, 17 * TextScale, bounds.Inset(5), new UiColor(28, 29, 30), UiAlignment.Center, UiTextFlow.Wrap);
            }
        }) { Id = "settings-model-" + option };
    }

    private UiElement BuildSettingsModelModal()
    {
        string id = settingsModelOption!;
        TryGetSettingsModel(id, out SettingsModelKind model);
        var modal = new SettingsModelSurface { Id = "settings-model-fullscreen" };
        var body = new UiGrid();
        body.RowDefinitions.Add(UiGridLength.Auto);
        body.RowDefinitions.Add(UiGridLength.Star());
        body.ColumnDefinitions.Add(UiGridLength.Star());
        modal.Children.Add(body);

        var bar = new UiGrid { Gap = 4 };
        bar.RowDefinitions.Add(UiGridLength.Auto);
        bar.ColumnDefinitions.Add(UiGridLength.Auto);
        bar.ColumnDefinitions.Add(UiGridLength.Auto);
        bar.ColumnDefinitions.Add(UiGridLength.Star());
        bar.ColumnDefinitions.Add(UiGridLength.Auto);
        bar.ColumnDefinitions.Add(UiGridLength.Auto);
        Place(bar, Panel(null, Label(ConfigLabel(id), 18, UiTextFlow.Wrap)), 0);

        var picker = new UiGrid { Gap = 2 };
        picker.RowDefinitions.Add(UiGridLength.Auto);
        picker.ColumnDefinitions.Add(UiGridLength.Pixel(42 * TextScale));
        picker.ColumnDefinitions.Add(UiGridLength.Auto);
        picker.ColumnDefinitions.Add(UiGridLength.Pixel(42 * TextScale));
        Place(picker, SettingsModelArrow("settings-model-previous", "\u2039", -1), 0);
        Place(picker, Panel(null, Label(SettingsModelValue(id), 18, UiTextFlow.Wrap)), 0, 1);
        Place(picker, SettingsModelArrow("settings-model-next", "\u203a", 1), 0, 2);
        Place(bar, picker, 0, 1);
        if (id == "Anti-aliasing")
        {
            string zoom = settingsModelCloseUp ? SystemText("settings.preview.zoom-fit", "Fit") : SystemText("settings.preview.zoom-close", "Close-up");
            Place(bar, SettingsCommand("settings-model-zoom", zoom, () => SetSettingsModelCloseUp(!settingsModelCloseUp)), 0, 3);
        }
        Place(bar, SettingsCommand("settings-modal-back", SettingsModalBackLabel(), Back), 0, 4);
        Place(body, bar, 0);

        settingsFullscreenModel = BuildSettingsModel(id, model, settingsModelCloseUp);
        Place(body, settingsFullscreenModel, 1);
        return modal;
    }

    private UiButton SettingsModelArrow(string id, string glyph, int direction)
    {
        UiButton arrow = SettingsCommand(id, glyph, () => ChangeSettingsModelValue(direction));
        arrow.TextFlow = UiTextFlow.SingleLine;
        arrow.TextInset = 16 * TextScale;
        arrow.PointerSize = 10 * TextScale;
        return arrow;
    }

    private string SettingsModalBackLabel() => FormatSystemText("settings.workspace.back-binding", "{0} Back", CurrentBindingText(ControlAction.Cancel));

    private UiElement BuildSettingsActionChooser()
    {
        var modal = new UiPanel { Id = "settings-action-chooser", Padding = new UiThickness(0), CaptionHeight = 0 };
        var center = new UiAnchorPanel();
        UiStack choices = SettingsStack("settings-action-choices");
        choices.Children.Add(Label(SettingsText("actions", "Actions"), 23, UiTextFlow.Wrap));
        foreach (SettingsAction action in settingsActionChoices!)
        {
            choices.Children.Add(SettingsCommand($"settings-action-{choices.Children.Count}", action.Label, () =>
            {
                DismissSettingsModal();
                action.Invoke();
            }));
        }
        choices.Children.Add(SettingsCommand("settings-modal-back", SettingsModalBackLabel(), Back));
        var panel = Panel(null, choices);
        panel.Anchors = new UiAnchors(0.2f, 0.12f, 0.8f, 0.88f);
        center.Children.Add(panel);
        modal.Children.Add(center);
        return modal;
    }

    private UiView BuildSettingsModalView()
    {
        UiElement modal = settingsModelOption is null ? BuildSettingsActionChooser() : BuildSettingsModelModal();
        var view = new UiView(modal) { ViewportMode = UiViewportMode.Expand, DesignWidth = 1280, DesignHeight = 720, Cancel = Back };
        _view = view;
        view.Resize(junctionViewportWidth, junctionViewportHeight);
        UiElement[] controls = FocusableDescendants(modal).ToArray();
        foreach (UiElement control in controls)
        {
            control.FocusChanged = focused =>
            {
                if (focused)
                {
                    settingsModalFocus = control.Id;
                }
            };
        }
        view.Focus(controls.FirstOrDefault(control => control.Id == settingsModalFocus) ?? controls.FirstOrDefault(control => control.Id == (settingsModelOption is null ? "settings-action-1" : "settings-model-next")));
        return view;
    }

    private sealed class SettingsModelSurface(Action<IUiCanvas, UiRect>? draw = null) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Fill(Bounds, SettingsModelAppearance.Background);
            draw?.Invoke(canvas, Bounds);
        }
    }
}
