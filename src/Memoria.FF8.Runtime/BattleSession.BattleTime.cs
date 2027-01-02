namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    internal bool AdvanceTurnBasedTime(HashSet<string>? waiting = null)
    {
        bool explicitAdvance = waiting is not null;
        bool becameReady = false;
        bool waiterReady = false;
        Frame = checked(Frame + 1);
        AdvanceNativeHostTime();
        // The native host polls ATB/GF four times per status/support update.
        // These logical polls never advance models, packets, input or UI animation.
        for (int poll = 0; poll < BattlePresentationTiming.NativeUiServicePollsPerCallback; poll++)
        {
            NativeBattleClockState clock = nativeBattleClock ?? throw new InvalidOperationException("Turn advance requires the current native clock.");
            // Explicit pass advances combat time during an action without releasing its presentation pause owner.
            nativeBattleClock = NativeBattleClockRules.Admit(clock, true, false, NativeScriptAllocationPaused, ignoreActionPause: explicitAdvance);
            if (nativeBattleClock.AtbAdmitted == 0)
            {
                break;
            }
            foreach (BattleCombatant actor in combatants)
            {
                if (AdvanceNativeAtbParticipant(actor))
                {
                    becameReady = true;
                    waiterReady |= waiting?.Contains(actor.Id) == true;
                }
            }
            DispatchGuardianForceCasts();
            if (becameReady || !explicitAdvance && HasPendingTurn || HasGuardianForceTimeBoundary)
            {
                break;
            }
        }
        AdvanceGuardianFormTime();
        AdvanceTechniqueTime();
        DispatchNativeStatusTimers();
        DispatchNativePeriodicSupport(explicitAdvance);
        CancelDeadActions();
        CompleteBattleIfNeeded();
        return waiterReady;
    }

}
