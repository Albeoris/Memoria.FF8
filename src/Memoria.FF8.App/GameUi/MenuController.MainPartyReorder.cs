using System.Globalization;
using Memoria.FF8.Events;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal const string PartyReorderAction = "party-reorder";

    private int? mainPartyFocus;
    private int? mainPartySource;

    private bool CanReorderMainParty => ScreenId == "main" && !IsDemo && !IsFixtureContext && !IsSelectingCharacter && _liveAction is not null && Data.MainPartySlots is { Length: NativePartyReorderInput.SlotCount };
    private bool MainPartyReorderFocused => mainPartyFocus.HasValue && CanReorderMainParty;
    private bool MainPartyNavigationLeft => Presentation == MenuPresentation.Classic && FontPreferences.ActiveAppearanceStyle.NavigationLeft;
    private static string MainPartySlotId(int slot) => $"party-reorder-slot-{slot}";

    private MenuCharacter?[] MainPartyCards()
    {
        MenuCharacter[] active = CharacterChoices.Where(character => character.InParty).ToArray();
        if (Data.MainPartySlots is not { } slots)
        {
            return active;
        }
        string?[] ids = slots.Select(row => row == byte.MaxValue ? null : $"character-{row}").ToArray();
        return [.. ids.Select(id => active.FirstOrDefault(character => character.Id == id)), .. active.Where(character => !ids.Contains(character.Id))];
    }

    private UiElement MainPartyCard(int? slot, MenuCharacter? character, UiElement card)
    {
        card.Margin = new UiThickness(24, 0, 0, 0);
        if (IsSelectingCharacter && character is not null)
        {
            string characterId = character.Id;
            var selection = new UiButton { Id = characterId, DrawBackground = false, HighlightSelection = false, SuppressSelection = true, Click = () => ChooseCharacter(characterId) };
            selection.Children.Add(card);
            return selection;
        }
        if (!CanReorderMainParty || slot is null || slot >= NativePartyReorderInput.SlotCount)
        {
            return card;
        }
        var choice = new UiButton { Id = MainPartySlotId(slot.Value), DrawBackground = false, HighlightSelection = false, SuppressSelection = true, Click = () => ConfirmMainPartySlot(slot.Value) };
        choice.Children.Add(card);
        if (mainPartySource == slot)
        {
            choice.Children.Add(new MainPartySourceMarker { Margin = card.Margin });
        }
        return choice;
    }

    private sealed class MainPartySourceMarker : UiElement
    {
        public override void Draw(IUiCanvas canvas, UiTheme theme)
        {
            if (Visible && !Bounds.IsEmpty)
            {
                theme.Pointer(canvas, Bounds.X - 24, Bounds.Y + (Bounds.Height - 10) / 2 - 4);
            }
        }
    }

    private string MainPartyReorderHelp() => mainPartySource is null
        ? SystemText("ui.main.party-reorder.source", "Choose a party slot to move.")
        : SystemText("ui.main.party-reorder.target", "Choose the slot to swap with.");

    private void ResetMainPartyReorder()
    {
        mainPartyFocus = null;
        mainPartySource = null;
    }

    private bool CancelMainPartyReorder()
    {
        if (!MainPartyReorderFocused)
        {
            return false;
        }
        if (mainPartySource is int source)
        {
            mainPartyFocus = source;
            mainPartySource = null;
        }
        else
        {
            ResetMainPartyReorder();
        }
        _view = null;
        SoundRequested?.Invoke(MenuSound.Cancel);
        return true;
    }

    private bool NavigateMainPartyReorder(MenuInput input)
    {
        if (!CanReorderMainParty)
        {
            return false;
        }
        MenuInput towardParty = MainPartyNavigationLeft ? MenuInput.Right : MenuInput.Left;
        MenuInput towardCommands = MainPartyNavigationLeft ? MenuInput.Left : MenuInput.Right;
        if (mainPartyFocus is not int focus)
        {
            if (input != towardParty)
            {
                return false;
            }
            byte[] slots = Data.MainPartySlots!;
            // The initial native cursor lands on slot 0, or wraps back to the last occupied slot.
            mainPartyFocus = slots[0] != byte.MaxValue ? 0 : Math.Max(0, Array.FindLastIndex(slots, row => row != byte.MaxValue));
            _view = null;
            SoundRequested?.Invoke(MenuSound.Move);
            return true;
        }
        if (input == MenuInput.Cancel)
        {
            return CancelMainPartyReorder();
        }
        if (input == MenuInput.Confirm)
        {
            ConfirmMainPartySlot(focus);
        }
        else if (input is MenuInput.Up or MenuInput.Down)
        {
            int count = NativePartyReorderInput.SlotCount;
            mainPartyFocus = (focus + count + (input == MenuInput.Up ? -1 : 1)) % count;
            _view = null;
            SoundRequested?.Invoke(MenuSound.Move);
        }
        else if (input == towardCommands && mainPartySource is null)
        {
            ResetMainPartyReorder();
            _view = null;
            SoundRequested?.Invoke(MenuSound.Move);
        }
        return true;
    }

    private void ConfirmMainPartySlot(int slot)
    {
        if (!CanReorderMainParty)
        {
            return;
        }
        mainPartyFocus = slot;
        Message = "";
        actionSound = null;
        if (mainPartySource is int source)
        {
            _liveAction!(new MenuAction(PartyReorderAction, source.ToString(CultureInfo.InvariantCulture), slot.ToString(CultureInfo.InvariantCulture)));
            mainPartySource = null;
            InvalidateLiveData();
        }
        else
        {
            mainPartySource = slot;
        }
        _view = null;
        SoundRequested?.Invoke(actionSound ?? MenuSound.Confirm);
    }

    internal static PlayerAction MainPartyReorderInput(MenuAction action)
    {
        int source = int.Parse(action.SubjectId, NumberStyles.None, CultureInfo.InvariantCulture);
        int target = int.Parse(action.TargetId, NumberStyles.None, CultureInfo.InvariantCulture);
        return new PlayerAction(PlayerActionKind.ReorderPartySlots, source, Quantity: target);
    }
}
