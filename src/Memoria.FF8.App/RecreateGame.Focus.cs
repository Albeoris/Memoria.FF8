using System.Diagnostics;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private bool focusPaused;
    private bool windowActivityInitialized;
    private bool discardFocusElapsed;
    private bool focusDisposed;
    private bool inputWasFocused = true;

    protected override void OnActivated(object sender, EventArgs args)
    {
        base.OnActivated(sender, args);
        SetWindowActive(true);
    }

    protected override void OnDeactivated(object sender, EventArgs args)
    {
        SetWindowActive(false);
        base.OnDeactivated(sender, args);
    }

    private void SynchronizePhysicalInputFocus()
    {
        if (physicalInput.CanRead)
        {
            inputWasFocused = true;
        }
        else
        {
            ResetUnfocusedInput();
        }
    }

    private void ResetUnfocusedInput()
    {
        if (!inputWasFocused || focusDisposed)
        {
            return;
        }
        inputWasFocused = false;
        lightingEditor?.Poll(physicalInput.ReadKeyboard(), physicalInput.ReadMouse(), false, GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        keyboard.Read(default, default, false);
        movieSkipGesture.Reset();
        previousMenuWheel = null;
    }

    internal void SetWindowActive(bool active)
    {
        active |= fieldEditor is not null;
        if (focusDisposed)
        {
            return;
        }
        if (!active)
        {
            PauseChocoboJourneyInput();
            physicalInput.LoseFocus();
            ResetUnfocusedInput();
        }
        windowActivityInitialized = true;
        // Explicitly controlled diagnostic hosts must also work with a hidden window.
        bool pause = !active && options.ControlDirectory is null;
        if (focusPaused == pause)
        {
            return;
        }
        focusPaused = pause;
        presentationTiming.DiscardPendingTime();
        presentationPacer.Reset();
        ResetElapsedTime();
        if (pause)
        {
            gameMenus?.PauseModMediaForFocus();
        }
        SynchronizeFieldAudioPause();
        ff7Scene?.SetFocusPaused(TraceModalOpen || worldTransfer is not null || pause || updateSave.Paused);
        SynchronizeUiMoviePause();
        controllerFeedback?.Update(session.State.VibrationProcess, false, keyboard.Profile.Controller.VibrationEnabled);
        if (!pause)
        {
            // Game.Tick may already have sampled its elapsed time before the activation event.
            discardFocusElapsed = true;
            battleEntryCallbackStarted = Stopwatch.GetTimestamp();
        }
    }

    private void SynchronizeFieldAudioPause()
    {
        fieldAudio?.SetFocusPaused(fieldEditor?.Paused == true || TraceModalOpen || worldTransfer is not null || focusPaused || InFf7 || chocoboJourneyActive || gameMenus?.IsModMediaPreviewOpen == true);
    }

    private bool UpdateFocusPause()
    {
        if (!windowActivityInitialized)
        {
            SetWindowActive(IsActive);
        }
        if (focusPaused)
        {
            presentationPacer.RequestFrameLimit(30);
            SuppressDraw();
            return true;
        }
        if (discardFocusElapsed)
        {
            discardFocusElapsed = false;
            presentationTiming.DiscardPendingTime();
            ResetElapsedTime();
            return true;
        }
        return false;
    }

    protected override bool CanPresentFrame => worldTransfer?.CanDraw ?? !focusPaused;
}
