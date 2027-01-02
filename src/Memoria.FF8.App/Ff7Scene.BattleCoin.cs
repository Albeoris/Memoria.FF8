using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private const int CoinDecreasePointer = -31;
    private const int CoinIncreasePointer = -32;
    private const int CoinConfirmPointer = -33;

    private Ff7BattleCommandOption? RefreshBattleTargetOption(IReadOnlyList<Ff7BattleCommandOption> options, Ff7BattleCommandOption selected)
    {
        if (selected.Command != Ff7BattleCommand.Coin)
        {
            return options.FirstOrDefault(option => option.Command == selected.Command && option.Argument == selected.Argument);
        }

        Ff7BattleCommandOption? current = options.FirstOrDefault(option => option.Command == Ff7BattleCommand.Coin);
        if (current is null)
        {
            return null;
        }
        return selected.Argument > current.MaximumCoinUnits
            ? current with { UnsupportedReason = SystemTextCatalog.Translate(localizeSystemText, "ff7.battle.coin.insufficient", "The party no longer has enough gil for this amount.") }
            : CoinOption(current, selected.Argument);
    }

    private int CoinUnits(Ff7BattleCommandOption option) => Math.Clamp(highlightedBattleArgument ?? 1, option.MaximumCoinUnits > 0 ? 1 : 0, option.MaximumCoinUnits ?? 0);

    private Ff7BattleCommandOption CoinOption(Ff7BattleCommandOption option, int units)
    {
        string format = SystemTextCatalog.Translate(localizeSystemText, "ff7.battle.coin.amount", "{0:N0} gil");
        return option with { Argument = (ushort)units, DisplayName = string.Format(CultureInfo.CurrentCulture, format, units * 10) };
    }

    private void UpdateCoinSelection(Ff7BattleSession battle, int owner, Ff7BattleCommandOption option, int? pointer)
    {
        int initial = CoinUnits(option);
        int delta = pointer switch
        {
            CoinDecreasePointer => -1,
            CoinIncreasePointer => 1,
            _ => semanticInput.MenuHorizontal + semanticInput.MenuVertical * 10 + semanticInput.MenuPage * 100
        };
        int units = Math.Clamp(initial + delta, option.MaximumCoinUnits > 0 ? 1 : 0, option.MaximumCoinUnits ?? 0);
        highlightedBattleArgument = units;
        if (units != initial)
        {
            PlayBattleCursorMoveSound();
        }
        if (pointer == CoinConfirmPointer || semanticInput.Confirm)
        {
            SelectBattleAction(battle, owner, CoinOption(option, units));
        }
    }

    private void DrawCoinSelection(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, int owner, (Ff7BattleCommand Command, string Name) page, Ff7BattleCommandOption option)
    {
        Ff7BattleCommandOption amount = CoinOption(option, CoinUnits(option));
        BattleChoiceRow[] choices =
        [
            new(SystemTextCatalog.Translate(localizeSystemText, "ff7.battle.coin.decrease", "Decrease by 10"), Unsupported: amount.Argument <= 1),
            new(SystemTextCatalog.Translate(localizeSystemText, "ff7.battle.coin.spend", "Spend gil"), amount.DisplayName!, amount.UnsupportedReason is not null),
            new(SystemTextCatalog.Translate(localizeSystemText, "ff7.battle.coin.increase", "Increase by 10"), Unsupported: amount.Argument >= amount.MaximumCoinUnits)
        ];
        DrawBattleChoices(canvas, theme, layout, textScale, page.Name.ToUpperInvariant(), choices, 1, onRow: (row, bounds) =>
        {
            int pointer = row switch { 0 => CoinDecreasePointer, 2 => CoinIncreasePointer, _ => CoinConfirmPointer };
            battlePointerRows.Add((bounds, owner, page, pointer, null));
        }, background: ReplacementArtwork("menu/zeni_h") ?? ReplacementArtwork("menu/zeni"));
    }
}
