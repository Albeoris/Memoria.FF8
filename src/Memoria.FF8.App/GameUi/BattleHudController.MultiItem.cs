using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    private byte? multiItemCommand;
    private string? multiItemActorId;
    private int multiItemPickCount;
    private BattleItemPick? firstMultiItemPick;

    private BattleActionDefinition[] MultiItemModeChoices()
    {
        return
        [
            new(BattleAbility.Item, 1, SystemText("battle.ui.multiitem.single", "Single"), BattleActionEffect.Native, 0, true),
            new(BattleAbility.Item, 2, SystemText("battle.ui.multiitem.double", "Double"), BattleActionEffect.Native, 0, true)
        ];
    }

    private bool ConfirmMultiItemMode(BattleCombatant actor)
    {
        if (multiItemCommand is null)
        {
            if (SelectingAction || SelectingTarget || SelectedNativeCommand is not (>= 1 and <= byte.MaxValue) ||
                !session.HasNativeMultiItemCommand(actor.Id, (byte)SelectedNativeCommand.Value))
            {
                return false;
            }
            multiItemCommand = (byte)SelectedNativeCommand.Value;
            multiItemActorId = actor.Id;
            selectedMagicTargets.Clear();
            selectedTargetId = null;
            SelectingAction = true;
            actionIndex = 0;
            SoundRequested?.Invoke(MenuSound.Confirm);
            return true;
        }

        if (multiItemPickCount != 0)
        {
            return false;
        }
        multiItemPickCount = SelectedAction?.Id ?? 1;
        session.OpenNativeActionMenu();
        actionIndex = 0;
        SetMultiItemPrompt();
        SoundRequested?.Invoke(MenuSound.Confirm);
        return true;
    }

    private bool CollectFirstMultiItemPick(BattleCombatant target)
    {
        if (multiItemPickCount != 2 || firstMultiItemPick is not null || SelectedAction is not { } item)
        {
            return false;
        }
        firstMultiItemPick = new(item.Id, target.Id);
        SelectingTarget = false;
        selectedTargetId = null;
        actionIndex = 0;
        SetMultiItemPrompt();
        SoundRequested?.Invoke(MenuSound.Confirm);
        return true;
    }

    private BattleInput WithMultiItemSelection(BattleInput input)
    {
        if (multiItemCommand is not byte command || multiItemPickCount == 0)
        {
            return input;
        }
        BattleItemPick current = new(input.ActionId, input.TargetId!);
        ImmutableArray<BattleItemPick> picks = firstMultiItemPick is { } first ? [first, current] : [current];
        return input with { ActionId = picks[0].ItemId, TargetId = picks[0].TargetId, MultiItem = new(command, picks) };
    }

    private bool CancelMultiItemSelection()
    {
        if (multiItemCommand is null)
        {
            return false;
        }
        if (SelectingTarget)
        {
            SelectingTarget = false;
            SetMultiItemPrompt();
        }
        else if (firstMultiItemPick is not null)
        {
            firstMultiItemPick = null;
            actionIndex = 0;
            SetMultiItemPrompt();
        }
        else if (multiItemPickCount != 0)
        {
            multiItemPickCount = 0;
            actionIndex = 0;
            session.CloseNativeActionMenu();
        }
        else
        {
            SelectingAction = false;
            ClearMultiItemSelection();
            SetSystemMessage(() => SystemText("battle.ui.canceltarget.choose.a.command", "Choose a command."));
        }
        SoundRequested?.Invoke(MenuSound.Cancel);
        return true;
    }

    private void SetMultiItemPrompt()
    {
        SetSystemMessage(() => multiItemPickCount == 1
            ? SystemText("battle.ui.multiitem.choose", "Choose an item.")
            : FormatSystemText("battle.ui.multiitem.choose.sequence", "Choose item {0} of 2.", firstMultiItemPick is null ? 1 : 2));
    }

    private void RefreshMultiItemSelection()
    {
        if (multiItemActorId is not null && SelectedActor?.Id != multiItemActorId)
        {
            ClearMultiItemSelection();
            SelectingAction = false;
            SelectingTarget = false;
            session.CloseNativeActionMenu();
        }
    }

    private void ClearMultiItemSelection()
    {
        multiItemCommand = null;
        multiItemActorId = null;
        multiItemPickCount = 0;
        firstMultiItemPick = null;
    }
}
