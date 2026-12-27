using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class CrossoverGuestDuel
{
    internal static BattleNativeDuelState Start(CrossoverFf8BattleKit kit, GameplayTuning tuning, byte crisis, BattleTargetRequest target, out byte opening)
    {
        BattleNativeLimitDefinition rules = kit.ReadLimitFamily(BattleLimitFamily.Duel)!;
        byte moveSet = NativeBattleDuelRules.InitialMoveSet(rules, crisis);
        int bonus = tuning.DuelTimerWeapon == kit.Weapon ? tuning.DuelTimerRawBonus : 0;
        short timer = NativeBattleDuelRules.Timer(rules, crisis, bonus);
        if (timer <= 0)
        {
            throw new InvalidDataException("Duel requires a positive source timer.");
        }
        opening = NativeBattleDuelRules.ActionId(rules, moveSet);
        return new(moveSet, target, timer, timer, BattleNativeDuelPhase.Opening) { Ui = new(BattleTimedInputUiPhase.Opening) };
    }

    internal static BattleNativeAction Action(IReadOnlyList<BattleNativeAction> actions, BattleNativeDuelChoice choice) =>
        actions.Single(action => action.Command == (choice.Finisher ? 239 : 241) && action.ActionId == choice.ActionId);

    internal static BattleNativeDuelState Advance(BattleNativeDuelState state, bool frame33, ushort pulse, ushort held, ushort options, GameplayTuning tuning, IReadOnlyList<BattleNativeDuelChoice> choices, Func<ushort> draw, out BattleNativeDuelChoice? selected, out bool expired)
    {
        BattleNativeDuelState next = NativeBattleDuelRules.AdvanceWidget(state with { PreviousButtons = held }, frame33, pulse, (options & 2) != 0, choices, draw, tuning.DuelManualLearnedMask, tuning.DuelChordWindowPolls);
        selected = null;
        expired = false;
        if (state.Selection1D28DEF == 254 && next.Selection1D28DEF is byte selection && selection != 254)
        {
            expired = selection == 255;
            if (!expired)
            {
                selected = choices.First(candidate => candidate.MoveSetId == selection);
            }
        }
        return next;
    }

    internal static BattleNativeDuelState Reopen(BattleNativeDuelState before, BattleNativeDuelState selected)
    {
        return selected with { MoveSetId = before.MoveSetId, Selection1D28DEF = 254, Phase = BattleNativeDuelPhase.Ready, WidgetPhase = 4, WidgetRevealQ12 = before.WidgetRevealQ12, InputRing = before.InputRing, InputCursor = before.InputCursor, InputAgePolls = before.InputAgePolls, Ui = before.Ui };
    }
}
