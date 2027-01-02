using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF7.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private KeyboardInput sharedInput = new();
    private GameplayClock sharedClock = new();
    private InputFrame semanticInput;
    private MouseState pointerState;
    private bool acceptsInput;
    private bool userPaused;
    private BattleAtbMode? retainedBattleAtbMode;
    private static readonly GameUi.UiPreferences defaultPresentationPreferences = new();
    private (GameUi.UiPreferences? Source, string? BattlePolicy, bool RandomEncounters, BattleAtbMode AtbMode, GameUi.UiPreferences? Result) projectedPresentationPreferences;

    public bool IsMenuPresentation => IsTitle || debugMenu || IsPlayerMenuOpen || IsShopMenuPresentation || namingMenus?.IsOpen == true;
    public GameUi.UiPreferences PresentationPreferences
    {
        get
        {
            GameUi.UiPreferences preferences = dialoguePreferences?.Invoke() ?? defaultPresentationPreferences;
            Ff7Progress? progress = Session?.Progress;
            string policy = progress is null ? preferences.BattlePolicy : progress.FullCombatEnabled ? "NewGameFullCombat" : "ResearchInstantVictory";
            bool encounters = progress?.RandomEncountersEnabled ?? preferences.RandomEncounters;
            BattleAtbMode mode = ReadBattleAtbMode(envelope.TurnBasedBattle) ?? retainedBattleAtbMode ?? preferences.AtbMode;
            if (preferences.BattlePolicy == policy && preferences.RandomEncounters == encounters && preferences.AtbMode == mode)
            {
                return preferences;
            }
            var retained = projectedPresentationPreferences;
            if (ReferenceEquals(retained.Source, preferences) && retained.BattlePolicy == policy && retained.RandomEncounters == encounters && retained.AtbMode == mode)
            {
                return retained.Result!;
            }
            GameUi.UiPreferences projected = preferences with { BattlePolicy = policy, RandomEncounters = encounters, AtbMode = mode };
            projectedPresentationPreferences = (preferences, policy, encounters, mode, projected);
            return projected;
        }
    }
    public int PresentationFrameLimit => GetPresentationFrameLimit(PresentationPreferences, hostMenuOpen: false);

    internal int GetPresentationFrameLimit(GameUi.UiPreferences preferences, bool hostMenuOpen)
    {
        return PresentationTiming.FrameLimit(preferences, IsMenuPresentation || hostMenuOpen, Session?.Battle is not null, Session?.World is not null);
    }

    private BattleAtbMode CurrentBattleAtbMode => PresentationPreferences.AtbMode;

    private void SetSharedBattleAtbMode(BattleAtbMode mode)
    {
        envelope = envelope with { TurnBasedBattle = mode == BattleAtbMode.TurnBased };
    }

    internal static BattleAtbMode? ReadBattleAtbMode(bool? turnBased)
    {
        return turnBased switch
        {
            true => BattleAtbMode.TurnBased,
            false => BattleAtbMode.Normal,
            null => null
        };
    }

    public void ConfigureSharedControls(KeyboardInput input, GameplayClock clock, Action<ControlsProfile>? writeControls = null)
    {
        sharedInput = input ?? throw new ArgumentNullException(nameof(input));
        sharedClock = clock ?? throw new ArgumentNullException(nameof(clock));
        writeSharedControls = writeControls;
        ConfigureButtonPrompts(buttons => sharedInput.NativeButtonBindingPrompt(Ff7ControlButtons.ToShared(buttons)));
    }

    private void SampleSharedInput(KeyboardState keys, GamePadState pad)
    {
        bool duelOwnsInput = InputLimitProcess?.DuelProcess is { WidgetClosed: false }
            && unavailableBattleCommand is null && displayedEnemyScan is null && mixedCombat?.ActiveGuest?.ScanOwnsPresentation != true
            && !userPaused && !debugMenu && error is null;
        if (duelOwnsInput && !sharedInput.NativeButtonsOwnInput)
        {
            // Wait for release after opening Duel or dismissing a notice over the recipe list.
            sharedInput.SuppressHeldUiInput();
        }
        sharedInput.NativeButtonsOwnInput = duelOwnsInput;
        var menu = ActivePlayerMenu;
        sharedInput.TextEntryEnabled = error is null && (namingMenus?.IsTypingName == true || menu?.IsTypingName == true || menu?.IsModSearchEditing == true);
        sharedInput.NamingNavigationEnabled = error is null && (namingMenus?.IsOpen == true || menu?.IsEditingName == true);
        sharedInput.ModsManagerEnabled = menu is not null && (menu.IsModManager || ModWorkspaceInput.Handles(menu));
        semanticInput = sharedInput.Read(keys, pad, acceptsInput, mouse: pointerState);
        if (sharedInput.PauseRequested && !CondorHandlesPause(Session?.Condor?.Frame) && !ScriptedStartPrompt && ActivePlayerMenu?.IsCapturingControls != true)
        {
            userPaused = !userPaused;
            SetAudioPaused(userPaused);
            if (userPaused)
            {
                movie?.Suspend();
            }
            else
            {
                movie?.Resume();
            }
        }
        if (sharedInput.SpeedToggleRequested && namingMenus?.IsOpen != true && ActivePlayerMenu?.IsCapturingControls != true)
        {
            sharedClock.ToggleSpeed();
        }
        if (dialoguePreferences?.Invoke() is { } preferences)
        {
            sharedClock.Configure(preferences.FastForwardMultiplier, preferences.BattleSpeedPercent);
            Session?.ConfigureMovementSpeed(preferences.FieldMovementSpeedPercent);
            Session?.ConfigureWorldMovementSpeed(preferences.WorldMovementSpeedPercent);
        }
    }

    private bool ScriptedStartPrompt => Session is { Highway: null, Battle: null } session
        && session.Host.Process.Dialogues.Any(dialogue => !dialogue.Completed
            && (session.Field.Name, dialogue.Text) is ("blackbgb", 6) or ("blin70_3", 97) or ("blin70_3", 98));
}

internal static class Ff7ControlButtons
{
    public static ushort FromShared(ushort buttons)
    {
        // The host actions retain their configured bindings. The two games assign
        // confirm, cancel and menu to different native field button slots.
        return (ushort)((buttons & ~0x70) | ((buttons & 0x40) != 0 ? 0x20 : 0) | ((buttons & 0x10) != 0 ? 0x40 : 0) | ((buttons & 0x20) != 0 ? 0x10 : 0));
    }

    public static ushort ToShared(ushort buttons)
    {
        return (ushort)((buttons & ~0x70) | ((buttons & 0x20) != 0 ? 0x40 : 0) | ((buttons & 0x40) != 0 ? 0x10 : 0) | ((buttons & 0x10) != 0 ? 0x20 : 0));
    }

    public static bool Run(ushort sharedButtons) => (sharedButtons & 0x10) == 0;
}
