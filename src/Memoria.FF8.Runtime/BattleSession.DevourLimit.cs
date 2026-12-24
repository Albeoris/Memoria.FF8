namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private NativeLimitMenu? ReadLimitMenu(BattleCombatant actor)
    {
        return actor.IsPlayer && definition.DevourRules?.LimitMenu is { } menu && actor.ModelId == menu.ActorModel ? menu : null;
    }

    private ushort CurrentBlueMagicFlags => nativeScriptState.BlueMagicLearning?.After ?? definition.LimitProgress?.BlueMagicFlags ?? 0;

    private BattleNativeAction? FindLimitBranchAction(byte command)
    {
        return definition.NativeActions.SingleOrDefault(action => action.Command == command && action.DispatchCommand == command &&
            action is { KernelSection: 10, TargetFlags: not null, CrisisLevel: null, PresentationOnly: false });
    }

    private bool IsAssignedLimitAction(BattleCombatant actor, BattleNativeAction native)
    {
        return actor.NativeLimit?.Command == 15 && native.Command != 15 && ReadLimitMenu(actor) is { } menu &&
            menu.Branches.Any(branch => branch.Command == native.Command) && FindLimitBranchAction(native.Command)?.ActionId == native.ActionId;
    }

    private bool CanOpenBlueMagic(BattleCombatant actor)
    {
        return ReadLimitMenu(actor) is not { } menu || menu.Branches.Any(branch => branch.Command == 15 && branch.IsAvailable(CurrentBlueMagicFlags));
    }

    private bool HasAvailableLimitBranch(BattleCombatant actor)
    {
        return ReadLimitMenu(actor) is { } menu && menu.Branches.Any(branch => branch.Command != 15 && branch.IsAvailable(CurrentBlueMagicFlags) &&
            FindLimitBranchAction(branch.Command) is { } action && SupportsExpandedOrdinaryCommand(actor, action));
    }

    public IReadOnlyList<BattleActionDefinition> GetNativeLimitBranches(string actorId)
    {
        BattleCombatant actor = GetActor(actorId);
        if (actor.NativeLimit?.Command != 15 || ReadLimitMenu(actor) is not { } menu)
        {
            return [];
        }
        List<BattleActionDefinition> choices = [];
        foreach (NativeLimitBranch branch in menu.Branches)
        {
            bool available = branch.IsAvailable(CurrentBlueMagicFlags);
            if (branch.Command == 15)
            {
                string name = GetNativeLimitFamilies(actorId).Single(family => family.Family == BattleLimitFamily.BlueMagic).Name;
                choices.Add(new(BattleAbility.LimitBreak, -1, name, BattleActionEffect.Native, 0, false)
                {
                    Available = available && GetNativePlayerActionChoices(actorId, limits: true).Count != 0
                });
            }
            else
            {
                BattleNativeAction action = FindLimitBranchAction(branch.Command) ?? throw new InvalidDataException($"Limit branch {branch.Command} requires an installed section 10 command.");
                choices.Add(CreateNativePlayerActionChoice(BattleAbility.LimitBreak, action, action.TargetFlags!.Value, action.Name) with
                {
                    Available = available && SupportsExpandedOrdinaryCommand(actor, action)
                });
            }
        }
        return choices;
    }

    private string LearnDevourSpell(BattleCombatant actor, BattleCombatant target)
    {
        if (!actor.IsPlayer || target.IsPlayer || definition.DevourRules?.Teaching is not { } teaching || actor.ModelId != teaching.ActorModel ||
            !teaching.Spells.TryGetValue(target.ModelId, out byte spell) || (CurrentBlueMagicFlags & (1 << spell)) != 0)
        {
            return "";
        }
        ushort before = definition.LimitProgress?.BlueMagicFlags ?? throw new InvalidDataException("A teaching command requires the saved Blue Magic flags.");
        BattleNativeAction action = FindInstalledNativeAction(15, spell, 1);
        NativeBlueMagicLearning learned = new(before, (ushort)(CurrentBlueMagicFlags | (1 << spell)));
        nativeScriptState = nativeScriptState with { BlueMagicLearning = learned };
        return teaching.Message is { Length: > 0 } message ? " " + message.Replace("{spell}", action.Name, StringComparison.Ordinal) : "";
    }

    private void ValidateDevourCrisis(BattleNativeAction? action, byte? crisis)
    {
        if (crisis is > 4 || crisis is not null && (definition.DevourRules?.Chance is null || action?.AttackType != 19))
        {
            throw new InvalidDataException("A saved Devour crisis byte requires its installed chance rule and native action.");
        }
    }
}
