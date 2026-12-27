using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    private BattleMagicSection magicSection;
    private IReadOnlyList<BattleActionDefinition>? presentationMagicStockChoices;

    public bool ShowingMagicList => SelectedCommand == BattleAbility.Magic && SelectingAction && !SelectingTarget && !HasGuardianFormCommands;
    private BattleMagicSection CurrentMagicSection => MagicSections.Contains(magicSection) ? magicSection : MagicSections.FirstOrDefault();
    private BattleMagicSection[] MagicSections => MagicStockChoices().Select(BattleMagicMenu.Classify).Distinct().Order().ToArray();
    public bool MagicPreviousSectionAvailable => MagicSections.ToList().IndexOf(CurrentMagicSection) > 0;
    public bool MagicNextSectionAvailable => MagicSections.ToList().IndexOf(CurrentMagicSection) is int index && index >= 0 && index < MagicSections.Length - 1;
    public string MagicSectionCaption => BattleMagicMenu.Caption(CurrentMagicSection, SystemText);

    private IReadOnlyList<BattleActionDefinition> MagicStockChoices()
    {
        return drawingPresentation ? presentationMagicStockChoices ??= ReadMagicStockChoices() : ReadMagicStockChoices();
    }

    private IReadOnlyList<BattleActionDefinition> ReadMagicStockChoices()
    {
        if (SelectedActor is not { } actor)
        {
            return [];
        }
        if (actor.MagicPoints is { } pool)
        {
            var supported = session.ActionDefinitions.Where(action => action.Ability == BattleAbility.Magic && session.SupportsExpandedAction(action) && pool.Spells.ContainsKey(action.Id)).OrderBy(action => action.Id).ToArray();
            var blocked = pool.Unavailable.Concat(pool.Spells.Where(pair => !supported.Any(action => action.Id == pair.Key)).Select(pair => pair.Value.Name));
            return [.. supported, .. blocked.Select((name, index) => new BattleActionDefinition(BattleAbility.Magic, -1 - index, name, BattleActionEffect.Native, 0, false, Available: false))];
        }
        return session.ActionDefinitions.Where(action => action.Ability == BattleAbility.Magic && session.SupportsExpandedAction(action) && actor.MagicStocks.Any(stock => stock.Id == action.Id && stock.Count > 0) && session.QuoteMagic(actor.Id, action.Id).Capacity > 0).OrderBy(action => action.Id).ToArray();
    }

    private IReadOnlyList<BattleActionDefinition> MagicActionChoices()
    {
        BattleMagicSection section = CurrentMagicSection;
        return MagicStockChoices().Where(action => BattleMagicMenu.Classify(action) == section).ToArray();
    }

    public void ChangeMagicSection(int direction)
    {
        if (!ShowingMagicList || direction == 0)
        {
            return;
        }
        BattleMagicSection[] sections = MagicSections;
        int index = Array.IndexOf(sections, CurrentMagicSection);
        int next = BattleMagicMenu.AdjacentSection(index, sections.Length, direction);
        if (next == index)
        {
            return;
        }
        magicSection = sections[next];
        actionIndex = 0;
        SoundRequested?.Invoke(MenuSound.Move);
    }

    internal void HoverMagicChoice(int index)
    {
        if (ShowingMagicList && index >= 0 && index < ActionChoices.Count && actionIndex != index)
        {
            actionIndex = index;
            SoundRequested?.Invoke(MenuSound.Move);
        }
    }

    private bool NavigateMagicList(MenuInput input)
    {
        if (!ShowingMagicList || input is not (MenuInput.Up or MenuInput.Down or MenuInput.Left or MenuInput.Right or MenuInput.PageLeft or MenuInput.PageRight or MenuInput.PageUp or MenuInput.PageDown or MenuInput.Alternate))
        {
            return false;
        }
        if (input is MenuInput.PageLeft or MenuInput.PageRight)
        {
            ChangeMagicSection(input == MenuInput.PageLeft ? -1 : 1);
            return true;
        }
        if (input is MenuInput.PageUp or MenuInput.PageDown)
        {
            ChangeMagicCastCount(input == MenuInput.PageUp ? -1 : 1);
            return true;
        }
        if (input is MenuInput.Up or MenuInput.Down or MenuInput.Left or MenuInput.Right)
        {
            if (ActionChoices.Count == 0)
            {
                return true;
            }
            int direction = input is MenuInput.Up or MenuInput.Left ? -1 : 1;
            bool horizontal = input is MenuInput.Left or MenuInput.Right;
            int next = BattleMagicMenu.MoveChoice(ChoiceIndex, ActionChoices.Count, horizontal ? direction : 0, horizontal ? 0 : direction);
            if (horizontal && next < 0)
            {
                ChangeMagicSection(direction);
                return true;
            }
            if (next >= 0 && next != actionIndex)
            {
                actionIndex = next;
                SoundRequested?.Invoke(MenuSound.Move);
            }
            return true;
        }
        BattleMagicRecoveryChoice? recovery = session.PreviewMagicRecovery(SelectedActor!.Id);
        if (recovery is null)
        {
            SoundRequested?.Invoke(MenuSound.Error);
            return true;
        }
        bool confirm = SelectedAction?.Id == recovery.ActionId;
        BattleActionDefinition action = MagicStockChoices().Single(action => action.Id == recovery.ActionId);
        magicSection = BattleMagicMenu.Classify(action);
        actionIndex = ActionChoices.ToList().FindIndex(candidate => candidate.Id == recovery.ActionId);
        selectedMagicTargets.Clear();
        if (confirm)
        {
            Attack();
            if (SelectingTarget && SelectableTargets.Any(target => target.Id == recovery.TargetId))
            {
                selectedTargetId = recovery.TargetId;
            }
        }
        else
        {
            SoundRequested?.Invoke(MenuSound.Move);
        }
        return true;
    }
}
