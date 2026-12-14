using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private double tripleTriadDelay;
    private TripleTriadController? presentedTripleTriad;
    private TripleTriadAudioPresentation? tripleTriadAudio;
    private TripleTriadMatch? preparedTripleTriadMatch;

    private bool UpdateTripleTriadUi(TimeSpan elapsed, InputFrame input)
    {
        if (events?.PendingTripleTriad is null)
        {
            if (presentedTripleTriad is not null)
            {
                tripleTriadAudio?.Dispose();
                tripleTriadAudio = null;
                presentedTripleTriad = null;
                keyboard.SuppressHeldMenuNavigation();
                if (world?.Field is not null)
                {
                    fieldAudio?.ResumeMusic(session.State.GlobalSoundProcess?.MusicPlayback);
                }
            }
            return false;
        }
        TripleTriadController controller = world!.EnsureTripleTriad()!;
        controller.LocalizeText = resourceHost is null ? null : resourceHost.Resources.Localize;
        if (!ReferenceEquals(presentedTripleTriad, controller))
        {
            tripleTriadAudio?.Dispose();
            presentedTripleTriad = controller;
            new TripleTriadDeckHistory(globalSettings.TripleTriadDeckHistoryPath).Connect(controller);
            if (fieldAudio is not null)
            {
                tripleTriadAudio = new TripleTriadAudioPresentation(fieldAudio, controller);
            }
            controller.EnablePresentation();
            uiCanvas!.PrepareTripleTriad(controller);
            preparedTripleTriadMatch = controller.Match;
            tripleTriadDelay = 0;
            keyboard.SuppressHeldMenuNavigation();
            input = input with { MenuVertical = 0, MenuHorizontal = 0 };
        }
        if (UpdateGameUi(elapsed, input, hostOnly: true))
        {
            return true;
        }
        world.AdvanceTripleTriadClock(elapsed);
        controller.AdvancePresentation(elapsed);
        if (UpdatePlayerSaves(input))
        {
            return true;
        }
        if ((keyboard.BattleInstantVictoryRequested || keyboard.BattleInstantDefeatRequested) && controller.CanCompleteInstantly)
        {
            CompleteInstantOutcome(keyboard.BattleInstantVictoryRequested);
            return true;
        }
        UiView view = controller.BuildView();
        TripleTriadPromptState? beforePrompt = session.State.TripleTriadPlay?.Prompt;
        view.Resize(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        int vertical = input.MenuVertical;
        int horizontal = input.MenuHorizontal;
        if (vertical < 0)
        {
            view.Key(UiKey.Up);
        }
        if (vertical > 0)
        {
            view.Key(UiKey.Down);
        }
        if (horizontal < 0)
        {
            view.Key(UiKey.Left);
        }
        if (horizontal > 0)
        {
            view.Key(UiKey.Right);
        }
        RouteTripleTriadPageInput(controller, view, input, keyboard);
        if (input.Confirm || keyboard.UiConfirmRequested)
        {
            view.Key(UiKey.Confirm);
        }
        if (input.Cancel || keyboard.UiCancelRequested)
        {
            view.Key(UiKey.Cancel);
        }
        if (input.Confirm || input.Cancel)
        {
            keyboard.SuppressHeldMenuNavigation();
        }
        MouseState mouse = physicalInput.ReadMouse();
        view.Pointer(mouse.X, mouse.Y, physicalInput.CanRead && mouse.LeftButton == ButtonState.Pressed, moved: keyboard.PointerMoved);
        if (!ReferenceEquals(preparedTripleTriadMatch, controller.Match))
        {
            uiCanvas!.PrepareTripleTriadImages(controller.Match?.InitialHands.SelectMany(hand => hand) ?? []);
            preparedTripleTriadMatch = controller.Match;
        }
        if (controller.AwaitingRules && beforePrompt == session.State.TripleTriadPlay?.Prompt)
        {
            world.AdvanceTripleTriadPrompt();
        }
        if (!controller.IsAnimating && controller.Match is { CurrentPlayer: 1, Outcome: TripleTriadOutcome.InProgress })
        {
            tripleTriadDelay += elapsed.TotalSeconds;
            if (tripleTriadDelay >= 0.45 && events.PendingTripleTriad is not null)
            {
                controller.AdvanceOpponent();
                tripleTriadDelay = 0;
            }
        }
        else
        {
            tripleTriadDelay = 0;
        }
        fieldSeconds = 0;
        return true;
    }

    internal static void RouteTripleTriadPageInput(TripleTriadController controller, UiView view, InputFrame input, KeyboardInput keyboard)
    {
        int page = input.MenuPage;
        if (page == 0 && controller.TradingHand is not null)
        {
            page = keyboard.UiPaneFocus != 0 ? keyboard.UiPaneFocus : keyboard.UiCharacterPage;
        }
        if (page != 0)
        {
            view.Key(page < 0 ? UiKey.PageUp : UiKey.PageDown);
        }
    }
}
