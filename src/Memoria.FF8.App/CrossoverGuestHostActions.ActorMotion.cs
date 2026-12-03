using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions : IFf7BattleGuestActorMotion, IFf7BattleGuestLifecycleMotion
{
    public void AdvanceEntry(long hostTick, uint statuses, bool firstVisibleFrame)
    {
        attack.AdvanceEntry(hostTick, statuses, firstVisibleFrame);
    }

    public void AdvanceVictory(long hostTick, uint statuses, Ff7BattlePlacement placement)
    {
        if (fire is not null || processBackground is not null || limit is not null || attack.Invocation is not null)
        {
            CancelAtTerminal();
        }
        attack.AdvanceVictory(hostTick, statuses, placement);
    }

    public bool IsActorPosePaused(int slot)
    {
        if (PresentedFire is not { Presentation.Effect: { } effect } active)
        {
            return false;
        }
        CrossoverNativeMagicParticipant? participant = active.Presentation.BoundParticipants.SingleOrDefault(participant => participant.HostSlot == slot);
        return participant is not null && (effect.Graphics.ActorModels.Get(participant.Owner).Flags0 & 8) != 0;
    }
}
