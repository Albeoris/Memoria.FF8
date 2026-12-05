using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    private string? selectedDrawSourceId;
    private int? selectedDrawActionId;

    public bool ShowingDrawList => SelectedCommand == BattleAbility.Draw && SelectingAction && !SelectingTarget;
    public bool SelectingDrawCastRecipient => SelectedCommand == BattleAbility.Draw && SelectingTarget;
    public bool DrawStockAvailable => HasDrawChoice(false);
    public bool DrawCastAvailable => HasDrawChoice(true);
    public bool DrawAvailable => MagicAvailable && (DrawStockAvailable || DrawCastAvailable);
    private bool CastSelectedDraw => DrawCast && SelectedAction?.Id < 64;

    internal bool IsDrawGuardianForce(BattleActionDefinition action) => SelectedCommand == BattleAbility.Draw && action.Id >= 64;

    private static bool IsDrawSource(BattleCombatant actor)
    {
        return !actor.IsPlayer && BattleSession.IsAvailableDrawSource(actor) && actor.NativeDrawSlots.Any(slot => slot.Id != 0);
    }

    private int DrawStockCapacity(int id)
    {
        if (SelectedActor is not { } actor)
        {
            return 0;
        }
        return session.GetMagicStockCapacity(actor.Id, id);
    }

    private bool HasDrawChoice(bool cast) => ReadDrawDonors(cast, rank: false).Any(static candidate => candidate.Score > 0);

    private int DrawSourceScore(BattleCombatant source, int id, bool cast, bool rank)
    {
        if (id >= 64)
        {
            return session.GuardianForces.Any(gf => gf.Id == id - 64 && !gf.Acquired) ? 1 : 0;
        }
        if (SelectedActor is not { } actor || session.GetActionDefinition(BattleAbility.Magic, id) is not { Available: true } spell)
        {
            return 0;
        }
        int capacity = cast ? 100 : DrawStockCapacity(id);
        if (capacity <= 0 || cast && (!session.SupportsExpandedAction(spell) || !session.Combatants.Any(target => BattleSession.IsValidSelectedActionTarget(actor, spell, target))))
        {
            return 0;
        }
        if (!rank)
        {
            // The validated quantity rule is nondecreasing across the original 32 rolls.
            return session.PreviewDrawQuantity(actor, source, id, 31) > 0 ? 1 : 0;
        }
        return NativeBattleDrawRules.SourceScore(capacity, cast, random => session.PreviewDrawQuantity(actor, source, id, random));
    }

    private BattleCombatant? BestDrawSource(int id, bool cast)
    {
        return BattleDrawMenu.ChooseDonors(ReadDrawDonors(cast, id), cast).Select(choice => choice.Donor).SingleOrDefault();
    }

    private IReadOnlyList<BattleActionDefinition> DrawChoices(bool cast)
    {
        return BattleDrawMenu.ChooseDonors(ReadDrawDonors(cast), cast)
            .Select(choice => choice.Spell >= 64 ? new BattleActionDefinition(BattleAbility.Draw, choice.Spell, "????", BattleActionEffect.Native, 0, false) : DrawMagicChoice(choice.Spell)).ToArray();
    }

    private IEnumerable<BattleDrawChoice<BattleCombatant>> ReadDrawDonors(bool cast, int? spell = null, bool rank = true)
    {
        foreach (BattleCombatant source in session.Combatants.Where(IsDrawSource))
        {
            foreach (int id in source.NativeDrawSlots.Select(slot => (int)slot.Id).Distinct())
            {
                if ((spell is null || id == spell) && BattleDrawMenu.IsDrawable(id, cast))
                {
                    yield return new(id, source, DrawSourceScore(source, id, cast, rank));
                }
            }
        }
    }

    private IReadOnlyList<BattleActionDefinition> DrawActionChoices() => DrawChoices(DrawCast);

    private BattleActionDefinition DrawMagicChoice(int id)
    {
        BattleActionDefinition action = session.GetActionDefinition(BattleAbility.Magic, id) ?? throw new InvalidOperationException("The selected Draw spell has no action definition.");
        NativeKnownMagic? known = session.KnownMagic;
        if (known is null && action.NativeAction is not null)
        {
            throw new NotSupportedException("Native Draw menu requires its saved known magic bank; migrate the unknown owner explicitly.");
        }
        return action with { DisplayName = known is not null && !known.Contains(id) ? "????" : action.DisplayName };
    }

    private int DrawStockCount(int id)
    {
        return SelectedActor?.MagicStocks.FirstOrDefault(stock => stock.Id == id)?.Count ?? 0;
    }

    internal void HoverDrawChoice(int index)
    {
        if (ShowingDrawList && index >= 0 && index < ActionChoices.Count && actionIndex != index)
        {
            actionIndex = index;
            selectedDrawActionId = SelectedAction?.Id;
            SoundRequested?.Invoke(MenuSound.Move);
        }
    }

    public void ChangeDrawPage(bool cast)
    {
        if (!ShowingDrawList || cast == DrawCast || (cast ? !DrawCastAvailable : !DrawStockAvailable))
        {
            return;
        }
        int? id = SelectedAction?.Id;
        DrawCast = cast;
        actionIndex = Math.Max(0, ActionChoices.ToList().FindIndex(action => action.Id == id));
        selectedDrawActionId = SelectedAction?.Id;
        SoundRequested?.Invoke(MenuSound.Move);
    }

    private bool NavigateDrawList(MenuInput input)
    {
        if (!ShowingDrawList || input is not (MenuInput.Up or MenuInput.Down or MenuInput.Left or MenuInput.Right or MenuInput.PageLeft or MenuInput.PageRight))
        {
            return false;
        }
        if (input is MenuInput.PageLeft or MenuInput.PageRight)
        {
            ChangeDrawPage(input == MenuInput.PageRight);
            return true;
        }
        int direction = input is MenuInput.Up or MenuInput.Left ? -1 : 1;
        bool horizontal = input is MenuInput.Left or MenuInput.Right;
        int next = BattleMagicMenu.MoveChoice(ChoiceIndex, ActionChoices.Count, horizontal ? direction : 0, horizontal ? 0 : direction);
        if (horizontal && next < 0)
        {
            ChangeDrawPage(input == MenuInput.Right);
            return true;
        }
        if (next >= 0 && next != actionIndex)
        {
            actionIndex = next;
            selectedDrawActionId = SelectedAction?.Id;
            SoundRequested?.Invoke(MenuSound.Move);
        }
        return true;
    }

    private bool RefreshDrawSelection()
    {
        if (SelectedCommand != BattleAbility.Draw || !SelectingAction)
        {
            selectedDrawActionId = null;
            return false;
        }
        int? previous = selectedDrawActionId;
        bool pageEmpty = ActionChoices.Count == 0;
        if (pageEmpty && (DrawCast ? DrawStockAvailable : DrawCastAvailable))
        {
            DrawCast = !DrawCast;
        }
        IReadOnlyList<BattleActionDefinition> choices = ActionChoices;
        int index = previous is int id ? choices.ToList().FindIndex(action => action.Id == id) : -1;
        bool stale = previous is not null && index < 0;
        if (index >= 0)
        {
            actionIndex = index;
        }
        else
        {
            actionIndex = Math.Clamp(actionIndex, 0, Math.Max(0, choices.Count - 1));
        }
        selectedDrawActionId = SelectedAction?.Id;
        if (choices.Count == 0)
        {
            SelectingAction = false;
            SelectingTarget = false;
            selectedDrawSourceId = null;
            selectedTargetId = null;
            session.CloseNativeActionMenu();
            SetSystemMessage(() => SystemText("battle.ui.refreshdrawselection.no.drawable.entries.remain", "No drawable entries remain."));
            return true;
        }
        if (stale || pageEmpty)
        {
            SelectingTarget = false;
            selectedDrawSourceId = null;
            selectedTargetId = null;
            return true;
        }
        if (SelectingDrawCastRecipient)
        {
            selectedDrawSourceId = BestDrawSource(SelectedAction!.Id, true)?.Id;
        }
        return false;
    }

    private IReadOnlyList<BattleCombatant> DrawTargets()
    {
        if (ShowingDrawList)
        {
            return SelectedAction is { } selected && BestDrawSource(selected.Id, DrawCast) is { } source ? [source] : [];
        }
        if (SelectedAction is not { } action || SelectedActor is not { } caster)
        {
            return [];
        }
        IReadOnlyList<BattleCombatant> candidates = SelectableTargets;
        if (SelectingBothSides(action))
        {
            return BothSideTargets(action);
        }
        bool players = candidates.FirstOrDefault(target => target.Id == selectedTargetId)?.IsPlayer ?? (caster.IsPlayer == action.Allies);
        if (!candidates.Any(target => target.IsPlayer == players) && candidates.Count > 0)
        {
            players = candidates[0].IsPlayer;
        }
        return candidates.Where(target => target.IsPlayer == players).ToArray();
    }

    private bool ConfirmDrawSelection()
    {
        if (SelectedCommand != BattleAbility.Draw || SelectingTarget)
        {
            return false;
        }
        if (!SelectingAction)
        {
            if (!DrawAvailable)
            {
                ShowCommandError(SystemText("battle.ui.confirmdrawselection.no.drawable.entries.remain", "No drawable entries remain."));
                SoundRequested?.Invoke(MenuSound.Error);
                return true;
            }
            DrawCast = !DrawStockAvailable;
            SelectingAction = true;
            selectedTargetId = null;
            RestoreActionCursor();
            selectedDrawActionId = SelectedAction?.Id;
            session.OpenNativeActionMenu();
            SetSystemMessage(() => SystemText("battle.ui.collectdrawtarget.choose.magic.to.draw", "Choose magic to draw."));
        }
        else if (SelectedAction is { Available: true } action && BestDrawSource(action.Id, DrawCast) is { } source)
        {
            selectedDrawActionId = action.Id;
            selectedDrawSourceId = source.Id;
            if (!DrawCast)
            {
                SubmitDrawStock();
                return true;
            }
            SelectingTarget = true;
            RestoreTargetCursor();
            SetSystemMessage(() => SystemText("battle.ui.confirmdrawselection.choose.the.spell.recipient", "Choose the spell recipient."));
        }
        else
        {
            SoundRequested?.Invoke(MenuSound.Error);
            return true;
        }
        SoundRequested?.Invoke(MenuSound.Confirm);
        return true;
    }

    private void SubmitDrawStock()
    {
        BattleCombatant actor = SelectedActor!;
        CursorSelection cursor = CaptureCursorSelection(actor);
        try
        {
            (execute ?? throw new NotSupportedException("Battle action dispatcher is unavailable."))(new BattleInput(BattleInputKind.Action, ActorId: actor.Id, TargetId: selectedDrawSourceId, Ability: BattleAbility.Draw, ActionId: SelectedAction!.Id));
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException)
        {
            ShowCommandError(error.Message);
            return;
        }
        RememberCursorSelection(cursor);
        SelectingAction = false;
        SelectingTarget = false;
        session.CloseNativeActionMenu();
        selectedDrawSourceId = null;
        selectedActorId = null;
        RestoreCommandCursor(SelectedActor);
        SoundRequested?.Invoke(MenuSound.Confirm);
    }

    private BattleInput WithDrawTarget(BattleInput input)
    {
        return SelectedCommand != BattleAbility.Draw ? input : input with { TargetId = selectedDrawSourceId ?? input.TargetId, DrawCast = CastSelectedDraw, DrawCastTargetId = selectedDrawSourceId is not null ? input.TargetId : null };
    }
}
