using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    private readonly BattleActionDefinition? scanCommandSpell;
    private bool scanCommandPage;
    private bool suppressLimitUntilRightReleased;

    internal bool ShowingScanCommandPage => scanCommandPage && !SelectingTarget;
    internal bool SelectingScanTargets => scanCommandPage && SelectingTarget;
    internal BattleCombatant? KnownScanTarget { get; private set; }

    internal string ScanCommandLabel => scanCommandSpell is { } spell ? ChoiceLabel(spell) : SystemText("battle.scan.title", "Scan");
    internal bool ScanCommandAvailable => ScanCommandTargets().Any(target => ScanAccess(target).Available);

    private BattleScanTargetAccess ScanAccess(BattleCombatant target)
    {
        return session.IsPartyScanKnown(target) ? new(true, false) : new(false, CanCastScan(target));
    }

    private BattleCombatant[] ScanCommandTargets()
    {
        return session.Combatants.Where(target => !target.IsPlayer && target is { IsActive: true, IsAlive: true, Hidden: false, Untargetable: false }).OrderByDescending(session.IsPartyScanKnown).ToArray();
    }

    private bool CanCastScan(BattleCombatant target)
    {
        return scanCommandSpell is { } spell && SelectedActor is { } actor && !HasGuardianFormCommands && MagicAvailable &&
            actor.Abilities.Contains(BattleAbility.Magic) && !session.IsPlayerCommandSealed(actor.Id, 2) &&
            session.GetAvailableMagicCasts(actor.Id, spell.Id) > 0 && session.CanRecordPartyScan(target) && BattleSession.IsValidSelectedActionTarget(actor, spell, target);
    }

    private bool NavigateScanCommand(MenuInput input)
    {
        if (!scanCommandPage)
        {
            if (input != MenuInput.Left || SelectingAction || SelectingTarget || SelectingGuardianFormAction || SelectedActor is null)
            {
                return false;
            }
            SelectNativeLimit(false);
            scanCommandPage = true;
            SoundRequested?.Invoke(MenuSound.Move);
            return true;
        }

        if (KnownScanTarget is not null)
        {
            if (input is MenuInput.Right or MenuInput.Cancel or MenuInput.Confirm)
            {
                CancelScanCommand();
            }
        }
        else if (input == MenuInput.Confirm)
        {
            ConfirmScanCommand();
        }
        else if (input == MenuInput.Cancel || input == MenuInput.Right && ShowingScanCommandPage)
        {
            suppressLimitUntilRightReleased |= input == MenuInput.Right && (nativeCommandHeldButtons & 0x2000) != 0;
            CancelScanCommand();
        }
        else if (SelectingScanTargets && input is MenuInput.Up or MenuInput.Down or MenuInput.Left or MenuInput.Right or MenuInput.PageLeft or MenuInput.PageRight)
        {
            NavigateTargets(input, input is MenuInput.Up or MenuInput.Left or MenuInput.PageLeft ? -1 : 1);
        }
        return true;
    }

    private void ConfirmScanCommand()
    {
        BattleScanPage page = ScanPage();
        BattleCombatant? target = page == BattleScanPage.Targets ? SelectedTarget : null;
        switch (BattleScanMenu.Confirm(page, page == BattleScanPage.Commands && ScanCommandAvailable, target is null ? null : ScanAccess(target)))
        {
            case BattleScanMenuAction.ReturnToTargets:
                CancelScanCommand();
                return;
            case BattleScanMenuAction.OpenTargets:
                SelectingTarget = true;
                selectedTargetId = null;
                session.OpenNativeActionMenu();
                SoundRequested?.Invoke(MenuSound.Confirm);
                return;
            case BattleScanMenuAction.ReviewKnownTarget:
                KnownScanTarget = target;
                SoundRequested?.Invoke(MenuSound.Confirm);
                return;
            case BattleScanMenuAction.Reject:
                SoundRequested?.Invoke(MenuSound.Error);
                return;
            case BattleScanMenuAction.QueueScan:
                break;
            default:
                return;
        }

        BattleCombatant actor = SelectedActor!;
        BattleCombatant recipient = target!;
        try
        {
            (execute ?? throw new NotSupportedException("Battle action dispatcher is unavailable."))(new BattleInput(BattleInputKind.Action, ActorId: actor.Id, TargetId: recipient.Id, Ability: BattleAbility.Magic, ActionId: scanCommandSpell!.Id));
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException)
        {
            ShowCommandError(error.Message);
            Console.Error.WriteLine(error);
            return;
        }
        Message = $"{CombatantDisplayName(actor)}: {ScanCommandLabel} → {CombatantDisplayName(recipient)}";
        ResetScanCommand();
        SoundRequested?.Invoke(MenuSound.Confirm);
        selectedActorId = null;
        RestoreCommandCursor(SelectedActor);
        nativeLimitCommandSelected = false;
        nativeLimitSelectionActorId = null;
    }

    private BattleScanPage ScanPage()
    {
        return KnownScanTarget is not null ? BattleScanPage.Review : SelectingTarget ? BattleScanPage.Targets : BattleScanPage.Commands;
    }

    private void CancelScanCommand()
    {
        switch (BattleScanMenu.Return(ScanPage()))
        {
            case BattleScanMenuAction.ReturnToTargets:
                KnownScanTarget = null;
                break;
            case BattleScanMenuAction.ReturnToCommands:
                SelectingTarget = false;
                selectedTargetId = null;
                session.CloseNativeActionMenu();
                break;
            case BattleScanMenuAction.ClosePage:
                ResetScanCommand();
                break;
        }
        SoundRequested?.Invoke(MenuSound.Cancel);
    }

    private void ResetScanCommand()
    {
        if (!scanCommandPage)
        {
            return;
        }
        if (SelectingTarget)
        {
            session.CloseNativeActionMenu();
        }
        scanCommandPage = false;
        SelectingTarget = false;
        selectedTargetId = null;
        KnownScanTarget = null;
    }
}
