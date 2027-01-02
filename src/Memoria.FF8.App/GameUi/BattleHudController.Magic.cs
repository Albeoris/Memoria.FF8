using System.Collections.Immutable;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    private bool groupMagic;
    private int magicCastCount = 1;
    private bool magicCastCountSelected;
    private readonly List<string> selectedMagicTargets = [];
    private (BattleSpellSelection Spell, string Target)? firstSpell;

    private void ClearMagicSelection()
    {
        selectedMagicTargets.Clear();
        firstSpell = null;
    }

    public int MagicCastCount => magicCastCount;
    internal BattleWaitInteraction WaitInteraction => BattleMenuInteraction.Read(SelectingTarget, SelectingAction, SelectedCommand == BattleAbility.Magic && magicCastCountSelected, SelectingNativeSlots);

    internal void PublishWaitInteraction()
    {
        session.PublishWaitInteraction(WaitInteraction);
    }
    private bool CanGroupMagic => SelectingTarget && SelectedCommand == BattleAbility.Magic && SelectedAction is { } spell &&
        SelectedActor?.MagicPoints is { } pool && (firstSpell is { } first ? pool.CanPair(first.Spell, new(spell.Id, true)) : pool.CanGroup(spell.Id, pool.CanPair(spell.Id) ? 1 : magicCastCount));
    internal string? GroupMagicHint => CanGroupMagic ? MagicConfirmBindingHint + " · " + (groupMagic ? SystemText("battle.ui.magic.single", "Single target") : SystemText("battle.ui.magic.group", "Group")) : null;
    public bool CanConfirmMagicTargets => SelectingTarget && SelectedCommand == BattleAbility.Magic && selectedMagicTargets.Count > 0;
    public string MagicConfirmBindingHint { get; set; } = new KeyboardInput().BindingPrompt(ControlAction.Card);
    public string MagicConfirmCaption => CanConfirmMagicTargets ? FormatSystemText("magic.ConfirmCasts", MagicUiText.Get("ConfirmCasts"), MagicConfirmBindingHint, selectedMagicTargets.Count) : "";

    internal string ChoiceValue(BattleActionDefinition action)
    {
        if (LimitLevelChoice(action) is { } choice)
        {
            int remaining = action.Id == SelectedAction?.Id ? choice.Owned - choice.Level : choice.Owned;
            return $"{FormatBattleText(choice.ItemName)} ×{remaining}";
        }
        if (SelectedCommand == BattleAbility.GuardianForce)
        {
            return session.GuardianForces.FirstOrDefault(gf => gf.Id == action.Id)?.HitPoints.ToString() ?? "";
        }
        if (SelectedCommand == BattleAbility.Draw && action.Id < 64)
        {
            return DrawCast ? "" : DrawStockCount(action.Id).ToString();
        }
        if (SelectedCommand == BattleAbility.Magic)
        {
            MagicCastQuote quote = session.QuoteMagic(SelectedActor!.Id, action.Id);
            if (SelectedActor.MagicPoints is { } pool)
            {
                return pool.Spells.TryGetValue(action.Id, out var source) ? $"{source.Cost} MP" : "—";
            }
            if (quote.FailsMagicRequirement)
            {
                return (SelectedActor.MagicStocks.FirstOrDefault(stock => stock.Id == action.Id)?.Count ?? 0).ToString();
            }
            if (session.UsesBloodMagic(SelectedActor.Id))
            {
                return $"-{BattleBloodMagic.Cost(SelectedActor.MaximumHp)} HP";
            }
            return session.UnlimitedMagic ? "∞" : session.InfiniteMagic ? $"{quote.Available}/{quote.Capacity}" : (SelectedActor.MagicStocks.FirstOrDefault(stock => stock.Id == action.Id)?.Count ?? 0).ToString();
        }
        int? itemId = action.NativeAction is { Command: 14 } shot ? shot.ActionId + 101 : SelectedCommand == BattleAbility.Item ? action.Id : null;
        if (itemId is not int id)
        {
            return "";
        }

        int stock = session.Items.Where(item => item.Id == id).Sum(item => item.Count);
        return Math.Max(0, stock - (firstMultiItemPick?.ItemId == id ? 1 : 0)).ToString();
    }

    internal UiImageSource? MagicOwnerIcon(BattleActionDefinition action)
    {
        int? character = session.GetSharedMagicJunctionOwnerCharacterId(SelectedActor!.Id, action.Id);
        return character is int id ? new UiImageSource(UiImageKind.CharacterPortrait, id) : null;
    }

    private void ChangeMagicCastCount(int direction)
    {
        if (firstSpell.HasValue || SelectedActor is not { } actor || SelectedAction is not { } action)
        {
            return;
        }
        try
        {
            IReadOnlyList<int> choices = session.GetPlayerMagicCastCounts(actor.Id, action.Id);
            if (choices.Count != 0)
            {
                magicCastCount = BattleMagicMenu.CycleCastCount(choices, magicCastCount, direction);
                magicCastCountSelected = true;
                selectedMagicTargets.Clear();
                SetSystemMessage(() => FormatSystemText("battle.ui.changemagiccastcount.magic.page.up.down.number.of.casts", "Magic \u00D7{0}. Page Up/Down: number of casts.", magicCastCount));
                SoundRequested?.Invoke(MenuSound.Move);
            }
        }
        catch (NotSupportedException error)
        {
            Message = error.Message;
            Console.Error.WriteLine(error);
        }
    }

    private void BeginMagicTargetSelection(BattleCombatant actor)
    {
        selectedMagicTargets.Clear();
        if (firstSpell == null && SelectedCommand == BattleAbility.Magic && SelectedAction is { } action)
        {
            IReadOnlyList<int> choices = session.GetPlayerMagicCastCounts(actor.Id, action.Id);
            magicCastCount = BattleMagicMenu.ResolveCastCount(choices, magicCastCount, magicCastCountSelected);
        }
    }

    private bool CollectMagicTarget(BattleCombatant target)
    {
        if (SelectedCommand != BattleAbility.Magic || magicCastCount == 1)
        {
            return true;
        }
        if (magicCastCount == 2 && SelectedActor?.MagicPoints is { } pool && SelectedAction is { } choice && pool.CanPair(choice.Id))
        {
            if (firstSpell.HasValue)
            {
                return true;
            }
            firstSpell = (new(choice.Id, groupMagic && CanGroupMagic), target.Id);
            SelectingTarget = false;
            groupMagic = false;
            SetSystemMessage(() => FormatSystemText("battle.ui.magic.second", "{0} • Choose a second spell.", ChoiceLabel(choice)));
            SoundRequested?.Invoke(MenuSound.Confirm);
            return false;
        }
        selectedMagicTargets.Add(target.Id);
        if (selectedMagicTargets.Count < magicCastCount)
        {
            SetSystemMessage(() => FormatSystemText("battle.ui.collectmagictarget.magic.select.target", "Magic \u00D7{0}: select target {1}/{2}.", magicCastCount, selectedMagicTargets.Count + 1, magicCastCount));
            SoundRequested?.Invoke(MenuSound.Confirm);
            return false;
        }
        return true;
    }

    private BattleInput WithMagicTargets(BattleInput input)
    {
        input = input with { GroupMagic = groupMagic && CanGroupMagic };
        if (firstSpell is { } first)
        {
            return input with
            {
                TargetId = first.Target,
                ActionId = first.Spell.Id,
                GroupMagic = first.Spell.Group,
                MagicTargets = [first.Target, input.TargetId!],
                SecondSpell = new(input.ActionId, input.GroupMagic)
            };
        }
        return selectedMagicTargets.Count == 0 ? input : input with { TargetId = selectedMagicTargets[0], MagicTargets = selectedMagicTargets.ToImmutableArray() };
    }
}
