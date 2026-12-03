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

    public bool IsMenuPresentation => IsTitle || debugMenu || IsPlayerMenuOpen || IsShopMenuPresentation || namingMenus?.IsOpen == true;
    public GameUi.UiPreferences PresentationPreferences
    {
        get
        {
            GameUi.UiPreferences preferences = dialoguePreferences?.Invoke() ?? new GameUi.UiPreferences();
            if (Session?.Progress is { } progress)
            {
                preferences = preferences with { BattlePolicy = progress.FullCombatEnabled ? "NewGameFullCombat" : "ResearchInstantVictory", RandomEncounters = progress.RandomEncountersEnabled };
            }
            return ReadBattleAtbMode(envelope.TurnBasedBattle) is { } mode
                ? preferences with { AtbMode = mode }
                : retainedBattleAtbMode is { } retained ? preferences with { AtbMode = retained } : preferences;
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

    private static BattleAtbMode? ReadRetainedBattleAtbMode(CombinedSessionSave saved)
    {
        return saved.Ff8PayloadFormat == CrossoverSaveAdapter.Ff8Codec && saved.Ff8Payload is { Length: > 0 }
            ? CrossoverSaveAdapter.ReadFf8(saved).Progression?.Rules.Preferences.AtbMode
            : null;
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
        sharedInput.NativeButtonsOwnInput = false;
        var menu = ActivePlayerMenu;
        sharedInput.TextEntryEnabled = error is null && (namingMenus?.IsTypingName == true || menu?.IsTypingName == true || menu?.IsModSearchEditing == true);
        sharedInput.NamingNavigationEnabled = error is null && (namingMenus?.IsOpen == true || menu?.IsEditingName == true);
        sharedInput.ModsManagerEnabled = menu?.IsModManager == true;
        semanticInput = sharedInput.Read(keys, pad, acceptsInput);
        if (sharedInput.PauseRequested && !ScriptedStartPrompt && ActivePlayerMenu?.IsCapturingControls != true)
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
