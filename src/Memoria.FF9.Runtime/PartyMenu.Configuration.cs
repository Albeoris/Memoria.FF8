using Memoria.FF9.Formats;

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
    Vibration
}

public sealed record PartySettings(bool Music = true, bool Effects = true, bool CursorMemory = false, bool Run = false, int BattleSpeedPercent = 100, bool Vibration = true, int FieldMessageSpeed = DialogPage.DefaultMessageSpeed)
{
    public float BattleSpeedPosition => BattleSpeedPercent <= 100 ? (BattleSpeedPercent - 50) / 100f : 0.5f + (BattleSpeedPercent - 100) / 400f;

    internal PartySettings Change(PartySetting setting, int direction)
    {
        return setting switch
        {
            PartySetting.Sound => this with { Music = !Music },
            PartySetting.SoundEffect => this with { Effects = !Effects },
            PartySetting.Cursor => this with { CursorMemory = !CursorMemory },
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
public sealed class PartyConfiguration
{
    public PartySettings Settings { get; set; } = new();
    public Func<PartySettings, bool>? Save { get; set; }
    public Action<bool>? OpenControls { get; set; }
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
    private static readonly PartySetting[] SettingsOrder = Enum.GetValues<PartySetting>();
    public static ReadOnlySpan<PartySetting> ConfigurationRows => SettingsOrder;

    private void HandleConfiguration(MenuInput input, PartyConfiguration configuration, Action<FieldSound>? sound)
    {
        if (input.Cancel)
        {
            Page = PartyPage.Main;
            Cursor = 0;
            Subcommand = 0;
            PlayMenuSound(sound, 101);
            return;
        }
        if (input.Vertical != 0)
        {
            Cursor = input.Move(Cursor, ConfigurationRows.Length);
            PlayMenuSound(sound, 103);
            return;
        }
        PartySetting setting = ConfigurationRows[Cursor];
        if (setting == PartySetting.Controller)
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
            PlayMenuSound(sound, configuration.Change(setting, input.Horizontal) ? 103 : 102);
        }
    }
}
