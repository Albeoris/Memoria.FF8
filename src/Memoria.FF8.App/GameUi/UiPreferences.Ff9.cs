namespace Memoria.FF8.GameUi;

internal sealed partial record UiPreferences
{
    public bool Ff9MuteMusic { get; init; }
    public bool Ff9MuteEffects { get; init; }
    public bool Ff9RunByDefault { get; init; }
    public bool Ff9ActiveTime { get; init; }
    public bool Ff9FixedCamera { get; init; }
    public bool Ff9SkipBattleCamera { get; init; }
    public bool Ff9HideHereIcon { get; init; }
    public bool Ff9BlueWindows { get; init; }
    public int Ff9FieldMessageSpeed { get; init; } = Memoria.FF9.Formats.DialogPage.DefaultMessageSpeed;
}
