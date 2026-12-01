namespace Memoria.FF7.Runtime;

/// <summary>A presentation owner leases the pose clock of a physical host actor without changing visibility.</summary>
public interface IFf7BattleGuestActorMotion
{
    bool IsActorPosePaused(int slot);
}

public sealed partial class Ff7BattleSession
{
    private bool IsGuestActorPosePaused(int slot)
    {
        foreach (IFf7BattleGuestAttack? guest in guestAttacks)
        {
            if (guest is IFf7BattleGuestActorMotion owner && owner.IsActorPosePaused(slot))
            {
                return true;
            }
        }
        return false;
    }
}
