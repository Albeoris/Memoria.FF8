using Memoria.FF8.Ui;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private static readonly TimeSpan SliderRepeatDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SliderRepeatInterval = TimeSpan.FromMilliseconds(50);

    private readonly record struct SliderTarget(string Screen, string? ControlId, string? EntryId, UiSlider? AnonymousControl, int ModalVersion);

    private SliderTarget? heldSliderTarget;
    private int sliderHoldDirection;
    private TimeSpan sliderPressedAt;
    private TimeSpan nextSliderRepeat;
    private long lastSliderInputFrame;

    internal void NavigateHorizontal(InputFrame input, KeyboardInput keyboard, long frame = 0)
    {
        if (!IsOpen || IsCapturingControls || input.MenuHorizontal == 0 && keyboard.MenuHorizontalHeld == 0)
        {
            NavigateHorizontal(input.MenuHorizontal, keyboard.MenuHorizontalPressed, keyboard.MenuHorizontalHeld, keyboard.SampleTime, frame);
            return;
        }
        UiElement? focused = BuildView().FocusedElement;
        bool discreteAction = focused is UiChoiceRow or UiToggleSettingRow or UiActionSettingRow or UiToggle || IsConfigSettingsScreen || IsHostSettingsScreen;
        int navigation = discreteAction && HorizontalSlider(out _) is null ? keyboard.MenuHorizontalAction : input.MenuHorizontal;
        NavigateHorizontal(navigation, keyboard.MenuHorizontalPressed, keyboard.MenuHorizontalHeld, keyboard.SampleTime, frame);
    }

    internal void NavigateHorizontal(int navigationDirection, int pressedDirection, int heldDirection, TimeSpan sampleTime, long frame = 0)
    {
        if (frame != 0 && frame - lastSliderInputFrame != 1)
        {
            CancelSliderRepeat();
        }
        lastSliderInputFrame = frame;
        if (!IsOpen || IsCapturingControls || heldDirection == 0 && navigationDirection == 0)
        {
            sliderHoldDirection = 0;
            CancelSliderRepeat();
            return;
        }

        UiSlider? slider = HorizontalSlider(out string? entryId);
        SliderTarget? target = slider is null ? null : new(ScreenId, slider.Id, entryId, slider.Id is null ? slider : null, SettingsModalVersion);
        if (pressedDirection != 0 && pressedDirection == heldDirection)
        {
            sliderHoldDirection = target.HasValue ? heldDirection : 0;
            heldSliderTarget = target;
            sliderPressedAt = sampleTime;
            nextSliderRepeat = sampleTime + SliderRepeatDelay;
            if (slider is not null)
            {
                AdjustHorizontalSlider(slider, heldDirection, 1);
                return;
            }
        }
        else if (heldDirection != sliderHoldDirection || target != heldSliderTarget)
        {
            CancelSliderRepeat();
        }

        if (heldSliderTarget.HasValue && slider is not null && sampleTime >= nextSliderRepeat)
        {
            TimeSpan heldFor = sampleTime - sliderPressedAt;
            int steps = heldFor.TotalSeconds >= 1.5 ? 8 : heldFor.TotalSeconds >= 1 ? 4 : 1;
            // Advance past missed intervals without replaying them after a slow frame.
            long lateTicks = (sampleTime - nextSliderRepeat).Ticks;
            nextSliderRepeat = sampleTime + TimeSpan.FromTicks(SliderRepeatInterval.Ticks - lateTicks % SliderRepeatInterval.Ticks);
            AdjustHorizontalSlider(slider, heldDirection, steps);
            return;
        }

        if (slider is null && sliderHoldDirection == 0 && navigationDirection != 0)
        {
            Navigate(navigationDirection < 0 ? MenuInput.Left : MenuInput.Right);
        }
    }

    private void CancelSliderRepeat()
    {
        heldSliderTarget = null;
    }

    private UiSlider? HorizontalSlider(out string? entryId)
    {
        entryId = null;
        if (IsSettingsModalOpen)
        {
            return null;
        }

        UiView view = BuildView();
        if (ScreenId == "new-game-plus-config" && view.FocusedElement is UiList { Id: "commands" } && SelectedEntry is { Enabled: true, Action.Kind: "ng-number" } entry)
        {
            entryId = entry.Id;
            return FocusableDescendants(view.Root).OfType<UiSlider>().FirstOrDefault(candidate => candidate.Id == "ng-selected-value" && candidate.CanAdjust && candidate.Visible);
        }

        return view.FocusedElement is UiSlider { CanAdjust: true } slider ? slider : null;
    }

    private void AdjustHorizontalSlider(UiSlider slider, int direction, int steps)
    {
        if (ScreenId == "quick-save-editor" && slider.Id == "quick-save-value")
        {
            ChangeQuickSaveDraft(direction * steps);
        }
        else if (IsConfigSettingsScreen && settingsPane == SettingsPane.Content && SelectedEntry is { Action.Kind: "config" } entry && entry.Id == slider.Id)
        {
            ChangeSetting(direction, steps);
        }
        else
        {
            slider.AdjustSteps(direction * steps);
        }
    }
}
