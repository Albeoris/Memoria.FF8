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
    internal bool ScanCommandAvailable => ScanCommandTargets().Any(target => session.IsPartyScanKnown(target) || CanCastScan(target));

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
        if (KnownScanTarget is not null)
        {
            CancelScanCommand();
            return;
        }
        if (!SelectingTarget)
        {
            if (!ScanCommandAvailable)
            {
                SoundRequested?.Invoke(MenuSound.Error);
                return;
            }
            SelectingTarget = true;
            selectedTargetId = null;
            session.OpenNativeActionMenu();
            SoundRequested?.Invoke(MenuSound.Confirm);
            return;
        }
        if (SelectedTarget is not { } target)
        {
            return;
        }
        if (session.IsPartyScanKnown(target))
        {
            KnownScanTarget = target;
            SoundRequested?.Invoke(MenuSound.Confirm);
            return;
        }
        if (!CanCastScan(target))
        {
            SoundRequested?.Invoke(MenuSound.Error);
            return;
        }

        BattleCombatant actor = SelectedActor!;
        try
        {
            (execute ?? throw new NotSupportedException("Battle action dispatcher is unavailable."))(new BattleInput(BattleInputKind.Action, ActorId: actor.Id, TargetId: target.Id, Ability: BattleAbility.Magic, ActionId: scanCommandSpell!.Id));
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException)
        {
            ShowCommandError(error.Message);
            Console.Error.WriteLine(error);
            return;
        }
        Message = $"{CombatantDisplayName(actor)}: {ScanCommandLabel} → {CombatantDisplayName(target)}";
        ResetScanCommand();
        SoundRequested?.Invoke(MenuSound.Confirm);
        selectedActorId = null;
        RestoreCommandCursor(SelectedActor);
        nativeLimitCommandSelected = false;
        nativeLimitSelectionActorId = null;
    }

    private void CancelScanCommand()
    {
        if (KnownScanTarget is not null)
        {
            KnownScanTarget = null;
        }
        else if (SelectingTarget)
        {
            SelectingTarget = false;
            selectedTargetId = null;
            session.CloseNativeActionMenu();
        }
        else
        {
            ResetScanCommand();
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
