using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal enum SettingsModelKind
{
    BattleSquall,
    FieldSquall,
    BattleCloud
}

public sealed partial class MenuController
{
    internal Action<IUiCanvas, UiRect, SettingsModelKind, int, bool, bool>? DrawSettingsModel { get; set; }
    internal Func<SettingsModelKind, bool>? IsSettingsModelAvailable { get; set; }
}
