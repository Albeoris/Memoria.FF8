using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using System.Text.Json.Serialization;

namespace Memoria.FF9.Runtime;

public enum PartySetting
{
    Sound,
    SoundEffect,
    Controller,
    Cursor,
    Movement,
    FieldMessage,
    BattleSpeed,
    Vibration,
    Atb,
    BattleCamera,
    SkipBattleCamera,
    HereIcon,
    WindowColor,
    ControlTutorial,
    CombatTutorial,
    Title,
    QuitGame
}

public enum PartyBooster
{
    MasterAbilities,
    MaxLevel,
    MaxGil
}

public enum PartyExit
{
    Title,
    Quit
}

public sealed record PartySettings(bool Music = true, bool Effects = true, bool CursorMemory = false, bool Run = false, int BattleSpeedPercent = 100, bool Vibration = true, int FieldMessageSpeed = DialogPage.DefaultMessageSpeed)
{
    public bool ActiveTime { get; init; }
    public bool FixedCamera { get; init; }
    public bool SkipBattleCamera { get; init; }
    public bool HideHereIcon { get; init; }
    public bool BlueWindows { get; init; }

    public float BattleSpeedPosition => BattleSpeedPercent <= 100 ? (BattleSpeedPercent - 50) / 100f : 0.5f + (BattleSpeedPercent - 100) / 400f;

    internal PartySettings Change(PartySetting setting, int direction)
    {
        return setting switch
        {
            PartySetting.Sound => this with { Music = !Music },
            PartySetting.SoundEffect => this with { Effects = !Effects },
            PartySetting.Cursor => this with { CursorMemory = !CursorMemory },
            PartySetting.Atb => this with { ActiveTime = !ActiveTime },
            PartySetting.BattleCamera => this with { FixedCamera = !FixedCamera },
            PartySetting.SkipBattleCamera => this with { SkipBattleCamera = !SkipBattleCamera },
            PartySetting.HereIcon => this with { HideHereIcon = !HideHereIcon },
            PartySetting.WindowColor => this with { BlueWindows = !BlueWindows },
            PartySetting.Movement => this with { Run = !Run },
            PartySetting.FieldMessage => this with { FieldMessageSpeed = Math.Clamp(FieldMessageSpeed + direction, 0, DialogPage.MaximumMessageSpeed) },
            PartySetting.Vibration => this with { Vibration = !Vibration },
            PartySetting.BattleSpeed when direction < 0 => this with { BattleSpeedPercent = BattleSpeedPercent > 100 ? 100 : 50 },
            PartySetting.BattleSpeed => this with { BattleSpeedPercent = BattleSpeedPercent < 100 ? 100 : 300 },
            _ => throw new ArgumentOutOfRangeException(nameof(setting))
        };
    }
}

/// <summary>Preferences belong to the current host. Only the open page and selection travel in a game save.</summary>
public sealed partial class PartyConfiguration
{
    public PartySettings Settings { get; set; } = new();
    public Func<PartySettings, bool>? Save { get; set; }
    public Action<bool>? OpenControls { get; set; }
    public PartyExit? PendingExit { get; internal set; }

    public PartyExit? TakeExit()
    {
        PartyExit? exit = PendingExit;
        PendingExit = null;
        return exit;
    }
    internal PartyAction LastCommand { get; set; } = PartyAction.Item;

    internal PartyMenu OpenMenu() => new() { Action = Settings.CursorMemory ? LastCommand : PartyAction.Item };

    public bool IsRunning(int buttons) => Settings.Run != ((buttons & Ff9Session.CancelButton) != 0);

    internal bool Change(PartySetting setting, int direction)
    {
        PartySettings next = Settings.Change(setting, direction);
        if (next == Settings || Save?.Invoke(next) == false)
        {
            return false;
        }
        Settings = next;
        return true;
    }
}

public sealed partial class Ff9Session
{
    public PartyConfiguration Configuration { get; } = new();
}

public sealed partial class PartyMenu
{
    // Keep the original eight cursor values in saved menus, independently of display order.
    private static readonly PartySetting[] SettingsOrder =
    [
        PartySetting.Sound, PartySetting.SoundEffect, PartySetting.Controller, PartySetting.Cursor,
        PartySetting.Atb, PartySetting.BattleCamera, PartySetting.SkipBattleCamera, PartySetting.Movement,
        PartySetting.FieldMessage, PartySetting.BattleSpeed, PartySetting.HereIcon, PartySetting.WindowColor,
        PartySetting.Vibration, PartySetting.ControlTutorial, PartySetting.CombatTutorial, PartySetting.Title, PartySetting.QuitGame
    ];
    public static ReadOnlySpan<PartySetting> ConfigurationRows => SettingsOrder;
    [JsonIgnore]
    public PartySetting Setting => (PartySetting)Cursor;
    [JsonIgnore]
    public int ConfigurationIndex => Array.IndexOf(SettingsOrder, Setting);
    public PartyBooster? Booster { get; set; }
    public bool Confirming { get; set; }
    public bool AcceptWarning { get; set; }
    public bool TutorialOpen { get; set; }
    public int TutorialPage { get; set; }

