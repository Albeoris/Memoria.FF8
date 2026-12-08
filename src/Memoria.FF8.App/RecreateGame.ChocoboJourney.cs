using System.Diagnostics;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private enum ChocoboJourneyOverlay
    {
        None,
        Actions,
        Debug,
        PaletteMode,
        PaletteEditor,
        PalettePresets,
        PaletteColor
    }

    private readonly ChocoboJourneyClock chocoboJourneyClock = new();
    private ChocoboJourneyOverlay chocoboJourneyOverlay;
    private ChocoboJourneyAudio? chocoboJourneyAudio;
    private ChocoboImportPreview? chocoboJourneyHome;
    private int? chocoboJourneyControllerGeneration;
    private int chocoboJourneySelection;
    private bool chocoboJourneyActive;
    private bool? chocoboJourneyExecutableAvailable;
    private bool IsChocoboJourneyMenu => gameMenus?.ScreenId is "chocobo-journey-home" or "chocobo-claim" or "chocobo-claim-result";

    private ChocoboJourneyMenuStatus ReadChocoboJourneyMenu()
    {
        bool unlocked = session.State.PocketStation is { } pocket && (pocket.Flags & 1) != 0;
        bool memoria = session.State.GameplayPreferences.ChocoboWorldMode == ChocoboWorldMode.Memoria;
        bool resume = session.ChocoboWorldPlay is not null;
        bool unmatchedJourney = !resume && session.State.ChocoboWorldJourney?.IsAway == true;
        bool attach = !resume && !unmatchedJourney && ((session.State.PocketStation?.Flags ?? 0) & 2) != 0;
        ChocoboPresentationText? boundary = ChocoboWorldBoundaryUnavailableText;
        string? reason = boundary?.Format(LocalizeAuthored);
        if (reason is null && !memoria)
        {
            reason = LocalizeAuthored("chocobo.journey.mode", "Select Memoria before opening a journey.");
        }
        if (reason is null && !unlocked)
        {
            reason = LocalizeAuthored("chocobo.journey.locked", "Meet Boko in a Chocobo Forest to begin.");
        }
        if (reason is null && unmatchedJourney)
        {
            reason = LocalizeAuthored("chocobo.journey.association", "The stored journey belongs to a different Boko state. Load the matching FFVIII save to resume.");
        }
        if (reason is null && !CanOpenChocoboJourney())
        {
            reason = LocalizeAuthored("chocobo.journey.boundary", "Open the journey from the regular field or world map menu.");
        }
        if (reason is null)
        {
            chocoboJourneyExecutableAvailable ??= GameAssets.FindChocoboWorldExecutable(options.GameDirectory) is not null;
        }
        return new(unlocked && memoria, resume, attach, reason, FallbackPresentation: chocoboJourneyExecutableAvailable == false);
    }

    private bool CanOpenChocoboJourney()
    {
        if (world is null || worldTransfer is not null || battleEntryTransition is not null || world.HasPendingBattle || world.ActiveTripleTriad is not null || autoPlay?.Running == true || playerLoadTransition.Active || updateSave.Paused)
        {
            return false;
        }
        return session.State.Scene switch
        {
            SceneKind.Field => events?.CanOpenFieldMenu == true,
            SceneKind.WorldMap => session.State.World?.DrawPoint is null,
            _ => false
        };
    }

    private ChocoboJourneyAttachmentReview? EnterChocoboJourney(string? path)
    {
        return EnterChocoboJourney(path, reviewedHash: null);
    }

    private ChocoboJourneyAttachmentReview? EnterChocoboJourney(string? path, string? reviewedHash)
    {
        ChocoboJourneyMenuStatus status = ReadChocoboJourneyMenu();
        if (status.UnavailableReason is { } reason)
        {
            throw new InvalidOperationException(reason);
        }
        if (status.Attach && path is not null)
        {
            NativeChocoboWorldImport import = NativeChocoboWorldReader.ReadPcCompanion(ReadChocoboWorldFile(path));
            if (reviewedHash is not null && !string.Equals(reviewedHash, import.ContentSha256, StringComparison.Ordinal))
            {
                throw ChocoboText.Create("chocobo.import.source-changed").InvalidOperation();
            }
            Func<int, int?>? readReadiness = null;
            if (GameAssets.FindChocoboWorldExecutable(options.GameDirectory) is { } executablePath)
            {
                readReadiness = channel => NativeChocoboWorldAnimationState.TryReadReadinessTicks(executablePath, import.RawWorld.AsSpan(), import.SelectedBank, channel);
            }
            try
            {
                session.AttachChocoboWorld(import, readReadiness, reviewedIdentity: reviewedHash is not null);
            }
            catch (ChocoboWorldAttachmentReviewRequiredException exception) when (reviewedHash is null)
            {
                GameSession reviewedSession = session;
                GameState reviewedState = session.State;
                return new(exception.SlotBokoId, exception.CompanionBokoId, () =>
                {
                    if (gameMenus?.ScreenId != MenuController.ChocoboAttachmentReviewScreen || !ReferenceEquals(session, reviewedSession) || !ChocoboWorldTransfers.SameOwners(session.State, reviewedState))
                    {
                        throw ChocoboText.Create("chocobo.import.source-changed").InvalidOperation();
                    }
                    EnterChocoboJourney(path, import.ContentSha256);
                });
            }
        }
        else if (!status.Resume && !status.Attach && path is null)
        {
            session.StartChocoboWorld();
        }
        else if (!status.Resume || path is not null)
        {
            throw ChocoboText.Create("chocobo.journey.attach.help").InvalidOperation();
        }
        LoadChocoboJourneyResources();
        if (options.AudioEnabled)
        {
            chocoboJourneyAudio = CreateChocoboJourneyAudio(chocoboJourneyResources);
        }
        chocoboJourneyActive = true;
        chocoboJourneyOverlay = ChocoboJourneyOverlay.None;
        presentationTiming.DiscardPendingTime();
        gameMenus?.InvalidateLiveData();
        PauseChocoboJourneyInput();
        SynchronizeFieldAudioPause();
        chocoboJourneyAudio?.UpdatePlaybackState(null, session.ChocoboWorldPlay!, uiPreferences.SoundVolume);
        return null;
    }

    private void ExitChocoboJourney()
    {
        if (!chocoboJourneyActive)
        {
            return;
        }
        PauseChocoboJourneyInput();
        chocoboJourneyActive = false;
        chocoboJourneyHome = null;
        chocoboJourneyControllerGeneration = null;
        chocoboJourneyResources = null;
        chocoboNativeDisplay = null;
        chocoboJourneyAudio?.Dispose();
        chocoboJourneyAudio = null;
        chocoboPaletteColorDraft = null;
        chocoboJourneyOverlay = ChocoboJourneyOverlay.None;
        drainUiButtons = true;
        gameMenus?.InvalidateLiveData();
        SynchronizeFieldAudioPause();
        presentationTiming.DiscardPendingTime();
        ResetElapsedTime();
    }

    private void PauseChocoboJourneyInput()
    {
        if (!chocoboJourneyActive)
        {
            return;
        }
        chocoboJourneyClock.Reset();
        chocoboJourneyAudio?.Pause();
        ClearChocoboJourneyInput();
    }

    private void ClearChocoboJourneyInput()
    {
        if (!chocoboJourneyActive)
        {
            return;
        }
        if (session.ChocoboWorldPlay is not null)
        {
            session.ClearChocoboWorldInput();
        }
        keyboard.SuppressHeldUiInput();
        previousUiMousePressed = true;
        previousMenuWheel = null;
    }

    private void OpenChocoboJourneyHome()
    {
        PauseChocoboJourneyInput();
        chocoboJourneyOverlay = ChocoboJourneyOverlay.None;
        chocoboJourneyHome = null;
        try
        {
            using GameAssets assets = new(options.GameDirectory, resources: resourceHost?.Resources);
            EnsureLiveMenuCatalog();
            ChocoboImportPreview preview = session.PreviewChocoboWorldHome(assets.ReadNativeChocoboWorldTransferTable());
            chocoboJourneyHome = preview;
            gameMenus!.ShowChocoboJourneyHome(ChocoboWorldPresentation.Home(session.State, preview, itemId => liveMenuCatalog?.ItemName(itemId), itemId => liveMenuCatalog?.ItemIcon(itemId), world?.Events.Scene.Names.GetValueOrDefault(GameNames.BokoSubject)));
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
        {
            ChocoboPresentationText reason = ChocoboPresentationText.FromException(exception);
            gameMenus!.ShowChocoboJourneyHome(new([], [], false, reason.Fallback) { ReasonText = reason });
        }
    }

    private ChocoboPresentationText CommitChocoboJourneyHome()
    {
        ChocoboImportPreview preview = chocoboJourneyHome ?? throw ChocoboText.Create("chocobo.import.refresh-required").InvalidOperation();
        string result = session.CommitChocoboWorldHome(preview);
        ExitChocoboJourney();
        return preview.MessageText ?? ChocoboWorldPresentation.Literal(result);
    }

    private bool UpdateChocoboJourney(GameTime gameTime)
    {
        if (!chocoboJourneyActive)
        {
            return false;
        }
        long started = Stopwatch.GetTimestamp();
        try
        {
            if (TraceModalOpen || updateSave.Paused)
            {
                PauseChocoboJourneyInput();
                return true;
            }
            if (!physicalInput.CanRead)
            {
                if (!uiPreferences.PauseOnFocusLoss && !IsActive && !IsChocoboJourneyMenu && chocoboJourneyOverlay == ChocoboJourneyOverlay.None)
                {
                    AdvanceChocoboJourney(gameTime, ChocoboWorldButtons.None);
                }
                else
                {
                    PauseChocoboJourneyInput();
                }
                return true;
            }
            GamePadState pad = physicalInput.ReadController();
            if (controller is { } device)
            {
                if (chocoboJourneyControllerGeneration is int generation && generation != device.Generation)
                {
                    PauseChocoboJourneyInput();
                }
                chocoboJourneyControllerGeneration = device.Generation;
                keyboard.ControllerPresentation = device.Presentation;
                keyboard.ControllerGeneration = device.Generation;
            }
            keyboard.NativeButtonsOwnInput = false;
            keyboard.TextEntryEnabled = false;
            keyboard.NamingNavigationEnabled = false;
            keyboard.RecoveryNavigationEnabled = false;
            keyboard.GuardianEditorEnabled = false;
            keyboard.ModsManagerEnabled = false;
            InputFrame input = keyboard.Read(physicalInput.ReadKeyboard(), pad, true, journeyControls: !IsChocoboJourneyMenu && chocoboJourneyOverlay == ChocoboJourneyOverlay.None);
            MouseState mouse = physicalInput.ReadMouse();
            Point pointer = mouse.Position;
            bool pressed = mouse.LeftButton == ButtonState.Pressed;
            bool click = pressed && !previousUiMousePressed;
            previousUiMousePressed = pressed;
            if (!click)
            {
                foreach (TouchLocation touch in TouchPanel.GetState())
                {
                    if (touch.State == TouchLocationState.Pressed)
                    {
                        pointer = touch.Position.ToPoint();
                        click = true;
                        break;
                    }
                }
            }
            if (IsChocoboJourneyMenu)
            {
                UpdateChocoboJourneyMenu(input, pointer, click);
                return true;
            }

            if (keyboard.DebugRoomRequested)
            {
                bool closing = chocoboJourneyOverlay == ChocoboJourneyOverlay.Debug || IsChocoboJourneyPaletteOverlay;
                chocoboPaletteColorDraft = null;
                SetChocoboJourneyOverlay(closing ? ChocoboJourneyOverlay.None : ChocoboJourneyOverlay.Debug);
                return true;
            }
            if (IsChocoboJourneyPaletteOverlay)
            {
                UpdateChocoboJourneyPalette(input, pointer, click);
                return true;
            }
            if (input.Cancel || keyboard.GameMenuRequested || keyboard.PauseRequested)
            {
                SetChocoboJourneyOverlay(chocoboJourneyOverlay == ChocoboJourneyOverlay.None ? ChocoboJourneyOverlay.Actions : ChocoboJourneyOverlay.None);
                return true;
            }
            if (chocoboJourneyOverlay != ChocoboJourneyOverlay.None)
            {
                UpdateChocoboJourneyOverlay(input, pointer, click);
                return true;
            }
            if (click && GraphicsDevice.Viewport.Bounds.Contains(pointer))
            {
                SetChocoboJourneyOverlay(ChocoboJourneyOverlay.Actions);
                return true;
            }

            if (keyboard.JourneyControlCancelled)
            {
                chocoboJourneyClock.DiscardPendingInput();
                session.ClearChocoboWorldInput();
            }
            ChocoboWorldButtons held = ChocoboJourneyClock.ReadButtons(input, keyboard.HeldControlButtons, keyboard.JourneyControlHeld);
            AdvanceChocoboJourney(gameTime, held);
            return true;
        }
        finally
        {
            fieldAudio?.Update();
            base.Update(gameTime);
            metrics.Update(started);
        }
    }

    private void AdvanceChocoboJourney(GameTime gameTime, ChocoboWorldButtons held)
    {
        chocoboJourneyAudio?.Update(uiPreferences.SoundVolume);
        chocoboJourneyClock.Advance(gameTime.ElapsedGameTime, held, TickChocoboJourney);
        chocoboJourneyAudio?.UpdateMusic(uiPreferences.MusicVolume);
    }

    private void TickChocoboJourney(ChocoboWorldButtons held)
    {
        ChocoboWorldPlayState? before = session.ChocoboWorldPlay;
        session.TickChocoboWorld(held, chocoboNativeDisplay is { } native ? native.Advance : null);
        if (chocoboJourneyAudio is not null && before is not null && session.ChocoboWorldPlay is { } after)
        {
            chocoboJourneyAudio.UpdatePlaybackState(before, after, uiPreferences.SoundVolume);
        }
    }

    private ChocoboJourneyAudio CreateChocoboJourneyAudio(ChocoboWorldPresentationAssets? resources)
    {
        ChocoboJourneyInstalledAudio? installed = resourceHost is { Resources.Source.Edition: GameDataEdition.Remastered } host
            ? new(host.Resources, host.FindVorbisMusic)
            : null;
        string toolsDirectory = movieClock.ToolsDirectory;
        return new(audioOutput,
            id => resources?.TryGetWave(id, out var wave) == true ? wave : default,
            track => resources?.TryGetMusicStream(track, out var midi) == true ? midi : default,
            resources?.CompanionDirectory is { } companion ? token => ReadChocoboJourneyInstrumentBank(companion, token) : null)
        {
            FindMusicReplacement = resources is null ? null : resources.FindMusicReplacement,
            FindFallbackMusic = installed is null ? null : installed.FindMusic,
            ReadFallbackEffect = installed is null ? null : installed.ReadEffect,
            DecodeVorbis = (track, content, token) => ChocoboJourneyInstalledAudio.DecodeMusic(toolsDirectory, track, content, token)
        };
    }

    private static async Task<byte[]> ReadChocoboJourneyInstrumentBank(string gameDirectory, CancellationToken token)
    {
        using GameFileResources files = new(gameDirectory);
        return await File.ReadAllBytesAsync(files.ResolveDataFile("music/dmusic/FF8.dls"), token).ConfigureAwait(false);
    }

    private void UpdateChocoboJourneyMenu(InputFrame input, Point pointer, bool click)
    {
        MenuController menus = gameMenus!;
        if (input.Cancel || keyboard.GameMenuRequested || keyboard.PauseRequested)
        {
            menus.Navigate(MenuInput.Cancel);
        }
        else if (input.MenuVertical != 0)
        {
            menus.Navigate(input.MenuVertical < 0 ? MenuInput.Up : MenuInput.Down);
        }
        else if (input.MenuPage != 0)
        {
            menus.Navigate(input.MenuPage < 0 ? MenuInput.PageUp : MenuInput.PageDown);
        }
        else if (keyboard.UiTabRequested || keyboard.UiReverseTabRequested)
        {
            menus.Navigate(keyboard.UiReverseTabRequested ? MenuInput.ReverseTab : MenuInput.Tab);
        }
        else if (input.Confirm)
        {
            menus.Navigate(MenuInput.Confirm);
        }
        if (chocoboJourneyActive && IsChocoboJourneyMenu)
        {
            Viewport viewport = GraphicsDevice.Viewport;
            menus.PrepareViewport(viewport.Width, viewport.Height);
            var view = menus.BuildView();
            view.Resize(viewport.Width, viewport.Height);
            view.Pointer(pointer.X, pointer.Y, click);
        }
        if (!IsChocoboJourneyMenu)
        {
            chocoboJourneyHome = null;
            PauseChocoboJourneyInput();
        }
    }

    private void SetChocoboJourneyOverlay(ChocoboJourneyOverlay overlay)
    {
        PauseChocoboJourneyInput();
        chocoboJourneyOverlay = overlay;
        chocoboJourneySelection = 0;
    }

    private void UpdateChocoboJourneyOverlay(InputFrame input, Point mouse, bool click)
    {
        bool debug = chocoboJourneyOverlay == ChocoboJourneyOverlay.Debug;
        ChocoboJourneyLayout layout = ChocoboJourneyLayout.Measure(GraphicsDevice.Viewport.Bounds);
        int count = debug ? 4 : 3;
        int direction = input.MenuVertical;
        if (direction == 0 && (keyboard.UiTabRequested || keyboard.UiReverseTabRequested))
        {
            direction = keyboard.UiReverseTabRequested ? -1 : 1;
        }
        if (direction != 0)
        {
            chocoboJourneySelection = (chocoboJourneySelection + Math.Sign(direction) + count) % count;
        }
        if (click)
        {
            for (int item = 0; item < count; item++)
            {
                if (layout.OverlayRow(item, count).Contains(mouse))
                {
                    chocoboJourneySelection = item;
                    input = input with { Confirm = true };
                    break;
                }
            }
        }
        if (!input.Confirm && !(input.MenuHorizontal != 0 && debug && chocoboJourneySelection == 0))
        {
            return;
        }
        if (debug)
        {
            if (chocoboJourneySelection == 0)
            {
                session.ToggleChocoboWorldAutoBattle();
                PauseChocoboJourneyInput();
            }
            else if (chocoboJourneySelection == 1)
            {
                SetChocoboJourneyOverlay(ChocoboJourneyOverlay.None);
                gameMenus!.ShowChocoboClaim();
            }
            else if (chocoboJourneySelection == ChocoboJourneyPaletteDebugRow)
            {
                OpenChocoboJourneyPaletteMode();
            }
            else
            {
                SetChocoboJourneyOverlay(ChocoboJourneyOverlay.None);
            }
            return;
        }
        switch (chocoboJourneySelection)
        {
            case 0:
                SetChocoboJourneyOverlay(ChocoboJourneyOverlay.None);
                break;
            case 1:
                OpenChocoboJourneyHome();
                break;
            case 2:
                ExitChocoboJourney();
                break;
        }
    }
}
