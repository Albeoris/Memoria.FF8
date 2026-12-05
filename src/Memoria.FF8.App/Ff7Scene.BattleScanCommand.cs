using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private static readonly (Ff7BattleCommand Command, string Name) GuestScanCategory = (Ff7BattleCommand.Magic, "Scan");
    private const int GuestScanPageHeaderPointer = -1;

    private bool selectingGuestScanTargets;
    private bool reviewingGuestScanTarget;

    private bool SelectingGuestScanTargets => battleCommandPage == GuestScanCategory && selectingGuestScanTargets;
    private string GuestScanCommandCaption => SystemTextCatalog.Translate(localizeSystemText, "battle.hud.command", "COMMAND");

    private readonly record struct GuestScanTarget(Ff7BattleActorState Actor, bool Known, bool CanCast)
    {
        public BattleScanTargetAccess Access => new(Known, CanCast);
        public bool Available => Access.Available;
    }

    private GuestScanTarget[] ReadGuestScanTargets(Ff7BattleSession battle, BattleMenuView menu)
    {
        Ff7BattleCommandOption? spell = menu.Options.FirstOrDefault(option => option.Command == Ff7BattleCommand.Magic && option.Argument == CrossoverGuestHostActions.ScanMagicId);
        ushort castable = spell is { UnsupportedReason: null, Cost: > 0 } ? spell.ValidTargets : (ushort)0;
        return battle.Actors.Where(target => target.Actor.Slot >= 4 && Ff7GuestBattleStatuses.IsLivingTarget(target.Actor, allowsPetrify: true) && (target.Actor.Conditions & 8) != 0)
            .Select(target => new GuestScanTarget(target, Session?.IsEnemyScanned(target.Identity) == true, (castable & 1 << target.Actor.Slot) != 0))
            .OrderByDescending(target => target.Known).ToArray();
    }

    private void ResetGuestScanCommand()
    {
        selectingGuestScanTargets = false;
        if (reviewingGuestScanTarget)
        {
            reviewingGuestScanTarget = false;
            displayedEnemyScan = null;
            enemyScanModel = null;
        }
    }

    private bool ReadGuestScanCommand(Ff7BattleSession battle, int owner, bool clickedScanPage, int? pointerArgument, (int Slot, int Identity)? pointerTarget)
    {
        bool clickedHeader = clickedScanPage && pointerArgument == GuestScanPageHeaderPointer;
        if (battleCommandPage != GuestScanCategory)
        {
            if (battleCommandPage is not null || selectedBattleCommand is not null || mixedCombat?.GuestAt(owner) is null || !clickedHeader && semanticInput.MenuHorizontal >= 0)
            {
                return false;
            }
            guestLimitCommandSelected = false;
            battleCommandPage = GuestScanCategory;
            PlayBattleCursorMoveSound();
            return true;
        }

        if (semanticInput.Cancel || !SelectingGuestScanTargets && (clickedHeader || semanticInput.MenuHorizontal > 0))
        {
            ReturnFromGuestScanPage(SelectingGuestScanTargets ? BattleScanPage.Targets : BattleScanPage.Commands);
            PlayBattleCursorMoveSound();
            return true;
        }

        BattleMenuView menu = ReadBattleMenu(battle, owner);
        GuestScanTarget[] targets = ReadGuestScanTargets(battle, menu);
        if (!SelectingGuestScanTargets)
        {
            if (semanticInput.Confirm || clickedScanPage && pointerArgument == CrossoverGuestHostActions.ScanMagicId)
            {
                if (BattleScanMenu.Confirm(BattleScanPage.Commands, targets.Any(target => target.Available)) == BattleScanMenuAction.OpenTargets)
                {
                    selectingGuestScanTargets = true;
                    highlightedBattleTarget = null;
                    PlayBattleCursorMoveSound();
                }
                else
                {
                    PlayGuestScanUnavailableSound();
                }
            }
            return true;
        }
        if (targets.Length == 0)
        {
            selectingGuestScanTargets = false;
            highlightedBattleTarget = null;
            return true;
        }

        int previous = FindGuestScanTarget(targets, highlightedBattleTarget);
        int pointer = clickedScanPage ? FindGuestScanTarget(targets, pointerTarget) : -1;
        int direction = semanticInput.MenuVertical != 0 ? semanticInput.MenuVertical : semanticInput.MenuHorizontal;
        direction = direction != 0 ? direction : semanticInput.MenuPage;
        int selected = pointer >= 0 ? pointer : MoveBattleChoice(Math.Max(0, previous), targets.Length, direction);
        GuestScanTarget target = targets[selected];
        bool canConfirm = highlightedBattleTarget is null || previous >= 0 || direction != 0;
        highlightedBattleTarget = BattleTargetIdentity(target.Actor);
        if (selected != Math.Max(0, previous))
        {
            PlayBattleCursorMoveSound();
        }
        if (pointer >= 0 || canConfirm && semanticInput.Confirm)
        {
            int slot = target.Actor.Actor.Slot;
            BattleScanMenuAction action = BattleScanMenu.Confirm(BattleScanPage.Targets, false, target.Access);
            if (action == BattleScanMenuAction.ReviewKnownTarget)
            {
                ShowEnemyScan(battle, battle.ReadTargetScan(slot, menu.Guest!.ScanSpellName), 0, 0, 0);
                reviewingGuestScanTarget = true;
            }
            else if (action == BattleScanMenuAction.QueueScan && battle.SubmitMagicSequence(owner, CrossoverGuestHostActions.ScanMagicId, [(ushort)(1 << slot)]))
            {
                ResetGuestScanCommand();
                highlightedBattleTarget = null;
                battleCommandPage = null;
            }
            else
            {
                PlayGuestScanUnavailableSound();
            }
        }
        return true;
    }

    private void ReturnFromGuestScanPage(BattleScanPage page)
    {
        switch (BattleScanMenu.Return(page))
        {
            case BattleScanMenuAction.ReturnToTargets:
                reviewingGuestScanTarget = false;
                break;
            case BattleScanMenuAction.ReturnToCommands:
                selectingGuestScanTargets = false;
                highlightedBattleTarget = null;
                break;
            case BattleScanMenuAction.ClosePage:
                battleCommandPage = null;
                suppressGuestLimitUntilRightReleased |= semanticInput.MenuHorizontal > 0 && BattleLimitMenu.RightHeld(sharedInput.HeldFieldButtons);
                sharedInput.SuppressHeldUiInput();
                break;
        }
    }

    private static int FindGuestScanTarget(GuestScanTarget[] targets, (int Slot, int Identity)? identity)
    {
        return Array.FindIndex(targets, target => BattleTargetIdentity(target.Actor) == identity);
    }

    private void PlayGuestScanUnavailableSound()
    {
        if (audioEnabled)
        {
            PlayCachedBattleSound(3, 64);
        }
    }

    private bool DrawGuestScanCommand(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Rectangle sceneBounds, Ff7BattleSession battle, int owner, BattleMenuView menu)
    {
        if (battleCommandPage != GuestScanCategory || menu.Guest is not { } guest)
        {
            return false;
        }

        GuestScanTarget[] targets = ReadGuestScanTargets(battle, menu);
        if (!SelectingGuestScanTargets || targets.Length == 0)
        {
            UiRect panel = DrawBattleChoices(canvas, theme, layout, textScale, $"{GuestScanCommandCaption}  >", [new(guest.ScanSpellName, Unsupported: !targets.Any(target => target.Available))], 0,
                onRow: (_, bounds) => battlePointerRows.Add((bounds, owner, GuestScanCategory, CrossoverGuestHostActions.ScanMagicId, null)));
            AddGuestScanPagePointer(owner, panel);
            return true;
        }

        int selected = Math.Max(0, FindGuestScanTarget(targets, highlightedBattleTarget));
        BattleChoiceRow[] choices = targets.Select(target => new BattleChoiceRow(battle.Name(target.Actor.Actor.Slot), target.Known ? "" : "?", Unsupported: !target.Available)).ToArray();
        DrawBattleActorPointer(canvas, theme, layout, sceneBounds, battle, targets[selected].Actor.Actor.Slot);
        DrawBattleChoices(canvas, theme, layout, textScale, guest.ScanSpellName, choices, selected,
            onRow: (row, bounds) => battlePointerRows.Add((bounds, owner, GuestScanCategory, CrossoverGuestHostActions.ScanMagicId, BattleTargetIdentity(targets[row].Actor))));
        return true;
    }

    private void AddGuestScanPagePointer(int owner, UiRect commandPanel)
    {
        float bottom = battlePointerRows.Where(row => row.Owner == owner && commandPanel.Contains(row.Bounds.X, row.Bounds.Y)).Select(row => row.Bounds.Y).DefaultIfEmpty(commandPanel.Y).Min();
        UiRect bounds = commandPanel with { Height = bottom - commandPanel.Y };
        if (!bounds.IsEmpty)
        {
            battlePointerRows.Add((bounds, owner, GuestScanCategory, GuestScanPageHeaderPointer, null));
        }
    }
}