    private bool ValidConfiguration()
    {
        if (Action != PartyAction.Config || ConfigurationIndex < 0 || Subcommand >= 2 || Booster.HasValue && !Enum.IsDefined(Booster.Value))
        {
            return false;
        }
        if (TutorialOpen)
        {
            return Booster == null && !Confirming && (Setting == PartySetting.ControlTutorial && TutorialPage is >= 0 and < 3 || Setting == PartySetting.CombatTutorial && TutorialPage == 0);
        }
        return TutorialPage == 0 && (!Confirming || Booster.HasValue || Setting is PartySetting.Title or PartySetting.QuitGame);
    }

    private void HandleConfiguration(MenuInput input, PartyConfiguration configuration, PartyCatalog catalog, GameProgress progress, int scenario, Action<FieldSound>? sound)
    {
        if (TutorialOpen)
        {
            if (input.Confirm)
            {
                if (Setting == PartySetting.CombatTutorial || TutorialPage == 2)
                {
                    TutorialOpen = false;
                    TutorialPage = 0;
                }
                else
                {
                    TutorialPage++;
                }
                PlayMenuSound(sound, 103);
            }
            return;
        }
        if (Confirming)
        {
            if (input.Cancel || input.Confirm)
            {
                bool accepted = !input.Cancel && AcceptWarning;
                Confirming = false;
                AcceptWarning = false;
                PlayMenuSound(sound, accepted ? 103 : 101);
                if (accepted)
                {
                    if (Booster is PartyBooster action)
                    {
                        progress.ApplyBooster(action, catalog, scenario);
                    }
                    else
                    {
                        configuration.PendingExit = Setting == PartySetting.Title ? PartyExit.Title : PartyExit.Quit;
                    }
                }
            }
            else if (input.Vertical != 0)
            {
                AcceptWarning = !AcceptWarning;
                PlayMenuSound(sound, 103);
            }
            return;
        }
        if (input.Cancel)
        {
            Booster = null;
            Page = PartyPage.Main;
            Cursor = 0;
            Subcommand = 0;
            PlayMenuSound(sound, 101);
            return;
        }
        if (Booster is PartyBooster selected)
        {
            if (input.Vertical != 0)
            {
                Booster = null;
                Cursor = (int)(input.Vertical < 0 ? PartySetting.QuitGame : PartySetting.Sound);
            }
            else if (input.Horizontal != 0)
            {
                Booster = (PartyBooster)(((int)selected + input.Horizontal + 3) % 3);
            }
            else if (input.Confirm)
            {
                if (selected == PartyBooster.MasterAbilities && progress.MasterAbilities)
                {
                    progress.MasterAbilities = false;
                }
                else
                {
                    Confirming = true;
                }
            }
            else
            {
                return;
            }
            PlayMenuSound(sound, 103);
            return;
        }
        if ((input.Buttons & 0xc00) != 0)
        {
            int next = input.MovePage(ConfigurationIndex, SettingsOrder.Length, 6);
            if (next != ConfigurationIndex)
            {
                Cursor = (int)SettingsOrder[next];
                PlayMenuSound(sound, 103);
            }
            return;
        }
        if (input.Vertical != 0)
        {
            int next = ConfigurationIndex + input.Vertical;
            if ((uint)next >= SettingsOrder.Length)
            {
                Booster = PartyBooster.MasterAbilities;
            }
            else
            {
                Cursor = (int)SettingsOrder[next];
            }
            PlayMenuSound(sound, 103);
            return;
        }
        if (Setting is PartySetting.ControlTutorial or PartySetting.CombatTutorial or PartySetting.Title or PartySetting.QuitGame)
        {
            if (input.Confirm)
            {
                TutorialOpen = Setting is PartySetting.ControlTutorial or PartySetting.CombatTutorial;
                Confirming = !TutorialOpen;
                PlayMenuSound(sound, 103);
            }
            return;
        }
        if (Setting == PartySetting.Controller)
        {
            if (input.Horizontal != 0)
            {
                Subcommand ^= 1;
                PlayMenuSound(sound, 103);
            }
            if (input.Confirm)
            {
                PlayMenuSound(sound, configuration.OpenControls == null ? 102 : 103);
                configuration.OpenControls?.Invoke(Subcommand == 1);
            }
            return;
        }
        if (input.Horizontal != 0)
        {
            PlayMenuSound(sound, configuration.Change(Setting, input.Horizontal) ? 103 : 102);
        }
    }
}
