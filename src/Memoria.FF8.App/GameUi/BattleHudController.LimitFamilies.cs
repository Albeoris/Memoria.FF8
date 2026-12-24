using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    public bool SelectingNativeLimitFamilies { get; private set; }
    private bool nativeLimitFamilyChosen;
    private bool selectingBlueMagicBranch;
    private bool selectingBlueMagicSpells;

    private byte requestedLimitLevel;

    private IReadOnlyList<BattleActionDefinition>? BlueMagicBranchChoices()
    {
        return selectingBlueMagicBranch && !selectingBlueMagicSpells && SelectedActor is { } actor ? session.GetNativeLimitBranches(actor.Id) : null;
    }

    private BattleLimitLevelChoice? LimitLevelChoice(BattleActionDefinition? action)
    {
        return SelectedCommand == BattleAbility.LimitBreak && SelectedActor is { } actor ? session.GetLimitLevelChoice(actor.Id, action?.NativeAction, requestedLimitLevel) : null;
    }

    internal BattleLimitLevelChoice? SelectedLimitLevel => SelectingAction && !SelectingTarget && SelectedCommand == BattleAbility.LimitBreak ? LimitLevelChoice(SelectedAction) : null;

    internal string? LimitLevelCaption(BattleLimitLevelChoice? choice)
    {
        if (choice?.Label is not { Length: > 0 } label)
        {
            return null;
        }
        return label.Replace("{n}", choice.Level.ToString(), StringComparison.Ordinal)
            .Replace("{L1}", NativeButtonBindingHint(0x04), StringComparison.Ordinal)
            .Replace("{R1}", NativeButtonBindingHint(0x08), StringComparison.Ordinal)
            .Replace("{item}", choice.ItemName, StringComparison.Ordinal)
            .Replace("{have}", choice.Owned.ToString(), StringComparison.Ordinal)
            .Replace("{spell}", SelectedAction?.Name, StringComparison.Ordinal);
    }

    private bool NavigateLimitLevel(MenuInput input)
    {
        if (input is not (MenuInput.PageLeft or MenuInput.PageRight) || SelectedLimitLevel is not { } choice)
        {
            return false;
        }
        int next = choice.Level + (input == MenuInput.PageLeft ? -1 : 1);
        if (next < 0 || next > choice.Maximum)
        {
            SoundRequested?.Invoke(MenuSound.Error);
            return true;
        }
        requestedLimitLevel = checked((byte)next);
        SoundRequested?.Invoke(MenuSound.Move);
        return true;
    }

    private bool ConfirmBlueMagicLimitBranch(BattleCombatant actor)
    {
        if (SelectedCommand != BattleAbility.LimitBreak || SelectingTarget || selectingBlueMagicSpells || session.GetNativeLimitBranches(actor.Id) is not { Count: > 0 } branches)
        {
            return false;
        }
        if (!selectingBlueMagicBranch)
        {
            if (session.GetNativeLimitLevel(actor.Id) == 0)
            {
                return false;
            }
            selectingBlueMagicBranch = true;
            SelectingAction = true;
            actionIndex = Math.Max(0, branches.ToList().FindIndex(choice => choice.Available));
            session.OpenNativeActionMenu();
            SoundRequested?.Invoke(MenuSound.Confirm);
            return true;
        }
        if (SelectedAction is not { Id: -1 } selection)
        {
            return false;
        }
        if (!selection.Available)
        {
            ShowCommandError(SystemText("battle.ui.attack.the.selected.action.is.unavailable", "The selected action is unavailable."));
            return true;
        }
        selectingBlueMagicSpells = true;
        requestedLimitLevel = 0;
        actionIndex = 0;
        RestoreActionCursor();
        SoundRequested?.Invoke(MenuSound.Confirm);
        return true;
    }

    private bool CancelBlueMagicLimitBranch()
    {
        if (!selectingBlueMagicBranch || SelectingTarget)
        {
            return false;
        }
        if (selectingBlueMagicSpells)
        {
            selectingBlueMagicSpells = false;
            actionIndex = Math.Max(0, ActionChoices.ToList().FindIndex(choice => choice.Id == -1));
            SoundRequested?.Invoke(MenuSound.Cancel);
            return true;
        }
        selectingBlueMagicBranch = false;
        nativeLimitFamilyChosen = false;
        if (!CancelNativeLimitFamilySelection())
        {
            SelectingAction = false;
            session.CloseNativeActionMenu();
            SetSystemMessage(() => "Choose a command.");
            SoundRequested?.Invoke(MenuSound.Cancel);
        }
        return true;
    }

    private IReadOnlyList<BattleActionDefinition> NativeLimitFamilyActions => SelectedActor is { } actor ? session.GetNativeLimitFamilies(actor.Id).Select(entry =>
    {
        string? reason = entry.UnavailableReason ?? (session.GetNativeLimitLevel(actor.Id) == 0 ? SystemText("battle.ui.limitfamilies.notready", "Limit is not ready.") : null);
        return new BattleActionDefinition(BattleAbility.LimitBreak, (int)entry.Family, reason is null ? entry.Name : entry.Name + " · " + reason, BattleActionEffect.Native, 0, false) { Available = entry.Available && reason is null };
    }).ToArray() : [];

    private bool PrepareNativeLimitFamilySelection(BattleCombatant actor)
    {
        if (SelectedCommand != BattleAbility.LimitBreak || actor.NativeLimitFamilies is null)
        {
            return false;
        }
        if (SelectingNativeLimitFamilies)
        {
            BattleActionDefinition? selected = SelectedAction;
            if (selected is null || !selected.Available)
            {
                ShowCommandError(selected?.Name ?? "No assigned Limit families.");
                return true;
            }
            session.SelectNativeLimitFamily(actor.Id, (BattleLimitFamily)selected.Id);
            SelectingNativeLimitFamilies = false;
            SelectingAction = false;
            nativeLimitFamilyChosen = true;
            actionIndex = 0;
            return false;
        }
        if (SelectingAction || SelectingTarget || nativeLimitFamilyChosen)
        {
            return false;
        }
        IReadOnlyList<BattleNativeLimitFamilyChoice> families = session.GetNativeLimitFamilies(actor.Id);
        if (families.Count == 1 && families[0].Available && session.GetNativeLimitLevel(actor.Id) > 0)
        {
            session.SelectNativeLimitFamily(actor.Id, families[0].Family);
            nativeLimitFamilyChosen = true;
            return false;
        }
        SelectingNativeLimitFamilies = true;
        SelectingAction = true;
        actionIndex = 0;
        SetSystemMessage(() => "Choose a Limit family.");
        SoundRequested?.Invoke(MenuSound.Confirm);
        return true;
    }

    private bool CancelNativeLimitFamilySelection()
    {
        if (SelectedCommand != BattleAbility.LimitBreak || SelectedActor?.NativeLimitFamilies is not { Count: > 0 } families)
        {
            return false;
        }
        if (SelectingNativeLimitFamilies)
        {
            SelectingNativeLimitFamilies = false;
            SelectingAction = false;
            SelectingTarget = false;
            nativeLimitFamilyChosen = false;
            SetSystemMessage(() => "Choose a command.");
        }
        else if (families.Count > 1 && SelectingAction && (!SelectingTarget || NativeLimitDirectTarget))
        {
            SelectingNativeLimitFamilies = true;
            SelectingTarget = false;
            nativeLimitFamilyChosen = false;
            session.CloseNativeActionMenu();
            actionIndex = 0;
            SetSystemMessage(() => "Choose a Limit family.");
        }
        else
        {
            return false;
        }
        SoundRequested?.Invoke(MenuSound.Cancel);
        return true;
    }
}
